using Ktc.Application.Models;

namespace Ktc.Application.CashPlan;

/// <summary>What is known about one note value of an ATM when its order rule runs.</summary>
public record AtmDenomState(int Denomination, int Current, int Capacity, long? Loaded, double[] DailyNotes, bool HasHistory);

/// <summary>
/// Turns the settings and the workbook's per-ATM flags into the planner's rule for one ATM: the workbook order rule where it is selected,
/// and never order / always add / TG for both rules. Loaded counts come from KTC and the snapshots, never from a generated order.
/// </summary>
public static class AtmRules
{
    public record Outcome(Action<AtmPlan, bool> Apply, decimal? FillBaseValue, bool Forced, bool NoSameSite, List<string> Check);

    public static Outcome For(ForecastingSettings s, CashAtmData? wb, IReadOnlyList<AtmDenomState> dens, DateTime? loadedAtUtc, DateTime positionUtc, DateTime nowUtc)
    {
        var workbook = string.Equals(s.OrderRule, OrderRules.Workbook, StringComparison.OrdinalIgnoreCase);
        var basis = s.FillBasis is { Length: > 0 } b ? b : workbook ? FillBases.LastConfirmedLoad : FillBases.CassetteCapacity;
        var lastLoad = string.Equals(basis, FillBases.LastConfirmedLoad, StringComparison.OrdinalIgnoreCase);
        decimal? loadedValue = dens.Count > 0 && dens.All(d => d.Loaded != null) ? dens.Sum(d => (decimal)d.Loaded!.Value * d.Denomination) : null;
        var check = new List<string>();
        if (!workbook && lastLoad && loadedValue == null) check.Add("last load unknown, so fill is measured against capacity");

        var workbookDecision = workbook ? Decide(s, wb, dens, lastLoad, loadedValue, loadedAtUtc, positionUtc, nowUtc) : null;
        if (workbookDecision?.Decision.Status is WorkbookStatus.CheckManually or WorkbookStatus.NoCashPosition or WorkbookStatus.LoadedAwaitingPosition)
            check.Add(workbookDecision.Decision.Reason.Length > 0 ? workbookDecision.Decision.Reason : workbookDecision.Decision.Status);

        void Apply(AtmPlan plan, bool forced)
        {
            if (workbookDecision != null)
            {
                var d = workbookDecision.Decision;
                if (forced && !d.IsOrder && wb?.NeverOrder != true) d = Decide(s, (wb ?? Empty) with { AlwaysAdd = true }, dens, lastLoad, loadedValue, loadedAtUtc, positionUtc, nowUtc).Decision;
                plan.Comments.Clear();
                plan.NeedsVisit = d.IsOrder && d.LoadNotes.Values.Sum() > 0;
                foreach (var dp in plan.Denoms) dp.LoadNotes = d.LoadNotes.GetValueOrDefault(dp.Denomination);
                if (plan.NeedsVisit)
                {
                    var tz = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
                    var at = workbookDecision.OrderDate.ToDateTime(new TimeOnly(d.DeliveryHour ?? 16, 0));
                    plan.VisitStartUtc = TimeZoneInfo.ConvertTimeToUtc(at, tz);
                    plan.VisitEndUtc = plan.VisitStartUtc.Value.AddHours(s.VisitWindowHours);
                    plan.Priority ??= Priority.P4;
                    plan.Comments.Add($"Workbook rule: {d.Reason}." + (d.DeliverySlot is { Length: > 0 } slot ? $" {slot}." : ""));
                    if (d.CashLeftDays is { } left) plan.Comments.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Cash left {left:0.00} days."));
                    plan.Comments.AddRange(d.Warnings);
                }
                else plan.Priority = null;
            }
            if (loadedAtUtc > positionUtc && workbookDecision == null && !forced)
            {
                plan.NeedsVisit = false; plan.Priority = null; plan.Comments.Add("Loaded after the last cash reading; waiting for a new one.");
            }
            if (wb?.NeverOrder == true) { plan.NeedsVisit = false; plan.Priority = null; plan.Comments.Add("Marked 'never order' in the workbook."); }
            if (wb?.IsTg == true) plan.Comments.Add("TG machine.");
        }

        // the workbook rule always measures against its own basis; the planner only when last load is chosen
        return new(Apply, lastLoad ? loadedValue : null, !workbook && wb is { AlwaysAdd: true, NeverOrder: false }, workbook, check);
    }

    private static readonly CashAtmData Empty = new(null, null, new Dictionary<int, double>(), new Dictionary<int, int>());

    private record Decided(WorkbookDecision Decision, DateOnly OrderDate);

    private static Decided Decide(ForecastingSettings s, CashAtmData? wb, IReadOnlyList<AtmDenomState> dens, bool lastLoad, decimal? loadedValue,
        DateTime? loadedAtUtc, DateTime positionUtc, DateTime nowUtc)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), tz));
        var offset = Math.Clamp(s.Workbook.OrderDateOffsetDays, 0, 7);
        var orderDate = today.AddDays(offset);
        var max = dens.ToDictionary(d => d.Denomination, d => wb?.MaxFor(d.Denomination) ?? d.Capacity);

        double? orderDay = null, coverAed = null; Dictionary<int, double>? cover = null; var peakDays = 0;
        if (string.Equals(s.Workbook.Usage, "Workbook", StringComparison.OrdinalIgnoreCase) && wb?.NormalDailyAed > 0)
        {
            (orderDay, cover, peakDays, coverAed) = WorkbookOrderRule.UsageFromPrior(wb.NormalDailyAed, wb.PeakDailyAed, wb.Mix, orderDate, s.CoverageDays, s.Peak.InSalaryWindow);
            cover = cover?.Where(x => max.ContainsKey(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        }
        else if (dens.Any(d => d.HasHistory))
        {
            cover = dens.ToDictionary(d => d.Denomination, d => d.DailyNotes.Skip(offset).Take(s.CoverageDays).Sum());
            orderDay = dens.Sum(d => d.DailyNotes.Skip(offset).Take(1).Sum() * d.Denomination);
        }

        var input = new WorkbookRuleInput
        {
            AtmId = "", NeverOrder = wb?.NeverOrder == true, AlwaysAdd = wb?.AlwaysAdd == true, DefaultDeliverySlot = wb?.DeliverySlot,
            LoadModel = s.Workbook.LoadModel, FillBasis = lastLoad ? FillBases.LastConfirmedLoad : FillBases.CassetteCapacity,
            PositionAtUtc = positionUtc, RemainingAed = dens.Sum(d => (decimal)d.Current * d.Denomination),
            BaselineLoadedAtUtc = loadedAtUtc, BaselineAed = loadedValue,
            BaselineNotes = loadedValue == null ? null : dens.ToDictionary(d => d.Denomination, d => (int)d.Loaded!.Value),
            NotesAtVisit = dens.ToDictionary(d => d.Denomination, d => Math.Max(0, d.Current - d.DailyNotes.Take(offset).Sum())),
            MaxNotes = max, UsageOrderDayAed = orderDay, UsageToOrderDayEndAed = orderDay, CoverDemandNotes = cover, CoverDemandAed = coverAed, PeakDaysInCover = peakDays,
        };
        return new(WorkbookOrderRule.Evaluate(input, s), orderDate);
    }
}
