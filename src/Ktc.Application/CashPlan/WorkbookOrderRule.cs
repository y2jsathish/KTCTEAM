namespace Ktc.Application.CashPlan;

/// <summary>Order decision states, named after the workbook's Machines!Z values.</summary>
public static class WorkbookStatus
{
    public const string Excluded = "Excluded";
    public const string Order = "Order";
    public const string NotNeeded = "Not needed";
    public const string NoCashPosition = "No cash position";
    public const string LoadedAwaitingPosition = "Loaded - wait for new position";
    public const string CheckManually = "Check manually";
}

public static class LoadModels { public const string FullSwap = "FullSwap"; public const string TopUp = "TopUp"; }
public static class FillBases { public const string LastConfirmedLoad = "LastLoad"; public const string CassetteCapacity = "Capacity"; }

/// <summary>Everything the workbook rule needs for one ATM. Amounts in AED, notes per denomination.</summary>
public record WorkbookRuleInput
{
    public required string AtmId { get; init; }
    public bool NeverOrder { get; init; }
    public bool AlwaysAdd { get; init; }
    public string? DefaultDeliverySlot { get; init; }
    public string LoadModel { get; init; } = LoadModels.FullSwap;
    public string FillBasis { get; init; } = FillBases.LastConfirmedLoad;

    /// <summary>Latest cash position (Machines!R, S).</summary>
    public DateTime? PositionAtUtc { get; init; }
    public decimal? RemainingAed { get; init; }
    /// <summary>Remaining notes per denomination at the visit (TopUp only). Falls back to the latest position.</summary>
    public IReadOnlyDictionary<int, double>? NotesAtVisit { get; init; }

    /// <summary>Last CONFIRMED physical loading (Machines!T, U). Generated orders never feed this.</summary>
    public DateTime? BaselineLoadedAtUtc { get; init; }
    public decimal? BaselineAed { get; init; }
    public IReadOnlyDictionary<int, int>? BaselineNotes { get; init; }
    public string? BaselineSource { get; init; }

    /// <summary>Maximum notes per denomination (Machines!N:P). A denomination without a maximum is not ordered.</summary>
    public required IReadOnlyDictionary<int, int> MaxNotes { get; init; }

    /// <summary>Usage on the order day (Machines!W). Null = no usage trend.</summary>
    public double? UsageOrderDayAed { get; init; }
    /// <summary>Cash used from the position until the end of the order day, for the 20% test. Workbook: equals W.</summary>
    public double? UsageToOrderDayEndAed { get; init; }
    /// <summary>Notes needed per denomination over the cover days, before the utilisation uplift (AD × mix ÷ denomination × utilisation).</summary>
    public IReadOnlyDictionary<int, double>? CoverDemandNotes { get; init; }
    /// <summary>AED needed over the cover days before the uplift (workbook: AC×J + (B6−AC)×I). Defaults to the sum of CoverDemandNotes.</summary>
    public double? CoverDemandAed { get; init; }
    public int PeakDaysInCover { get; init; }
}

public class WorkbookDecision
{
    public string AtmId { get; init; } = "";
    public string Status { get; set; } = WorkbookStatus.NotNeeded;
    public string Reason { get; set; } = "";
    public double? FillPct { get; set; }               // V, 0..1
    public double? ForecastEndOfDayPct { get; set; }   // X, 0..1
    public double? CashLeftDays { get; set; }          // Y
    public int PeakDaysInCover { get; set; }           // AC
    public double? LoadNeededAed { get; set; }         // AD
    public bool FullLoad { get; set; }                 // AE
    public Dictionary<int, int> LoadNotes { get; } = new();   // AF:AH
    public decimal TotalAed => LoadNotes.Sum(kv => (decimal)kv.Key * kv.Value);   // AI
    public string? DeliverySlot { get; set; }          // AJ
    public int? DeliveryHour { get; set; }
    public string LoadModel { get; set; } = LoadModels.FullSwap;
    public string FillBasis { get; set; } = FillBases.LastConfirmedLoad;
    public List<string> Warnings { get; } = new();
    public bool IsOrder => Status == WorkbookStatus.Order;
}

