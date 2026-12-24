using System.Text.RegularExpressions;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.Services;

/// <summary>
/// Cash planning (phase 1): runs the ensemble forecast and the replenishment rules on the data the portal already stores.
/// Demand per denomination and day = drop in notes between consecutive daily snapshots; days where the count went up (replenishment or
/// recycled deposits) or a day is missing are skipped, so demand on those days is unknown, not zero. Current notes come from the latest
/// estate forecast. Result is a recommendation only.
/// </summary>
public partial class CashPlanService : ICashPlanService, ICashViewsService
{
    private static readonly Regex NotDispensing = new(@"reject|retract|cash\s*-?\s*in\b|deposit|escrow", RegexOptions.IgnoreCase);
    private static readonly ForecastEnsemble Ensemble = new(new IDemandModel[] { new WeekdayProfileModel(), new HoltWintersModel(), new CalendarRidgeModel() });

    private readonly ICashForecastService _cash; private readonly IDashboardService _dash; private readonly IUnitOfWork _uow;
    private readonly CashForecastOptions _cf; private readonly ForecastingSettings _base; private readonly PortalClock _clock;

    public CashPlanService(ICashForecastService cash, IDashboardService dash, IUnitOfWork uow, IOptions<CashForecastOptions> cf, IOptions<ForecastingSettings> s, PortalClock clock)
    { _cash = cash; _dash = dash; _uow = uow; _cf = cf.Value; _base = s.Value; _clock = clock; }

    public Task<CashPlanResult> GetPlanAsync(CancellationToken ct = default) => BuildAsync(14, null, ct);

    /// <summary>The plan; <paramref name="details"/>, when given, also receives each ATM's forecast for <paramref name="days"/> days.</summary>
    private async Task<CashPlanResult> BuildAsync(int days, List<ForecastDetail>? details, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow; var today = DateOnly.FromDateTime(_clock.ToLocal(nowUtc));
        var warnings = new List<string>();
        var _s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var ovRows = await _uow.Repo<CashPlanOverride>().Query().AsNoTracking().Where(o => o.Active && o.ValidUntilUtc > nowUtc).ToListAsync(ct);
        var overrides = ovRows.GroupBy(o => o.AtmId).ToDictionary(g => g.Key, g => g.Select(CashPlanSettingsStore.ToInfo).ToList());
        var estate = await _cash.GetEstateAsync(null, ct);
        var meta = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).ToDictionary(a => a.Id);
        var fromDay = today.AddDays(-_s.Models.MaxHistoryDays).ToDateTime(TimeOnly.MinValue);
        var snaps = await _uow.Repo<CashSnapshot>().Query().AsNoTracking().Where(x => x.Day >= fromDay && x.Denomination != null && x.Denomination > 0).ToListAsync(ct);
        var byAtm = snaps.Where(x => !NotDispensing.IsMatch(x.UnitType ?? "") && !NotDispensing.IsMatch(x.Unit)).GroupBy(x => x.AtmId).ToDictionary(g => g.Key, g => g.ToList());

