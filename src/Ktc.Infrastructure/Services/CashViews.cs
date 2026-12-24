using Ktc.Application.CashPlan;
using Ktc.Application.Logic;
using Ktc.Application.Models;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Ktc.Infrastructure.Services;

/// <summary>Read-only views on the same forecasts the plan uses. Nothing here writes.</summary>
public partial class CashPlanService
{
    private const int ViewDays = 60, AccuracyWindow = 28;

    private record ForecastDetail(string AtmId, int Denomination, double[]? DailyNotes, string Source, double? Wape, int HistoryDays);

    public async Task<ForecastView> GetForecastAsync(CancellationToken ct = default)
    {
        var details = new List<ForecastDetail>();
        await BuildAsync(ViewDays, details, ct);
        // cash-out time and priority of every ATM, not only the ones the plan visits
        var cashout = await CashoutsAsync(details, ct);
        var estate = await _cash.GetEstateAsync(null, ct);
        var meta = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).ToDictionary(a => a.Id);
        var profiles = await CashWorkbookStore.LoadAsync(_uow, ct);
        var byAtm = details.ToLookup(d => d.AtmId);
        var atms = estate.Atms.Where(a => byAtm.Contains(a.AtmId)).Select(a =>
        {
            meta.TryGetValue(a.AtmId, out var m); var p = profiles.GetValueOrDefault(a.AtmId);
            var co = cashout.GetValueOrDefault(a.AtmId);
            return new ForecastAtm(a.AtmId, a.AtmName, a.Client, p?.Emirate ?? m?.City ?? "", p?.Location ?? m?.Location ?? "", a.Status,
                co?.Priority?.ToString(), co?.ExpectedCashoutUtc, co?.HoursToCashout, a.Units.Sum(u => u.Amount ?? 0),
                byAtm[a.AtmId].OrderBy(d => d.Denomination).Select(d => new ForecastNotes(d.Denomination, d.Source, d.DailyNotes?.Select(x => Math.Round(x, 1)).ToArray())).ToList());
        }).ToList();
        var nowUtc = DateTime.UtcNow;
        return new ForecastView(nowUtc, _clock.ToLocal(nowUtc).Date, ViewDays, atms);
    }

    /// <summary>When each ATM's first cassette empties at the forecast rate (7 day look-ahead), with the planner's own calculation.</summary>
    private async Task<Dictionary<string, AtmPlan>> CashoutsAsync(List<ForecastDetail> details, CancellationToken ct)
    {
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var estate = await _cash.GetEstateAsync(null, ct);
        var nowUtc = DateTime.UtcNow;
        var byAtm = details.ToLookup(d => d.AtmId);
        return estate.Atms.Where(a => byAtm[a.AtmId].Any(d => d.DailyNotes != null)).ToDictionary(a => a.AtmId, a => ReplenishmentPlanner.PlanAtm(new PlanInput
        {
            AtmId = a.AtmId, Settings = SettingsMerge.ForAtm(s, a.Client, a.AtmId), AsOfUtc = nowUtc,
            Denominations = byAtm[a.AtmId].Where(d => d.DailyNotes != null).Select(d => new DenomInput
            {
                Denomination = d.Denomination, DailyMean = d.DailyNotes!,
                CurrentNotes = (int)a.Units.Where(u => u.Denomination == d.Denomination).Sum(u => u.Notes),
                CapacityNotes = (int)(_cf.CassetteCapacity * a.Units.Count(u => u.Denomination == d.Denomination)),
            }).ToList(),
        }));
    }

    public async Task<AccuracyView> GetAccuracyAsync(CancellationToken ct = default)
    {
        var details = new List<ForecastDetail>();
        await BuildAsync(14, details, ct);
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var nowUtc = DateTime.UtcNow; var today = _clock.ToLocal(nowUtc).Date; var from = today.AddDays(-AccuracyWindow);
        var usage = (await _uow.Repo<CashDailyUsage>().Query().AsNoTracking().Where(u => u.Day >= from && u.Day < today && !u.Partial).ToListAsync(ct)).ToLookup(u => u.AtmId);
        var profiles = await CashWorkbookStore.LoadAsync(_uow, ct);
        var estate = await _cash.GetEstateAsync(null, ct);
        var byAtm = details.ToLookup(d => d.AtmId);
        var rows = estate.Atms.Select(a =>
        {
            ErrorScore? workbook = null;
            if (profiles.GetValueOrDefault(a.AtmId) is { NormalDailyAed: > 0 } p && usage[a.AtmId].Any())
                workbook = ViewRules.Score(usage[a.AtmId].Select(u => (
                    s.Peak.InSalaryWindow(DateOnly.FromDateTime(u.Day)) ? p.PeakDailyAed ?? p.NormalDailyAed!.Value : p.NormalDailyAed!.Value, u.AmountWithdrawn)).ToList());
            var model = byAtm[a.AtmId].Where(d => d.Wape != null).ToList();
            return new AccuracyRow(a.AtmId, a.AtmName, a.Client, workbook,
                model.Count == 0 ? null : model.Sum(d => d.Wape!.Value * d.Denomination) / model.Sum(d => d.Denomination),
                byAtm[a.AtmId].Select(d => d.HistoryDays).DefaultIfEmpty().Max());
        }).ToList();
        return new AccuracyView(nowUtc, AccuracyWindow, rows);
    }

    public async Task<ExceptionView> GetExceptionsAsync(CancellationToken ct = default)
    {
        var nowUtc = DateTime.UtcNow;
        var estate = await _cash.GetEstateAsync(null, ct);
        var profiles = await CashWorkbookStore.LoadAsync(_uow, ct);
        var baselines = await CashLoadingStore.BaselinesAsync(_uow, ct);
        var items = new List<CashException>();
        foreach (var a in estate.Atms)
        {
            void Add(string severity, string type, string detail) => items.Add(new(severity, type, a.AtmId, a.AtmName, detail));
            if (a.Status == CashForecastRules.StatusOut) Add("Critical", "Out of cash", a.StatusReason ?? "A cassette is at or below its low level.");
            else if (a.Status == CashForecastRules.StatusCritical) Add("Critical", "Running out", a.StatusReason ?? "Estimated to run out within a day.");
            if (a.Units.Count == 0) Add("Warning", "No cash reading", "KTC returned no cash units, so there is no forecast.");
            else if (a.Status == CashForecastRules.StatusUnknown) Add("Warning", "No usage data", "No run-out date can be estimated.");
            if (a.CountersNote != null) Add("Warning", "Counters unreliable", a.CountersNote);
            if (a.StaleReading != null) Add("Warning", "Stale cash reading", a.StaleReading);
            if (a.ForeignCash != null) Add("Info", "Other currency", a.ForeignCash);
            if (profiles.Count > 0 && !profiles.ContainsKey(a.AtmId)) Add("Info", "Not in the workbook", "No workbook row is matched to this ATM, so it has no imported limits or rates.");
            if (LoadingRules.Baseline(baselines.GetValueOrDefault(a.AtmId), a.LastReplenishmentUtc).Unconfirmed)
                Add("Warning", "Unconfirmed replenishment", "KTC shows a later replenishment than the last confirmed loading.");
        }
        var recent = await _uow.Repo<CashLoading>().Query().AsNoTracking().Where(l => l.LoadedUtc > nowUtc.AddDays(-30) || l.Status == LoadingStatus.Pending).ToListAsync(ct);
        var orders = await _uow.Repo<CashPlanOrder>().Query().AsNoTracking().Include(o => o.Lines).Where(o => o.CreatedUtc > nowUtc.AddDays(-30)).ToListAsync(ct);
        items.AddRange(ViewRules.Loadings(recent, nowUtc));
        items.AddRange(ViewRules.Overdue(orders, recent, nowUtc));
        static int Rank(string s) => s == "Critical" ? 0 : s == "Warning" ? 1 : 2;
        return new ExceptionView(nowUtc, items.OrderBy(i => Rank(i.Severity)).ThenBy(i => i.Type).ThenBy(i => i.AtmName).ToList());
    }
}