/// <summary>
/// The Brinks workbook order rule (Machines!V:AJ and Logics), as a pure function. Reproduces the workbook's 195 rows exactly when fed the
/// workbook's own inputs (UsageSource = Prior). Thresholds come from settings, never constants. Unlike the workbook's SaveOrderAsLoaded
/// macro, nothing here writes a baseline: the baseline is supplied by the caller from confirmed physical loadings only.
/// </summary>
public static class WorkbookOrderRule
{
    const double Eps = 1e-9;

    public static WorkbookDecision Evaluate(WorkbookRuleInput i, ForecastingSettings s)
    {
        var d = new WorkbookDecision { AtmId = i.AtmId, LoadModel = i.LoadModel, FillBasis = i.FillBasis, PeakDaysInCover = i.PeakDaysInCover };
        double capacityAed = i.MaxNotes.Sum(kv => (double)kv.Key * kv.Value);
        double? denominator = i.FillBasis == FillBases.CassetteCapacity ? (capacityAed > 0 ? capacityAed : null)
                            : (i.BaselineAed is > 0 ? (double)i.BaselineAed.Value : null);
        double? remaining = i.RemainingAed == null ? null : (double)i.RemainingAed.Value;
        double? w = i.UsageOrderDayAed;

        if (remaining != null && denominator != null) d.FillPct = remaining / denominator;
        if (d.FillPct != null && w != null) d.ForecastEndOfDayPct = (remaining!.Value - (i.UsageToOrderDayEndAed ?? w.Value)) / denominator!.Value;
        if (remaining != null && w is > 0) d.CashLeftDays = remaining / w;
        if (i.CoverDemandNotes != null && i.CoverDemandNotes.Count > 0)
            d.LoadNeededAed = (i.CoverDemandAed ?? i.CoverDemandNotes.Sum(kv => kv.Value * kv.Key)) / (s.TargetUtilizationPct / 100.0);
        if (d.LoadNeededAed != null && capacityAed > 0 && i.MaxNotes.Count > 0) d.FullLoad = d.LoadNeededAed >= capacityAed - Eps;

        double fillTrigger = s.CurrentFillTriggerPct / 100.0, projTrigger = s.ProjectedRemainingTriggerPct / 100.0;

        // ---- status (Machines!Z), in the workbook's order of precedence ----
        if (i.NeverOrder) { d.Status = WorkbookStatus.Excluded; return d; }
        if (i.AlwaysAdd) { d.Status = WorkbookStatus.Order; d.Reason = "Added by you"; }
        else if (remaining == null) { d.Status = WorkbookStatus.NoCashPosition; return d; }
        else if (i.BaselineLoadedAtUtc != null && i.PositionAtUtc != null && i.BaselineLoadedAtUtc > i.PositionAtUtc)
        { d.Status = WorkbookStatus.LoadedAwaitingPosition; return d; }
        else if (d.FillPct == null || d.FillPct > 1)
        {
            d.Status = WorkbookStatus.CheckManually;
            d.Reason = denominator == null ? (i.FillBasis == FillBases.CassetteCapacity ? "No cassette maximums" : "No confirmed load") : "Remaining is more than load - confirm the last loading";
            return d;
        }
        else if (w == null)
        {
            if (d.FillPct <= fillTrigger + Eps) { d.Status = WorkbookStatus.Order; d.Reason = $"At {d.FillPct:0.0%} now (no usage trend)"; }
            else { d.Status = WorkbookStatus.NotNeeded; d.Reason = $"No usage trend yet - only the {s.CurrentFillTriggerPct:0}% rule used"; return d; }
        }
        else if (d.FillPct <= fillTrigger + Eps) { d.Status = WorkbookStatus.Order; d.Reason = $"At {d.FillPct:0.0%} now"; }
        else if (d.ForecastEndOfDayPct <= projTrigger + Eps) { d.Status = WorkbookStatus.Order; d.Reason = $"Forecast {Math.Max(0, d.ForecastEndOfDayPct!.Value):0.0%} end of day"; }
        else { d.Status = WorkbookStatus.NotNeeded; return d; }

        // ---- load (Machines!AD:AH) ----
        int bundle = Math.Max(1, s.BundleSizeNotes);
        var dens = d.LoadNeededAed == null && i.BaselineNotes != null ? i.MaxNotes.Keys.Union(i.BaselineNotes.Keys) : i.MaxNotes.Keys;
        foreach (var den in dens.OrderByDescending(x => x))
        {
            int max = i.MaxNotes.TryGetValue(den, out var mx) ? mx : int.MaxValue;
            int? target;
            if (d.LoadNeededAed == null)
            {
                target = s.Workbook.RepeatLastLoadWhenNoUsage && i.BaselineNotes != null && i.BaselineNotes.TryGetValue(den, out var last) ? last : (s.Workbook.RepeatLastLoadWhenNoUsage ? 0 : null);
                if (target == null) continue;
            }
            else if (d.FullLoad) target = max;
            else
            {
                double need = (i.CoverDemandNotes!.TryGetValue(den, out var n) ? n : 0) / (s.TargetUtilizationPct / 100.0);
                target = Math.Min(max, (int)(Math.Ceiling(need / bundle - Eps) * bundle));
            }
            int load = target.Value;
            if (i.LoadModel == LoadModels.TopUp)
            {
                double atVisit = i.NotesAtVisit != null && i.NotesAtVisit.TryGetValue(den, out var v) ? v : 0;
                load = Math.Max(0, (int)(Math.Ceiling((target.Value - atVisit) / bundle - Eps) * bundle));
                load = Math.Min(load, Math.Max(0, max - (int)Math.Ceiling(atVisit)));
            }
            var clamp = s.Workbook.Clamps.FirstOrDefault(c => c.Denomination == den);
            if (clamp != null)
            {
                int before = load;
                load = Math.Min(clamp.MaxNotes, Math.Max(clamp.MinNotes, load));
                if (load > max) d.Warnings.Add($"AED{den}: minimum {clamp.MinNotes} notes is above this ATM's maximum {max}.");
                else if (load != before) d.Warnings.Add($"AED{den}: {before} notes clamped to {load} (allowed {clamp.MinNotes}-{clamp.MaxNotes}).");
            }
            d.LoadNotes[den] = load;
        }
        if (d.LoadNeededAed == null) d.Warnings.Add(i.BaselineNotes == null ? "No usage trend and no confirmed load notes to repeat." : "No usage trend: repeating the last confirmed load.");

        // ---- delivery slot (Machines!AJ) ----
        if (d.FillPct == null) { d.DeliverySlot = i.DefaultDeliverySlot; }
        else
        {
            int pct = (int)Math.Max(0, Math.Round(d.FillPct.Value * 100, MidpointRounding.AwayFromZero));
            var band = s.Workbook.DeliverySlots.Where(b => b.FromPct <= pct).OrderBy(b => b.FromPct).LastOrDefault();
            d.DeliverySlot = band?.Name ?? i.DefaultDeliverySlot; d.DeliveryHour = band?.Hour;
        }
        return d;
    }

    /// <summary>
    /// Workbook usage from imported rates (Machines!I:M): W on the order day and notes needed over the cover days. Peak days use the peak rate.
    /// </summary>
    public static (double? orderDayAed, Dictionary<int, double>? coverNotes, int peakDays, double? coverAed) UsageFromPrior(
        decimal? normalAed, decimal? peakAed, IReadOnlyDictionary<int, double>? mix, DateOnly orderDate, int coverDays, Func<DateOnly, bool> isPeak)
    {
        if (normalAed == null) return (null, null, 0, null);
        double normal = (double)normalAed.Value, peak = (double)(peakAed ?? normalAed.Value);
        int peakDays = Enumerable.Range(0, coverDays).Count(k => isPeak(orderDate.AddDays(k)));
        double w = isPeak(orderDate) ? peak : normal;
        double cover = peakDays * peak + (coverDays - peakDays) * normal;
        var notes = mix?.ToDictionary(kv => kv.Key, kv => cover * kv.Value / kv.Key);
        return (w, notes, peakDays, cover);
    }
}
