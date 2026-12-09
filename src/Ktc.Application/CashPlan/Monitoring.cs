
namespace Ktc.Application.CashPlan;

public record DenomReading(int Denomination, int RemainingNotes, long DispensedCounter);
public record DetectedLoad(int Denomination, int NotesLoaded, int DispensedInInterval);

/// <summary>KTC requirement 3 and 4: identify loading events from counter deltas and reconcile loaded vs dispensed cash.</summary>
public static class LoadingDetector
{
    /// <summary>
    /// Notes added in an interval = (remaining now - remaining before) + notes dispensed in the interval.
    /// Dispensed counters are cumulative since the last reset; a lower counter means KTC reset it (usually on replenishment), then the new counter is the dispensed amount.
    /// </summary>
    public static List<DetectedLoad> Detect(IReadOnlyList<DenomReading> prev, IReadOnlyList<DenomReading> cur, int minNotes)
    {
        var res = new List<DetectedLoad>();
        foreach (var c in cur)
        {
            var p = prev.FirstOrDefault(x => x.Denomination == c.Denomination);
            if (p == null) continue;
            long dispensed = c.DispensedCounter >= p.DispensedCounter ? c.DispensedCounter - p.DispensedCounter : c.DispensedCounter;
            long loaded = c.RemainingNotes - p.RemainingNotes + dispensed;
            if (loaded >= minNotes) res.Add(new DetectedLoad(c.Denomination, (int)loaded, (int)dispensed));
        }
        return res;
    }

    public record Reconciliation(int Denomination, int ExpectedRemaining, int ActualRemaining, int VarianceNotes, double VariancePct, bool OutOfTolerance);

    /// <summary>Opening notes (after a load) minus dispensed since then should equal what the cassette holds now.</summary>
    public static Reconciliation Reconcile(int denomination, int openingNotes, long dispensedSince, int actualRemaining, double tolerancePct)
    {
        int expected = (int)(openingNotes - dispensedSince);
        int variance = actualRemaining - expected;
        double pct = openingNotes == 0 ? 0 : Math.Abs(variance) * 100.0 / openingNotes;
        return new Reconciliation(denomination, expected, actualRemaining, variance, pct, pct > tolerancePct);
    }
}

public record AlertCandidate(AlertType Type, RiskLevel Severity, string Message, string DedupKey);

public class AlertContext
{
    public double? EnsembleWape { get; init; }
    public bool ForecastFailed { get; init; }
    public string? ForecastFailureReason { get; init; }
    public bool ColdStart { get; init; }
    public double? YesterdayZ { get; init; }
    public double? YesterdayNotes { get; init; }
    public double? SurgeRatio { get; init; }
    public IReadOnlyDictionary<int, int> CapacityByDenom { get; init; } = new Dictionary<int, int>();
    public IReadOnlyDictionary<int, double> DailyMeanByDenom { get; init; } = new Dictionary<int, double>();
}