        var hourly = (await _uow.Repo<CashHourlyUsage>().Query().AsNoTracking().Where(h => h.Day >= fromDay).ToListAsync(ct)).GroupBy(h => h.AtmId).ToDictionary(g => g.Key, g => g.ToList());
        var cal = new CalendarModel(_s.Peak);
        var workbook = await CashWorkbookStore.LoadAsync(_uow, ct);
        var inputs = new List<PlanInput>(); int noHistory = 0, fromWorkbook = 0;
        var toCheck = new List<string>(); var never = new List<string>();
        var baselines = await CashLoadingStore.BaselinesAsync(_uow, ct);
        foreach (var a in estate.Atms)
        {
            var units = a.Units.Where(u => u.Denomination is > 0 && !NotDispensing.IsMatch(u.Type) && !NotDispensing.IsMatch(u.Unit)).ToList();
            if (units.Count == 0) continue;
            meta.TryGetValue(a.AtmId, out var m);
            var region = m?.Region is { Length: > 0 } r ? r : "Default";
            var denoms = new List<DenomInput>(); var states = new List<AtmDenomState>(); double confSum = 0; int confN = 0;
            var s = SettingsMerge.ForAtm(_s, a.Client, a.AtmId);
            foreach (var g in units.GroupBy(u => (int)u.Denomination!.Value))
            {
                if (!s.Denominations.Any(d => d.Enabled && d.Value == g.Key)) continue;
                var series = BuildSeries(byAtm.GetValueOrDefault(a.AtmId), g.Key, today, region, cal);
                var future = Enumerable.Range(0, days).Select(i => cal.Flags(today.AddDays(i), region)).ToList();
                var sf = Ensemble.Forecast(series, future, cal, _s.Peak, _s.Models);
                if (sf.ColdStart) noHistory++;
                var mean = sf.Mean;
                var source = !sf.ColdStart ? ForecastSources.Model : mean.Any(x => x > 0) ? ForecastSources.ShortHistory : ForecastSources.None;
                var current = (int)g.Sum(u => u.Notes);
                var wb = workbook.GetValueOrDefault(a.AtmId)?.ForUsage(s.Workbook.Usage);
                states.Add(new(g.Key, current, (int)(_cf.CassetteCapacity * g.Count()), g.All(u => u.Loaded != null) ? g.Sum(u => u.Loaded!.Value) : null, sf.Mean, !sf.ColdStart));
                // too little history for the models: use the workbook's usage for this ATM where it has one
                if (sf.ColdStart && wb?.NotesPerDay(g.Key, false) != null)
                {
                    mean = Enumerable.Range(0, days).Select(i => wb.NotesPerDay(g.Key, s.Peak.InSalaryWindow(today.AddDays(i)))!.Value).ToArray();
                    fromWorkbook++;
                    source = ForecastSources.Workbook;
                }
                // the ATM's own limit when the workbook gives one (never below what it holds now)
                var capacity = wb?.MaxFor(g.Key) is { } max ? Math.Max(max, current) : (int)(_cf.CassetteCapacity * g.Count());
                denoms.Add(new DenomInput { Denomination = g.Key, CurrentNotes = current, CapacityNotes = capacity, DailyMean = mean, Sigma = sf.Sigma });
                details?.Add(new(a.AtmId, g.Key, source == ForecastSources.None ? null : mean, source, sf.ColdStart ? null : sf.EnsembleWape, sf.HistoryDays));
                confSum += (1 - Math.Min(1, sf.EnsembleWape)) * 100 * (sf.ColdStart ? 0.5 : 1); confN++;
            }
            if (denoms.Count == 0) continue;
            var data = workbook.GetValueOrDefault(a.AtmId)?.ForUsage(s.Workbook.Usage);
            var (confirmed, unconfirmed) = LoadingRules.Baseline(baselines.GetValueOrDefault(a.AtmId), a.LastReplenishmentUtc);
            var loadedAt = a.LastReplenishmentUtc;
            if (confirmed != null)
            {
                states = states.Select(x => x with { Loaded = LoadingRules.NotesOf(confirmed, x.Denomination) }).ToList();
                loadedAt = confirmed.LoadedUtc;
            }
            var rule = AtmRules.For(s, data, states, loadedAt, a.GeneratedUtc, nowUtc);
            if (unconfirmed) rule.Check.Add("KTC shows a later replenishment than the last confirmed loading");
            if (a.StaleReading != null) rule.Check.Add("the cash reading is stale");
            if (rule.Check.Count > 0) toCheck.Add($"{a.AtmName} ({string.Join("; ", rule.Check)})");
            if (data?.NeverOrder == true) never.Add(a.AtmName);
            inputs.Add(new PlanInput
            {
                Rule = rule.Apply, FillBaseValue = rule.FillBaseValue, ForceTrigger = rule.Forced, NoSameSiteAddOn = rule.NoSameSite, NeverOrder = data?.NeverOrder == true,
                AtmId = a.AtmId, AtmName = a.AtmName, Region = region, SiteId = string.IsNullOrWhiteSpace(m?.Branch) ? "" : region + "|" + m!.Branch,
                Denominations = denoms, Settings = s, WeekdayShape = CashPlanSettingsStore.ShapeFor(hourly.GetValueOrDefault(a.AtmId), false, cal.IsWeekend), WeekendShape = CashPlanSettingsStore.ShapeFor(hourly.GetValueOrDefault(a.AtmId), true, cal.IsWeekend), AsOfUtc = nowUtc, Confidence = confN == 0 ? 0 : Math.Round(confSum / confN, 1), IsWeekend = d => cal.IsWeekend(d)
            });
        }
        if (inputs.Count > 0 && noHistory > 0) warnings.Add($"{noHistory} denomination series have less than {_s.Models.MinHistoryDays} usable days of snapshots: they use a plain average and low confidence. Accuracy improves as daily snapshots accumulate.");
        if (fromWorkbook > 0) warnings.Add($"{fromWorkbook} of those series use the usage rates imported from the cash workbook.");
        if (never.Count > 0) warnings.Add($"{never.Count} ATM(s) are marked 'never order' in the workbook: {Names(never)}.");
        if (toCheck.Count > 0) warnings.Add($"Check {toCheck.Count} ATM(s) by hand: {Names(toCheck)}.");
        warnings.Add("ATM coordinates are not available from KTC in the portal, so trip distance and cost are not estimated; trips only group ATMs by region, site and stop limit.");
        var withHourly = inputs.Count(i => hourly.ContainsKey(i.AtmId));
        warnings.Add(withHourly == 0 ? "Hourly withdrawals are not stored yet, so cash-out times use the default daily profile (they are stored from the next recalculation)." : $"Cash-out times use each ATM's own hourly withdrawal pattern ({withHourly} of {inputs.Count} ATMs have hourly history; the others blend towards the default profile).");

