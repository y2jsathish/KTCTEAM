
namespace Ktc.Application.CashPlan;

/// <summary>History of one ATM + denomination. Index 0 = oldest day. Invalid days (out of service) are skipped in training.</summary>
public class DemandSeries
{
    public DateOnly Start { get; init; }
    public double[] Values { get; init; } = Array.Empty<double>();
    public bool[] Valid { get; init; } = Array.Empty<bool>();
    public DayFlags[] Flags { get; init; } = Array.Empty<DayFlags>();
    public int Length => Values.Length;
    public DateOnly DateAt(int i) => Start.AddDays(i);
    public DemandSeries Slice(int count) => new()
    {
        Start = Start, Values = Values.Take(count).ToArray(), Valid = Valid.Take(count).ToArray(), Flags = Flags.Take(count).ToArray()
    };
}

public interface IDemandModel
{
    string Name { get; }
    /// <summary>Returns the forecast for the <paramref name="future"/> days that follow the series.</summary>
    double[] Forecast(DemandSeries history, IReadOnlyList<DayFlags> future, CalendarEffects fx, ModelSettings cfg);
}

/// <summary>Mean of the same weekday over recent weeks (after removing learned calendar effects), reapplying effects on the forecast day.</summary>
public class WeekdayProfileModel : IDemandModel
{
    public string Name => "WeekdayProfile";
    public double[] Forecast(DemandSeries h, IReadOnlyList<DayFlags> future, CalendarEffects fx, ModelSettings cfg)
    {
        var res = new double[future.Count];
        var adj = Enumerable.Range(0, h.Length).Select(i => h.Values[i] / fx.Factor(h.Flags[i])).ToArray();
        double overall = Stats.Mean(Enumerable.Range(Math.Max(0, h.Length - 28), Math.Min(28, h.Length)).Where(i => h.Valid[i]).Select(i => adj[i]));
        for (int k = 0; k < future.Count; k++)
        {
            int dow = future[k].Dow;
            // exponentially weighted mean of the last 8 same-weekday observations; recent weeks count more
            double num = 0, den = 0; int taken = 0;
            for (int i = h.Length - 1; i >= 0 && taken < 8; i--)
            {
                if (h.Flags[i].Dow != dow || !h.Valid[i]) continue;
                double w = Math.Pow(0.8, taken); num += w * adj[i]; den += w; taken++;
            }
            double baseV = den > 0 ? num / den : overall;
            res[k] = Math.Max(0, baseV * fx.Factor(future[k]));
        }
        return res;
    }
}

/// <summary>Additive Holt-Winters (level, damped trend, weekly seasonality) on the calendar-adjusted series. Parameters chosen by small grid search.</summary>
public class HoltWintersModel : IDemandModel
{
    public string Name => "HoltWinters";
    const int M = 7;
    public double[] Forecast(DemandSeries h, IReadOnlyList<DayFlags> future, CalendarEffects fx, ModelSettings cfg)
    {
        int n = h.Length;
        if (n < 2 * M) return new WeekdayProfileModel().Forecast(h, future, fx, cfg);
        var y = Enumerable.Range(0, n).Select(i => h.Values[i] / fx.Factor(h.Flags[i])).ToArray();
        double bestSse = double.MaxValue; (double a, double b, double g) best = (0.2, 0, 0.1);
        foreach (var a in new[] { 0.05, 0.2, 0.4 })
            foreach (var b in new[] { 0.0, 0.02 })
                foreach (var g in new[] { 0.05, 0.2, 0.4 })
                {
                    var sse = Run(y, h.Valid, a, b, g, out _, out _, out _);
                    if (sse < bestSse) { bestSse = sse; best = (a, b, g); }
                }
        Run(y, h.Valid, best.a, best.b, best.g, out var level, out var trend, out var season);
        var res = new double[future.Count];
        for (int k = 0; k < future.Count; k++)
        {
            int step = k + 1;
            double damp = 0; for (int j = 1; j <= step; j++) damp += Math.Pow(0.9, j);
            double v = level + damp * trend + season[(n + k) % M];
            res[k] = Math.Max(0, v * fx.Factor(future[k]));
        }
        return res;
    }

