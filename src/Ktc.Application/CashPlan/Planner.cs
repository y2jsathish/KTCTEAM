
namespace Ktc.Application.CashPlan;

public class DenomInput
{
    public int Denomination { get; init; }
    public int CurrentNotes { get; init; }
    public int CapacityNotes { get; init; }
    /// <summary>Daily forecast, index 0 = today (local date). Needs at least 9 entries.</summary>
    public double[] DailyMean { get; init; } = Array.Empty<double>();
    public double Sigma { get; init; }
}

public class PlanInput
{
    public required string AtmId { get; init; }
    public string AtmName { get; init; } = "";
    public string Region { get; init; } = "";
    public string SiteId { get; init; } = "";
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public required IReadOnlyList<DenomInput> Denominations { get; init; }
    /// <summary>Share of daily demand per local hour, weekday and weekend shapes; each sums to 1.</summary>
    public double[] WeekdayShape { get; init; } = DefaultShape;
    public double[] WeekendShape { get; init; } = DefaultShape;
    public double Confidence { get; init; } = 50;
    public required ForecastingSettings Settings { get; init; }
    public required DateTime AsOfUtc { get; init; }
    public Func<DateOnly, bool>? IsWeekend { get; init; }
    public DateTime? ForcedVisitUtc { get; init; }
    public bool ForceTrigger { get; init; }
    /// <summary>Cash loaded last time: when set, fill % is measured against it instead of the capacity.</summary>
    public decimal? FillBaseValue { get; init; }
    /// <summary>Changes the planner's result for this ATM (workbook rule, permanent flags). The flag says a visit is forced.</summary>
    public Action<AtmPlan, bool>? Rule { get; init; }
    public bool NoSameSiteAddOn { get; init; }
    /// <summary>Marked 'never order': not even suggested as a same-site hint.</summary>
    public bool NeverOrder { get; init; }

    /// <summary>Typical ATM withdrawal profile when no ATM-specific profile exists yet (quiet at night, peaks 11-14 and 17-20).</summary>
    public static readonly double[] DefaultShape = Normalize(new double[] { 1, .5, .3, .3, .5, 1, 2, 3.5, 5, 6, 6.5, 7.5, 8, 7.5, 6.5, 6, 6.5, 7.5, 8, 7, 5.5, 4, 2.5, 1.5 });
    public static double[] Normalize(double[] v) { var s = v.Sum(); return v.Select(x => x / s).ToArray(); }
}

public class DenomPlan
{
    public int Denomination { get; init; }
    public int CurrentNotes { get; init; }
    public int LoadNotes { get; set; }
    public DateTime? CashoutUtc { get; init; }
    public double ForecastDailyNotes { get; init; }
}

public class AtmPlan
{
    public string AtmId { get; init; } = "";
    public string Region { get; init; } = "";
    public string SiteId { get; init; } = "";
    public DateTime AsOfUtc { get; init; }
    public decimal CurrentCash { get; init; }
    public decimal CapacityValue { get; init; }
    public decimal CurrentPct { get; init; }
    public decimal ForecastConsumption { get; init; }
    public decimal ForecastRemainingCash { get; init; }      // at end of next local day
    public decimal ForecastPct { get; init; }
    public DateTime? ExpectedCashoutUtc { get; init; }
    public double? HoursToCashout { get; init; }
    public RiskLevel Risk { get; init; }
    public Priority? Priority { get; set; }
    public bool NeedsVisit { get; set; }
    public bool TriggerProjected20 { get; init; }
    public bool TriggerFill45 { get; init; }
    public bool TriggerCashoutWindow { get; init; }
    public DateTime? VisitStartUtc { get; set; }
    public DateTime? VisitEndUtc { get; set; }
    public List<DenomPlan> Denoms { get; init; } = new();
    public decimal LoadAmount => Denoms.Sum(d => (decimal)d.LoadNotes * d.Denomination);
    public int LoadNotesTotal => Denoms.Sum(d => d.LoadNotes);
    public double Confidence { get; init; }
    public List<string> Comments { get; } = new();
    public bool IsSameSiteAddOn { get; set; }
    public bool IsManualOverride { get; set; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
}

public static class ReplenishmentPlanner
{
    // ---------- single ATM ----------
    public static AtmPlan PlanAtm(PlanInput inp)
    {
        var plan = Plan(inp);
        inp.Rule?.Invoke(plan, inp.ForceTrigger);
        return plan;
    }

