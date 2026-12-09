
namespace Ktc.Application.CashPlan;

public record ModelScore(string Model, double Wape, double Bias, int Samples, IReadOnlyDictionary<int, double> WapeByHorizon, double ActualSum = 0, double AbsErrSum = 0);

public class SeriesForecast
{
    public double[] Mean { get; init; } = Array.Empty<double>();
    public double[] Lower { get; init; } = Array.Empty<double>();
    public double[] Upper { get; init; } = Array.Empty<double>();
    /// <summary>Standard deviation of the one-day-ahead error of the ensemble (notes/day), from rolling backtest.</summary>
    public double Sigma { get; init; }
    public double EnsembleWape { get; init; }
    public IReadOnlyList<ModelScore> Scores { get; init; } = Array.Empty<ModelScore>();
    public IReadOnlyDictionary<string, double> Weights { get; init; } = new Dictionary<string, double>();
    public IReadOnlyDictionary<string, double[]> PerModel { get; init; } = new Dictionary<string, double[]>();
    public int HistoryDays { get; init; }
    public bool ColdStart { get; init; }
    public IReadOnlyDictionary<string, double> CalendarEffects { get; init; } = new Dictionary<string, double>();
}

/// <summary>
/// Layer 2: model ensemble. Each model is back-tested with a rolling origin (7-day horizon, origin every 7 days over BacktestDays);
/// weights are proportional to 1/(WAPE+0.05)^2. Layer 1 (calendar rules) is injected through CalendarEffects, learned per series.
/// Models can be added (e.g. HTTP models served by the Python sidecar) by registering more IDemandModel instances.
/// </summary>
public class ForecastEnsemble
{
    readonly IReadOnlyList<IDemandModel> _models;
    public ForecastEnsemble(IEnumerable<IDemandModel> models) => _models = models.ToList();
    public IReadOnlyList<IDemandModel> Models => _models;

    public SeriesForecast Forecast(DemandSeries hist, IReadOnlyList<DayFlags> future, CalendarModel cal, PeakSettings peak, ModelSettings cfg)
    {
        var enabled = _models.Where(m => cfg.Enabled.Contains(m.Name)).ToList();
        if (enabled.Count == 0) enabled = _models.Take(1).ToList();
        int validDays = hist.Valid.Count(v => v);
        var fx = CalendarEffects.Learn(peak, cal, hist.Values, hist.Valid, hist.Flags);

        // Cold start: not enough history, use a plain mean and wide intervals
        if (validDays < cfg.MinHistoryDays)
        {
            double mean = validDays == 0 ? 0 : Enumerable.Range(0, hist.Length).Where(i => hist.Valid[i]).Average(i => hist.Values[i] / fx.Factor(hist.Flags[i]));
            double sd = validDays < 2 ? mean * 0.5 : Stats.Std(Enumerable.Range(0, hist.Length).Where(i => hist.Valid[i]).Select(i => hist.Values[i]));
            var m = future.Select(f => Math.Max(0, mean * fx.Factor(f))).ToArray();
            return new SeriesForecast
            {
                Mean = m, Lower = m.Select(v => Math.Max(0, v - 1.64 * sd)).ToArray(), Upper = m.Select(v => v + 1.64 * sd).ToArray(),
                Sigma = sd, EnsembleWape = 1, HistoryDays = validDays, ColdStart = true,
                Weights = new Dictionary<string, double> { ["ColdStartMean"] = 1 }, CalendarEffects = fx.Effects
            };
        }

        var scores = new List<ModelScore>();
        var errs = new Dictionary<string, List<(int h, double actual, double pred)>>();
        int tail = Math.Min(cfg.BacktestDays, hist.Length - cfg.MinHistoryDays);
        var origins = new List<int>();
        for (int o = hist.Length - 7; o >= hist.Length - Math.Max(7, tail); o -= 7) if (o >= cfg.MinHistoryDays) origins.Add(o);
        foreach (var model in enabled)
        {
            var list = new List<(int, double, double)>();
            foreach (var o in origins)
            {
                var train = hist.Slice(o);
                var fut = Enumerable.Range(o, 7).Select(i => hist.Flags[i]).ToList();
                var pred = model.Forecast(train, fut, CalendarEffects.Learn(peak, cal, train.Values, train.Valid, train.Flags), cfg);
                for (int k = 0; k < 7; k++) if (hist.Valid[o + k]) list.Add((k + 1, hist.Values[o + k], pred[k]));
            }
            errs[model.Name] = list;
            scores.Add(Score(model.Name, list));
        }

        var weights = scores.ToDictionary(s => s.Model, s => 1.0 / Math.Pow((double.IsNaN(s.Wape) ? 1 : s.Wape) + 0.05, 2));
        double wsum = weights.Values.Sum();
        weights = weights.ToDictionary(k => k.Key, k => k.Value / wsum);

        var perModel = enabled.ToDictionary(m => m.Name, m => m.Forecast(hist, future, fx, cfg));
        var mean2 = new double[future.Count];
        foreach (var (name, v) in perModel) for (int k = 0; k < mean2.Length; k++) mean2[k] += weights[name] * v[k];

        // ensemble backtest error -> sigma and ensemble WAPE
        var ens = new List<(int h, double a, double p)>();
        if (origins.Count > 0)
        {
            var n = errs[enabled[0].Name].Count;
            for (int i = 0; i < n; i++)
            {
                double p = 0; foreach (var m in enabled) p += weights[m.Name] * errs[m.Name][i].pred;
                ens.Add((errs[enabled[0].Name][i].h, errs[enabled[0].Name][i].actual, p));
            }
        }
        var ensScore = Score("Ensemble", ens.Select(e => (e.h, e.a, e.p)).ToList());
        scores.Add(ensScore);
        double sigma = ens.Count > 3 ? Stats.Std(ens.Select(e => e.a - e.p)) : Stats.Std(hist.Values) * 0.5;
        // uncertainty grows slowly with horizon
        var lower = new double[mean2.Length]; var upper = new double[mean2.Length];
        for (int k = 0; k < mean2.Length; k++) { double s = sigma * (1 + 0.05 * k); lower[k] = Math.Max(0, mean2[k] - 1.28 * s); upper[k] = mean2[k] + 1.28 * s; }
        return new SeriesForecast
        {
            Mean = mean2, Lower = lower, Upper = upper, Sigma = sigma, EnsembleWape = ensScore.Wape, Scores = scores,
            Weights = weights, PerModel = perModel, HistoryDays = validDays, CalendarEffects = fx.Effects
        };
    }

    static ModelScore Score(string name, List<(int h, double actual, double pred)> l)
    {
        if (l.Count == 0) return new ModelScore(name, 1, 0, 0, new Dictionary<int, double>());
        double sa = l.Sum(x => x.actual), se = l.Sum(x => Math.Abs(x.actual - x.pred)), bias = l.Sum(x => x.pred - x.actual);
        var byH = l.GroupBy(x => x.h).ToDictionary(g => g.Key, g => g.Sum(x => Math.Abs(x.actual - x.pred)) / Math.Max(1, g.Sum(x => x.actual)));
        return new ModelScore(name, se / Math.Max(1, sa), bias / Math.Max(1, sa), l.Count, byH, sa, se);
    }
}
