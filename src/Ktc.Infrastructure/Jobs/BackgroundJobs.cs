using Ktc.Application.Abstractions;
using Ktc.Application.Options;
using Ktc.Infrastructure.KtcApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.Jobs;

/// <summary>Refreshes the shared dashboard snapshot, evaluates alerts, broadcasts over SignalR. Runs only when a service account (or mock mode) provides credentials.</summary>
public class DashboardRefreshJob : BackgroundService
{
    private readonly IServiceScopeFactory _sf; private readonly PortalOptions _portal; private readonly KtcOptions _ktc; private readonly ILogger<DashboardRefreshJob> _log;
    public DashboardRefreshJob(IServiceScopeFactory sf, IOptions<PortalOptions> p, IOptions<KtcOptions> k, ILogger<DashboardRefreshJob> log) { _sf = sf; _portal = p.Value; _ktc = k.Value; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_portal.EnableBackgroundJobs) return;
        if (!_ktc.UseMock && !_ktc.ServiceAccount.Configured) { _log.LogWarning("Ktc:ServiceAccount not configured - background dashboard refresh and alerting are disabled (dashboards refresh per user)."); return; }
        await Task.Delay(TimeSpan.FromSeconds(3), stop);
        var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(15, _portal.DashboardRefreshSeconds)));
        do
        {
            try
            {
                using var scope = _sf.CreateScope();
                var dash = scope.ServiceProvider.GetRequiredService<IDashboardService>();
                var snap = await dash.GetSnapshotAsync(true, stop);
                var rt = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();
                await rt.DashboardUpdatedAsync(snap with { Atms = new(), Incidents = new(), Tickets = new() });
                await scope.ServiceProvider.GetRequiredService<IAlertEngine>().EvaluateAsync(snap, stop);
                await rt.ApiHealthChangedAsync(scope.ServiceProvider.GetRequiredService<IApiHealthTracker>().Snapshot());
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "Dashboard refresh cycle failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

public class ReportSchedulerJob : BackgroundService
{
    private readonly IServiceScopeFactory _sf; private readonly PortalOptions _portal; private readonly ILogger<ReportSchedulerJob> _log;
    public ReportSchedulerJob(IServiceScopeFactory sf, IOptions<PortalOptions> p, ILogger<ReportSchedulerJob> log) { _sf = sf; _portal = p.Value; _log = log; }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_portal.EnableBackgroundJobs) return;
        await Task.Delay(TimeSpan.FromSeconds(20), stop);
        var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { using var scope = _sf.CreateScope(); var n = await scope.ServiceProvider.GetRequiredService<IReportService>().RunDueSchedulesAsync(stop); if (n > 0) _log.LogInformation("Ran {Count} scheduled report(s)", n); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "Report scheduler cycle failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

public class ApiMappingSchedulerJob : BackgroundService
{
    private readonly IServiceScopeFactory _sf; private readonly PortalOptions _portal; private readonly KtcOptions _ktc; private readonly ILogger<ApiMappingSchedulerJob> _log;
    public ApiMappingSchedulerJob(IServiceScopeFactory sf, IOptions<PortalOptions> p, IOptions<KtcOptions> k, ILogger<ApiMappingSchedulerJob> log) { _sf = sf; _portal = p.Value; _ktc = k.Value; _log = log; }
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_portal.EnableBackgroundJobs || (!_ktc.UseMock && !_ktc.ServiceAccount.Configured)) return;
        await Task.Delay(TimeSpan.FromSeconds(30), stop);
        var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            try { using var scope = _sf.CreateScope(); await scope.ServiceProvider.GetRequiredService<IApiExecutionService>().RunScheduledMappingsAsync(stop); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "API mapping scheduler cycle failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

/// <summary>
/// Daily cash snapshot for the Cash Forecasting menu: once a day after CashForecast:SnapshotHour (portal time), and at start-up when
/// today has no run yet, stores notes per cash unit and actual cash per day, and recalculates the estate forecast.
/// </summary>
public class CashSnapshotJob : BackgroundService
{
    private readonly IServiceScopeFactory _sf; private readonly PortalOptions _portal; private readonly KtcOptions _ktc; private readonly CashForecastOptions _o;
    private readonly Services.PortalClock _clock; private readonly ILogger<CashSnapshotJob> _log;
    public CashSnapshotJob(IServiceScopeFactory sf, IOptions<PortalOptions> p, IOptions<KtcOptions> k, IOptions<CashForecastOptions> o, Services.PortalClock clock, ILogger<CashSnapshotJob> log)
    { _sf = sf; _portal = p.Value; _ktc = k.Value; _o = o.Value; _clock = clock; _log = log; }

    /// <summary>
    /// True when a run is due: at start-up when today has no run yet; otherwise once the snapshot hour has passed and the last run was before it,
    /// so the end-of-day counts are the ones kept.
    /// </summary>
    public static bool Due(DateTime? lastRunLocal, DateTime nowLocal, int snapshotHour, bool startup)
    {
        if (startup && lastRunLocal?.Date != nowLocal.Date) return true;
        var mark = nowLocal.Date.AddHours(Math.Clamp(snapshotHour, 0, 23));
        return nowLocal >= mark && (lastRunLocal == null || lastRunLocal < mark);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_portal.EnableBackgroundJobs || !_o.EnableSnapshotJob) return;
        if (!_ktc.UseMock && !_ktc.ServiceAccount.Configured) { _log.LogWarning("Ktc:ServiceAccount not configured - the daily cash snapshot is disabled (Cash Forecasting can still be recalculated by hand)."); return; }
        await Task.Delay(TimeSpan.FromSeconds(40), stop);
        var startup = true;
        var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        do
        {
            try
            {
                using var scope = _sf.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var last = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
                    uow.Repo<Ktc.Domain.Entities.DashboardCache>().Query(), x => x.Key == "cash:forecast", stop);
                var nowLocal = _clock.ToLocal(DateTime.UtcNow);
                var stale = _o.RefreshMinutes > 0 && (last == null || DateTime.UtcNow - last.UpdatedUtc >= TimeSpan.FromMinutes(_o.RefreshMinutes));
                var daily = Due(last == null ? null : _clock.ToLocal(last.UpdatedUtc), nowLocal, _o.SnapshotHour, startup);
                if (daily || stale)
                {
                    await scope.ServiceProvider.GetRequiredService<ICashForecastService>().RunAsync(startup ? "start-up" : daily ? "daily snapshot" : "hourly refresh", stop);
                    await scope.ServiceProvider.GetRequiredService<Ktc.Application.CashPlan.ICashViewsService>().RecordForecastAsync(stop);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "Cash snapshot cycle failed"); }
            startup = false;
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

/// <summary>
/// Planning slots (default 08:00, 12:00, 16:00, 20:00 portal time): creates a Draft replenishment order at each slot, once per slot and day,
/// only within CashPlan:Orders:JobWindowMinutes after the slot. Orders still need approval; nothing is dispatched.
/// </summary>
public class CashPlanJob : BackgroundService
{
    private readonly IServiceScopeFactory _sf; private readonly PortalOptions _portal; private readonly KtcOptions _ktc; private readonly Services.PortalClock _clock; private readonly ILogger<CashPlanJob> _log;
    public CashPlanJob(IServiceScopeFactory sf, IOptions<PortalOptions> p, IOptions<KtcOptions> k, Services.PortalClock clock, ILogger<CashPlanJob> log) { _sf = sf; _portal = p.Value; _ktc = k.Value; _clock = clock; _log = log; }

    /// <summary>The slot that is due now: the latest slot time that has passed within the window and has no order yet today.</summary>
    public static string? DueSlot(IEnumerable<string> slots, DateTime nowLocal, int windowMinutes, ISet<string> doneToday)
    {
        foreach (var slot in slots.Where(x => TimeOnly.TryParse(x, out _)).OrderByDescending(x => TimeOnly.Parse(x)))
        {
            var at = nowLocal.Date + TimeOnly.Parse(slot).ToTimeSpan();
            if (nowLocal >= at && nowLocal < at.AddMinutes(Math.Max(1, windowMinutes)) && !doneToday.Contains(slot)) return slot;
        }
        return null;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!_portal.EnableBackgroundJobs) return;
        if (!_ktc.UseMock && !_ktc.ServiceAccount.Configured) { _log.LogWarning("Ktc:ServiceAccount not configured - scheduled replenishment orders are disabled."); return; }
        await Task.Delay(TimeSpan.FromSeconds(90), stop);
        var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                using var scope = _sf.CreateScope(); var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var s = await Services.CashPlanSettingsStore.ResolveAsync(uow, scope.ServiceProvider.GetRequiredService<IOptions<Ktc.Application.CashPlan.ForecastingSettings>>().Value, stop);
                if (!s.Orders.EnableJob) continue;
                var nowLocal = _clock.ToLocal(DateTime.UtcNow);
                var done = (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    uow.Repo<Ktc.Domain.Entities.CashPlanOrder>().Query().Where(o => o.OrderDay == nowLocal.Date).Select(o => o.Slot), stop)).ToHashSet();
                var due = DueSlot(s.PlanningSlotsLocal, nowLocal, s.Orders.JobWindowMinutes, done);
                if (due == null) continue;
                var res = await scope.ServiceProvider.GetRequiredService<Ktc.Application.CashPlan.ICashPlanOrderService>().GenerateAsync(due, "system", stop);
                if (res.Order == null)   // nothing to order: record the slot as done so it is not retried every minute
                {
                    await uow.Repo<Ktc.Domain.Entities.CashPlanOrder>().AddAsync(new Ktc.Domain.Entities.CashPlanOrder { OrderDay = nowLocal.Date, Slot = due, Status = "Cancelled", Notes = res.Message }, stop);
                    await uow.SaveChangesAsync(stop);
                }
                _log.LogInformation("Cash plan slot {Slot}: {Message}", due, res.Message);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "Cash plan slot failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}

/// <summary>
/// Keeps the shared (service-account) KTC copies fresh: each cycle it repeats a few calls whose copy is past its freshness and was opened in the
/// last day, one after the other, so pages find a fresh copy and the load on KTC stays steady. Also deletes copies nobody opened for RetentionDays.
/// Only runs with KtcStore:ShareAcrossUsers and a service account.
/// </summary>
public class KtcStoreJob : BackgroundService
{
    private readonly Ktc.Infrastructure.KtcApi.KtcStore _store; private readonly IOptions<Ktc.Application.Options.KtcStoreOptions> _o; private readonly PortalOptions _portal; private readonly KtcOptions _ktc; private readonly ILogger<KtcStoreJob> _log;
    public KtcStoreJob(Ktc.Infrastructure.KtcApi.KtcStore store, IOptions<Ktc.Application.Options.KtcStoreOptions> o, IOptions<PortalOptions> p, IOptions<KtcOptions> k, ILogger<KtcStoreJob> log) { _store = store; _o = o; _portal = p.Value; _ktc = k.Value; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var o = _o.Value;
        if (!o.Enabled || !_portal.EnableBackgroundJobs) return;
        var refresh = o.EnableRefreshJob && o.ShareAcrossUsers && (_ktc.UseMock || _ktc.ServiceAccount.Configured);
        await Task.Delay(TimeSpan.FromSeconds(60), stop);
        var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, o.RefreshEverySeconds))); var lastCleanup = DateTime.MinValue;
        do
        {
            try
            {
                if (refresh) foreach (var key in await _store.DueKeysAsync(Math.Max(1, o.MaxRefreshPerCycle), stop)) await _store.RefreshAsync(key, stop);
                if (DateTime.UtcNow - lastCleanup > TimeSpan.FromHours(1)) { lastCleanup = DateTime.UtcNow; var n = await _store.CleanupAsync(stop); if (n > 0) _log.LogInformation("Deleted {Count} unused stored KTC copies", n); }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _log.LogError(ex, "Stored KTC refresh cycle failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }
}