    static AtmPlan Plan(PlanInput inp)
    {
        var s = inp.Settings;
        var tz = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
        DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        DateTime ToUtc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        var nowLocal = ToLocal(inp.AsOfUtc);
        var today = DateOnly.FromDateTime(nowLocal);
        bool Weekend(DateOnly d) => inp.IsWeekend?.Invoke(d) ?? (d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        double Share(DateTime local) => (Weekend(DateOnly.FromDateTime(local)) ? inp.WeekendShape : inp.WeekdayShape)[local.Hour];

        var rules = s.Denominations.Where(d => d.Enabled).ToDictionary(d => d.Value);
        var dens = inp.Denominations.Where(d => rules.ContainsKey(d.Denomination)).ToList();

        // expected demand (notes) between two local times, hour by hour
        double Demand(DenomInput d, DateTime from, DateTime to)
        {
            double total = 0; var t = from;
            while (t < to)
            {
                var hourEnd = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0).AddHours(1);
                var segEnd = hourEnd < to ? hourEnd : to;
                int dayIdx = DateOnly.FromDateTime(t).DayNumber - today.DayNumber;
                if (dayIdx >= 0 && dayIdx < d.DailyMean.Length)
                    total += d.DailyMean[dayIdx] * Share(t) * (segEnd - t).TotalHours;
                t = segEnd;
            }
            return total;
        }

        decimal curValue = dens.Sum(d => (decimal)d.CurrentNotes * d.Denomination);
        decimal capValue = dens.Sum(d => (decimal)d.CapacityNotes * d.Denomination);
        decimal fillBase = inp.FillBaseValue is > 0 ? inp.FillBaseValue.Value : capValue;
        decimal curPct = fillBase == 0 ? 0 : curValue / fillBase * 100;

        // projected remaining at the end of the next local day (Rule 2)
        var endNext = today.AddDays(1).ToDateTime(new TimeOnly(23, 59, 59));
        decimal projValue = 0, consumed = 0;
        foreach (var d in dens)
        {
            double used = Demand(d, nowLocal, endNext);
            projValue += (decimal)Math.Max(0, d.CurrentNotes - used) * d.Denomination;
            consumed += (decimal)Math.Min(d.CurrentNotes, used) * d.Denomination;
        }
        decimal projPct = fillBase == 0 ? 0 : projValue / fillBase * 100;

        // cashout time per denomination (expected demand, hourly resolution, 7 day scan)
        var denomPlans = new List<DenomPlan>();
        DateTime? firstCashoutLocal = null;
        foreach (var d in dens)
        {
            DateTime? co = null; double cum = 0; var t = nowLocal; var limit = nowLocal.AddDays(7);
            if (d.CurrentNotes <= 0) co = nowLocal;
            while (co == null && t < limit)
            {
                var hourEnd = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0).AddHours(1);
                double dm = Demand(d, t, hourEnd);
                if (cum + dm >= d.CurrentNotes && dm > 0) { co = t.AddHours((d.CurrentNotes - cum) / dm * (hourEnd - t).TotalHours); break; }
                cum += dm; t = hourEnd;
            }
            if (co != null && (firstCashoutLocal == null || co < firstCashoutLocal)) firstCashoutLocal = co;
            denomPlans.Add(new DenomPlan { Denomination = d.Denomination, CurrentNotes = d.CurrentNotes, CashoutUtc = co == null ? null : ToUtc(co.Value), ForecastDailyNotes = d.DailyMean.Length > 0 ? d.DailyMean[0] : 0 });
        }
        double? hours = firstCashoutLocal == null ? null : Math.Max(0, (firstCashoutLocal.Value - nowLocal).TotalHours);

        bool t20 = projPct <= (decimal)s.ProjectedRemainingTriggerPct;
        bool t45 = curPct <= (decimal)s.CurrentFillTriggerPct;
        bool tCo = hours != null && hours <= s.PriorityHours.Max();
        bool needs = t20 || t45 || tCo || inp.ForceTrigger;