        var fleet = ReplenishmentPlanner.PlanFleet(inputs, overrides);
        var names = estate.Atms.ToDictionary(x => x.AtmId, x => x.AtmName);
        var visits = fleet.Visits.Select(p => new CashPlanVisit(p.AtmId, names.GetValueOrDefault(p.AtmId, p.AtmId), p.Region, p.CurrentPct, p.ForecastPct, (p.Priority ?? Priority.P4).ToString(), p.Risk.ToString(),
            p.ExpectedCashoutUtc, p.VisitStartUtc ?? nowUtc, p.VisitEndUtc ?? nowUtc.AddHours(2), p.Denoms.Select(d => new CashPlanLoad(d.Denomination, d.CurrentNotes, d.LoadNotes)).ToList(),
            p.LoadNotesTotal, p.LoadAmount, p.Confidence, p.IsSameSiteAddOn, p.Comments, p.IsManualOverride, 0,
            meta.TryGetValue(p.AtmId, out var am) ? am.Location : "", meta.TryGetValue(p.AtmId, out var am2) ? am2.City : "", meta.TryGetValue(p.AtmId, out var am3) ? am3.Branch : "")).ToList();
        var trips = fleet.Trips.Select(t => new CashPlanTrip(t.Region, t.Date, t.DistinctSites, t.TotalCash, t.Km, t.Cost, t.Stops.Select(s => s.AtmId).ToList())).ToList();
        visits = visits.Select(v => v with { TripNo = trips.FindIndex(t => t.AtmIds.Contains(v.AtmId)) + 1 }).ToList();
        return new CashPlanResult(nowUtc, inputs.Count, noHistory, visits, trips, warnings);
    }

    private static string Names(List<string> n) => string.Join(", ", n.Take(10)) + (n.Count > 10 ? $" and {n.Count - 10} more" : "");

    private static DemandSeries BuildSeries(List<CashSnapshot>? rows, int denom, DateOnly today, string region, CalendarModel cal)
    {
        var perDay = (rows ?? new()).Where(r => (int)r.Denomination! == denom).GroupBy(r => DateOnly.FromDateTime(r.Day)).ToDictionary(g => g.Key, g => g.GroupBy(r => r.Unit).ToDictionary(u => u.Key, u => u.Sum(r => r.Notes)));
        if (perDay.Count == 0) return new DemandSeries { Start = today.AddDays(-1), Values = new double[1], Valid = new bool[1], Flags = new[] { cal.Flags(today.AddDays(-1), region) } };
        var start = perDay.Keys.Min(); int n = today.DayNumber - start.DayNumber;
        var y = new double[n]; var valid = new bool[n]; var flags = new DayFlags[n];
        for (int i = 0; i < n; i++)
        {
            var d = start.AddDays(i); flags[i] = cal.Flags(d, region);
            // demand of day d = notes at the start of d minus notes at the start of d+1 (snapshots are taken late in the day, so the day-d snapshot is its end)
            // only units stored on both days are compared, so a unit that appears or disappears is not read as cash taken out
            if (!perDay.TryGetValue(d.AddDays(-1), out var b) || !perDay.TryGetValue(d, out var a)) continue;
            var both = b.Keys.Where(a.ContainsKey).ToList();
            long before = both.Sum(k => b[k]), after = both.Sum(k => a[k]);
            if (both.Count > 0 && after <= before) { y[i] = before - after; valid[i] = true; }
        }
        return new DemandSeries { Start = start, Values = y, Valid = valid, Flags = flags };
    }
}

/// <summary>Admin settings stored in the database: a partial JSON merged over the CashPlan section of appsettings.</summary>
public static class CashPlanSettingsStore
{
    public const string Key = "cashplan";
    public static async Task<ForecastingSettings> ResolveAsync(IUnitOfWork uow, ForecastingSettings baseSettings, CancellationToken ct)
    {
        var row = await uow.Repo<CashPlanSetting>().Query().AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row == null || string.IsNullOrWhiteSpace(row.Json) || row.Json == "{}") return baseSettings;
        return SettingsMerge.Resolve(SettingsMerge.ToJson(baseSettings), row.Json);
    }

    public static ReplenishmentPlanner.OverrideInfo ToInfo(CashPlanOverride o)
    {
        Dictionary<int, int>? loads = null; DateTime? visit = null; Priority? prio = null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(o.PayloadJson);
            if (o.Type == nameof(OverrideType.SetLoad)) loads = doc.RootElement.EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => p.Value.GetInt32());
            if (o.Type == nameof(OverrideType.SetVisitTime)) visit = doc.RootElement.GetProperty("visitUtc").GetDateTime().ToUniversalTime();
            if (o.Type == nameof(OverrideType.SetPriority)) prio = Enum.Parse<Priority>(doc.RootElement.GetProperty("priority").GetString()!);
        }
        catch { /* validated when saved */ }
        return new(Enum.Parse<OverrideType>(o.Type), loads, visit, prio, o.Reason);
    }

    internal static double[] ShapeFor(List<CashHourlyUsage>? rows, bool weekend, Func<DateOnly, bool> isWeekend)
    {
        if (rows == null) return PlanInput.DefaultShape;
        var obs = new double[24];
        foreach (var r in rows) if (isWeekend(DateOnly.FromDateTime(r.Day)) == weekend) obs[r.Hour] += r.Withdrawals;
        return Ktc.Application.Logic.CashForecastRules.HourShape(obs, PlanInput.DefaultShape);
    }
}