public static class AlertEngine
{
    public static List<AlertCandidate> Evaluate(AtmPlan p, AlertContext ctx, MonitoringSettings m, ForecastingSettings s)
    {
        var res = new List<AlertCandidate>();
        string day = p.AsOfUtc.ToString("yyyyMMdd");
        if ((double)p.CurrentPct <= s.CurrentFillTriggerPct)
            res.Add(new(AlertType.CashBelow45, (double)p.CurrentPct <= 20 ? RiskLevel.High : RiskLevel.Medium, $"Cash at {p.CurrentPct:0}% (threshold {s.CurrentFillTriggerPct:0}%).", $"{p.AtmId}:cash:{day}"));
        if ((double)p.ForecastPct <= s.ProjectedRemainingTriggerPct)
            res.Add(new(AlertType.ForecastBelow20, RiskLevel.Medium, $"Forecast {p.ForecastPct:0}% at end of next day (threshold {s.ProjectedRemainingTriggerPct:0}%).", $"{p.AtmId}:fc20:{day}"));
        if (p.HoursToCashout is double h && h <= s.PriorityHours[2])
            res.Add(new(AlertType.CashoutRisk, p.Risk == RiskLevel.Low ? RiskLevel.Medium : p.Risk, $"Cashout expected in {h:0.#}h ({p.ExpectedCashoutUtc:u}).", $"{p.AtmId}:co:{(int)(h / 12)}"));
        if (ctx.YesterdayZ is double z && Math.Abs(z) >= m.AnomalyZThreshold)
            res.Add(new(AlertType.AbnormalWithdrawals, RiskLevel.Medium, $"Yesterday's withdrawals {(z > 0 ? "far above" : "far below")} normal (robust z={z:0.0}, {ctx.YesterdayNotes:0} notes).", $"{p.AtmId}:abn:{day}"));
        if (ctx.SurgeRatio is double r && r >= m.SurgeRatio)
            res.Add(new(AlertType.SuddenCashSurge, RiskLevel.High, $"Cash drawn at {r:0.0}x the expected rate in the last interval.", $"{p.AtmId}:surge:{p.AsOfUtc:yyyyMMddHH}"));

        // cassette imbalance / depletion
        var cover = new Dictionary<int, double>();
        foreach (var d in p.Denoms)
        {
            ctx.CapacityByDenom.TryGetValue(d.Denomination, out var cap);
            if (cap > 0 && d.CurrentNotes * 100.0 / cap < m.DenominationDepletionPct)
                res.Add(new(AlertType.DenominationDepletion, RiskLevel.High, $"AED{d.Denomination} cassette at {d.CurrentNotes * 100.0 / cap:0}% ({d.CurrentNotes} notes).", $"{p.AtmId}:dep:{d.Denomination}:{day}"));
            if (ctx.DailyMeanByDenom.TryGetValue(d.Denomination, out var dm) && dm > 1) cover[d.Denomination] = d.CurrentNotes / dm;
        }
        if (cover.Count >= 2 && cover.Values.Min() > 0 && cover.Values.Max() / cover.Values.Min() >= m.CassetteImbalanceRatio)
        {
            var lo = cover.MinBy(x => x.Value); var hi = cover.MaxBy(x => x.Value);
            res.Add(new(AlertType.CassetteImbalance, RiskLevel.Medium, $"Days of cover differ: AED{lo.Key} {lo.Value:0.0}d vs AED{hi.Key} {hi.Value:0.0}d.", $"{p.AtmId}:imb:{day}"));
        }
        if (ctx.ForecastFailed || ctx.ColdStart || (ctx.EnsembleWape is double w && w > m.ForecastFailureWape))
            res.Add(new(AlertType.ForecastFailure, RiskLevel.Medium, ctx.ForecastFailed ? $"Forecast failed: {ctx.ForecastFailureReason}" : ctx.ColdStart ? "Not enough history, forecast uses fallback mean." : $"Backtest WAPE {ctx.EnsembleWape:P0} above limit.", $"{p.AtmId}:ff:{day}"));
        return res;
    }
}

public record HealthInput(double HoursToCashout, double MinFillPct, int CashoutEvents30d, int Transactions30d, int Rejects30d, int Reversals30d, double? Wape, int OpenAnomalies7d);

/// <summary>KTC requirement 11. Score 0-100, weights are configurable; components are stored so the portal can explain a score.</summary>
public static class HealthScoreCalculator
{
    public static (double score, Dictionary<string, double> parts) Compute(HealthInput i, HealthWeights w)
    {
        double availability = Math.Min(100, 0.6 * Math.Min(100, i.HoursToCashout / 72 * 100) + 0.4 * Math.Min(100, i.MinFillPct * 100 / 60));
        double cashouts = Math.Max(0, 100 - i.CashoutEvents30d * 20);
        double rate = i.Transactions30d == 0 ? 0 : (double)(i.Rejects30d + i.Reversals30d) / i.Transactions30d;
        double rejects = Math.Max(0, 100 - rate * 1000);
        double reliability = i.Wape == null ? 50 : 100 * (1 - Math.Min(1, i.Wape.Value));
        double anomalies = Math.Max(0, 100 - 25 * i.OpenAnomalies7d);
        double tw = w.CashAvailability + w.Cashouts + w.RejectsAndReversals + w.ForecastReliability + w.Anomalies;
        double score = (availability * w.CashAvailability + cashouts * w.Cashouts + rejects * w.RejectsAndReversals + reliability * w.ForecastReliability + anomalies * w.Anomalies) / tw;
        return (Math.Round(score, 1), new Dictionary<string, double> { ["cashAvailability"] = availability, ["cashouts"] = cashouts, ["rejectsReversals"] = rejects, ["forecastReliability"] = reliability, ["anomalies"] = anomalies });
    }
}