        Priority? prio = null;
        if (needs)
        {
            prio = hours == null ? Priority.P4 :
                   hours <= s.PriorityHours[0] ? Priority.P1 :
                   hours <= s.PriorityHours[1] ? Priority.P2 :
                   hours <= s.PriorityHours[2] ? Priority.P3 : Priority.P4;
        }
        var risk = hours == null ? RiskLevel.Low : hours <= s.PriorityHours[0] ? RiskLevel.Critical : hours <= s.PriorityHours[1] ? RiskLevel.High : hours <= s.PriorityHours[3] ? RiskLevel.Medium : RiskLevel.Low;

        var plan = new AtmPlan
        {
            AtmId = inp.AtmId, Region = inp.Region, SiteId = inp.SiteId, AsOfUtc = inp.AsOfUtc, CurrentCash = curValue, CapacityValue = capValue,
            CurrentPct = Math.Round(curPct, 1), ForecastConsumption = consumed, ForecastRemainingCash = projValue, ForecastPct = Math.Round(projPct, 1),
            ExpectedCashoutUtc = firstCashoutLocal == null ? null : ToUtc(firstCashoutLocal.Value), HoursToCashout = hours, Risk = risk,
            Priority = prio, NeedsVisit = needs, TriggerProjected20 = t20, TriggerFill45 = t45, TriggerCashoutWindow = tCo,
            Denoms = denomPlans, Confidence = inp.Confidence, Latitude = inp.Latitude, Longitude = inp.Longitude
        };
        if (t20) plan.Comments.Add($"Projected remaining {projPct:0}% at end of next day (<= {s.ProjectedRemainingTriggerPct:0}%).");
        if (t45) plan.Comments.Add($"Current fill {curPct:0}% (<= {s.CurrentFillTriggerPct:0}%).");
        if (tCo) plan.Comments.Add($"Expected cashout in {hours:0.#}h.");
        if (!needs) return plan;

        // ---- visit time ----
        var earliest = nowLocal.AddHours(s.MinLeadTimeHours);
        DateTime visitLocal;
        if (inp.ForcedVisitUtc != null) visitLocal = ToLocal(inp.ForcedVisitUtc.Value);
        else
        {
            var latest = (firstCashoutLocal ?? nowLocal.AddDays(s.CoverageDays)).AddHours(-s.CashoutSafetyBufferHours);
            var cap = earliest.AddDays(s.CoverageDays);
            visitLocal = latest < earliest ? earliest : (latest > cap ? cap : latest);
            visitLocal = SnapToOperatingHours(visitLocal, earliest, s);
            if (firstCashoutLocal != null && visitLocal > firstCashoutLocal) plan.Comments.Add("Earliest feasible visit is after the predicted cashout, expect an outage until replenished.");
        }
        plan.VisitStartUtc = ToUtc(visitLocal);
        plan.VisitEndUtc = ToUtc(visitLocal.AddHours(s.VisitWindowHours));

        // ---- load sizing per denomination ----
        double z = Stats.NormInv(s.ServiceLevel);
        var denomByValue = dens.ToDictionary(d => d.Denomination);
        bool anyLoad = false;
        foreach (var dp in denomPlans)
        {
            var d = denomByValue[dp.Denomination]; var rule = rules[dp.Denomination];
            double remAtVisit = Math.Max(0, d.CurrentNotes - Demand(d, nowLocal, visitLocal));
            double demandCover = Demand(d, visitLocal, visitLocal.AddDays(s.LoadCoverageDays));
            double demandMin = Demand(d, visitLocal, visitLocal.AddDays(s.CoverageDays));
            double required = demandCover + z * d.Sigma * Math.Sqrt(s.LoadCoverageDays);
            double minRequired = demandMin + z * d.Sigma * Math.Sqrt(s.CoverageDays);
            double targetCap = d.CapacityNotes * s.TargetUtilizationPct / 100.0;
            double hardCap = d.CapacityNotes * s.MaxFillPct / 100.0;
            double desired = Math.Max(Math.Min(required, targetCap), Math.Min(minRequired, hardCap));
            if (minRequired > targetCap) plan.Comments.Add($"AED{dp.Denomination}: {s.CoverageDays}-day cover needs more than the {s.TargetUtilizationPct:0}% target fill, loading above target.");
            double need = desired - remAtVisit;
            dp.LoadNotes = Constrain(need, hardCap - remAtVisit, rule, s.BundleSizeNotes, plan.Comments, dp.Denomination);
            anyLoad |= dp.LoadNotes > 0;
        }
        if (!anyLoad && (t20 || t45 || inp.ForceTrigger))
        {
            // rule triggered (or same-site / manual add-on) but forecast demand is tiny: top up low cassettes to the target fill
            double topUpBelow = inp.ForceTrigger ? Math.Max(s.CurrentFillTriggerPct, s.SameSiteTriggerPct) : s.CurrentFillTriggerPct;
            foreach (var dp in denomPlans)
            {
                var d = denomByValue[dp.Denomination]; var rule = rules[dp.Denomination];
                if (d.CapacityNotes == 0 || d.CurrentNotes * 100.0 / d.CapacityNotes > topUpBelow) continue;
                double need = d.CapacityNotes * s.TargetUtilizationPct / 100.0 - d.CurrentNotes;
                dp.LoadNotes = Constrain(need, d.CapacityNotes * s.MaxFillPct / 100.0 - d.CurrentNotes, rule, s.BundleSizeNotes, plan.Comments, dp.Denomination);
            }
            if (denomPlans.Any(x => x.LoadNotes > 0)) plan.Comments.Add("Top-up to target fill (rule trigger with low forecast demand).");
        }
        if (denomPlans.All(x => x.LoadNotes == 0)) { plan.NeedsVisit = false; plan.Comments.Add("No load required after sizing."); }
        return plan;
    }