    static double Run(double[] y, bool[] valid, double a, double b, double g, out double level, out double trend, out double[] s)
    {
        int n = y.Length;
        s = new double[M];
        double first = Stats.Mean(y.Take(M));
        for (int i = 0; i < M; i++) s[i] = y[i] - first;
        level = first; trend = 0; double sse = 0;
        for (int t = M; t < n; t++)
        {
            double fc = level + 0.9 * trend + s[t % M];
            double obs = valid[t] ? y[t] : fc;      // missing days are filled with the model's own expectation
            if (valid[t]) sse += (obs - fc) * (obs - fc);
            double prevLevel = level;
            level = a * (obs - s[t % M]) + (1 - a) * (level + 0.9 * trend);
            trend = b * (level - prevLevel) + (1 - b) * 0.9 * trend;
            s[t % M] = g * (obs - level) + (1 - g) * s[t % M];
        }
        return sse;
    }
}

/// <summary>
/// Ridge regression on weekday dummies, calendar flags and a linear trend, trained on up to MaxHistoryDays with recency weights.
/// Target is scaled by the series mean, so it stays well conditioned for both busy and quiet ATMs. Stands in for tree models
/// (XGBoost/LightGBM/RandomForest) when no ML sidecar is deployed; same feature set, see ml-service/.
/// </summary>
public class CalendarRidgeModel : IDemandModel
{
    public string Name => "CalendarRidge";
    static double[] Features(DayFlags f, double trend)
    {
        var x = new double[7 + 7 + 1];
        x[0] = 1;
        if (f.Dow > 0) x[f.Dow] = 1;                  // 1..6 are weekday dummies (Sunday baseline)
        x[7] = f.Salary ? 1 : 0; x[8] = f.Holiday ? 1 : 0; x[9] = f.Eid ? 1 : 0; x[10] = f.Ramadan ? 1 : 0;
        x[11] = f.LongWeekend ? 1 : 0; x[12] = f.School ? 1 : 0; x[13] = f.Special ? 1 : 0;
        x[14] = trend;
        return x;
    }

    public double[] Forecast(DemandSeries h, IReadOnlyList<DayFlags> future, CalendarEffects fx, ModelSettings cfg)
    {
        int n = h.Length;
        var idx = Enumerable.Range(0, n).Where(i => h.Valid[i]).ToList();
        if (idx.Count < 14) return new WeekdayProfileModel().Forecast(h, future, fx, cfg);
        double scale = Math.Max(1e-6, Stats.Mean(idx.Select(i => h.Values[i])));
        int p = 15;
        var xtx = new double[p, p]; var xty = new double[p];
        foreach (var i in idx)
        {
            double w = Math.Pow(0.5, (n - 1 - i) / 90.0);                       // 90-day half-life
            var x = Features(h.Flags[i], (i - (n - 1)) / 90.0);
            double yy = h.Values[i] / scale;
            for (int r = 0; r < p; r++) { xty[r] += w * x[r] * yy; for (int c = 0; c < p; c++) xtx[r, c] += w * x[r] * x[c]; }
        }
        for (int r = 1; r < p; r++) xtx[r, r] += cfg.RidgeLambda;                // do not penalise the intercept
        var beta = Linear.Solve(xtx, xty);
        var res = new double[future.Count];
        for (int k = 0; k < future.Count; k++)
        {
            var x = Features(future[k], (k + 1) / 90.0);
            double v = 0; for (int r = 0; r < p; r++) v += beta[r] * x[r];
            res[k] = Math.Max(0, v * scale);
        }
        return res;
    }
}

public static class Linear
{
    /// <summary>Gaussian elimination with partial pivoting.</summary>
    public static double[] Solve(double[,] a0, double[] b0)
    {
        int n = b0.Length; var a = (double[,])a0.Clone(); var b = (double[])b0.Clone();
        for (int c = 0; c < n; c++)
        {
            int piv = c; for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[piv, c])) piv = r;
            if (Math.Abs(a[piv, c]) < 1e-12) continue;
            if (piv != c) { for (int k = 0; k < n; k++) (a[c, k], a[piv, k]) = (a[piv, k], a[c, k]); (b[c], b[piv]) = (b[piv], b[c]); }
            for (int r = c + 1; r < n; r++)
            {
                double f = a[r, c] / a[c, c]; if (f == 0) continue;
                for (int k = c; k < n; k++) a[r, k] -= f * a[c, k]; b[r] -= f * b[c];
            }
        }
        var x = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double s = b[r]; for (int k = r + 1; k < n; k++) s -= a[r, k] * x[k];
            x[r] = Math.Abs(a[r, r]) < 1e-12 ? 0 : s / a[r, r];
        }
        return x;
    }
}