    static int Constrain(double need, double room, DenominationRule rule, int bundle, List<string> comments, int den)
    {
        if (need <= 0 || room <= 0) return 0;
        int bn = Math.Max(1, bundle);
        int load = (int)(Math.Ceiling(need / bn) * bn);
        if (load < rule.MinLoadNotes) load = rule.MinLoadNotes;
        if (load > rule.MaxLoadNotes) { load = rule.MaxLoadNotes; comments.Add($"AED{den}: load capped at configured maximum {rule.MaxLoadNotes}."); }
        int roomNotes = (int)(Math.Floor(room / bn) * bn);
        if (load > roomNotes) { load = roomNotes; comments.Add($"AED{den}: load limited by free cassette space."); }
        if (load > 0 && load < rule.MinLoadNotes) comments.Add($"AED{den}: load {load} is below minimum {rule.MinLoadNotes} because the cassette has no more room.");
        return Math.Max(0, load);
    }

    public static DateTime SnapToOperatingHours(DateTime local, DateTime earliest, ForecastingSettings s)
    {
        var d = local.Date;
        if (local.Hour < s.OperatingStartHour) local = d.AddHours(s.OperatingStartHour);
        else if (local.Hour + local.Minute / 60.0 > s.OperatingEndHour - s.VisitWindowHours)
        {
            var earlier = d.AddHours(s.OperatingEndHour - s.VisitWindowHours);
            local = earlier >= earliest ? earlier : d.AddDays(1).AddHours(s.OperatingStartHour);
        }
        local = new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0);
        return local < earliest ? SnapToOperatingHours(earliest.AddMinutes(59).Date.AddHours(earliest.AddMinutes(59).Hour), earliest, s) : local;
    }

    // ---------- fleet ----------
    public record OverrideInfo(OverrideType Type, Dictionary<int, int>? Loads, DateTime? VisitUtc, Priority? Priority, string Reason);

    public class FleetPlan
    {
        public List<AtmPlan> All { get; init; } = new();
        public List<AtmPlan> Visits => All.Where(p => p.NeedsVisit).ToList();
        public List<TripPlan> Trips { get; init; } = new();
    }

    public static FleetPlan PlanFleet(IReadOnlyList<PlanInput> inputs, IReadOnlyDictionary<string, List<OverrideInfo>>? overrides = null)
    {
        overrides ??= new Dictionary<string, List<OverrideInfo>>();
        var plans = new Dictionary<string, AtmPlan>();
        var byId = inputs.ToDictionary(i => i.AtmId);
        foreach (var inp in inputs)
        {
            overrides.TryGetValue(inp.AtmId, out var ov);
            if (ov?.Any(o => o.Type == OverrideType.Exclude) == true)
            {
                var p0 = PlanAtm(inp); p0.NeedsVisit = false; p0.IsManualOverride = true;
                p0.Comments.Add("Excluded by manual override: " + ov.First(o => o.Type == OverrideType.Exclude).Reason);
                plans[inp.AtmId] = p0; continue;
            }
            bool force = ov?.Any(o => o.Type == OverrideType.ForceInclude) == true;
            var visit = ov?.FirstOrDefault(o => o.Type == OverrideType.SetVisitTime)?.VisitUtc;
            var plan = PlanAtm(force || visit != null ? Clone(inp, visit, force || visit != null) : inp);
            if (ov != null) ApplyOverrides(plan, ov);
            plans[inp.AtmId] = plan;
        }

        // Rule 5: same-site add-ons
        var s0 = inputs.FirstOrDefault()?.Settings;
        if (s0 is { SameSiteOptimizationEnabled: true })
        {
            foreach (var grp in plans.Values.Where(p => !string.IsNullOrEmpty(p.SiteId)).GroupBy(p => p.SiteId))
            {
                var primary = grp.Where(p => p.NeedsVisit && p.VisitStartUtc != null).OrderBy(p => p.Priority).ThenBy(p => p.VisitStartUtc).FirstOrDefault();
                if (primary == null) continue;
                foreach (var other in grp.Where(p => !p.NeedsVisit && p.AtmId != primary.AtmId && !p.IsManualOverride))
                {
                    var own = byId[other.AtmId];
                    if (!own.Settings.SameSiteOptimizationEnabled || (double)other.CurrentPct > own.Settings.SameSiteTriggerPct) continue;
                    if (own.NoSameSiteAddOn)
                    {
                        // the workbook rule decides the order itself, so a neighbour is only pointed out
                        if (!own.NeverOrder) primary.Comments.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"Same-site hint: {(own.AtmName is { Length: > 0 } n ? n : own.AtmId)} at this site is at {other.CurrentPct:0}% and not in the order."));
                        continue;
                    }
                    var addon = PlanAtm(Clone(byId[other.AtmId], primary.VisitStartUtc, true));
                    if (addon.NeedsVisit && addon.LoadAmount > 0)
                    {
                        addon.IsSameSiteAddOn = true;
                        addon.Priority = primary.Priority;
                        addon.Comments.Add($"Same-site add-on: visiting {primary.AtmId} at this site, fill {other.CurrentPct:0}% <= {own.Settings.SameSiteTriggerPct:0}%.");
                        plans[other.AtmId] = addon;
                    }
                }
            }
        }
        var list = plans.Values.OrderBy(p => p.Priority ?? Priority.P4).ThenBy(p => p.VisitStartUtc).ToList();
        return new FleetPlan { All = list, Trips = s0 == null ? new() : TripPlanner.Build(list.Where(p => p.NeedsVisit).ToList(), s0) };
    }

    static PlanInput Clone(PlanInput i, DateTime? visit, bool force) => new()
    {
        AtmId = i.AtmId, AtmName = i.AtmName, Region = i.Region, SiteId = i.SiteId, Latitude = i.Latitude, Longitude = i.Longitude,
        Denominations = i.Denominations, WeekdayShape = i.WeekdayShape, WeekendShape = i.WeekendShape, Confidence = i.Confidence,
        Settings = i.Settings, AsOfUtc = i.AsOfUtc, IsWeekend = i.IsWeekend, ForcedVisitUtc = visit, ForceTrigger = force,
        FillBaseValue = i.FillBaseValue, Rule = i.Rule, NoSameSiteAddOn = i.NoSameSiteAddOn, NeverOrder = i.NeverOrder
    };

    static void ApplyOverrides(AtmPlan plan, List<OverrideInfo> ov)
    {
        foreach (var o in ov)
        {
            switch (o.Type)
            {
                case OverrideType.SetLoad when o.Loads != null:
                    foreach (var dp in plan.Denoms) if (o.Loads.TryGetValue(dp.Denomination, out var n)) dp.LoadNotes = n;
                    plan.NeedsVisit = plan.Denoms.Any(d => d.LoadNotes > 0); break;
                case OverrideType.SetPriority when o.Priority != null: plan.Priority = o.Priority; break;
                case OverrideType.SetVisitTime when o.VisitUtc != null: plan.VisitStartUtc = o.VisitUtc; plan.VisitEndUtc = o.VisitUtc.Value.AddHours(2); break;
                case OverrideType.ForceInclude: break;
            }
            plan.IsManualOverride = true;
            plan.Comments.Add($"Manual override ({o.Type}): {o.Reason}");
        }
    }
}
