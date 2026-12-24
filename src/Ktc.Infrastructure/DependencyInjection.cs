using Microsoft.Extensions.Options;
using Ktc.Application.Abstractions;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Ktc.Domain.Entities;
using Ktc.Infrastructure.Data;
using Ktc.Infrastructure.Jobs;
using Ktc.Infrastructure.KtcApi;
using Ktc.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ktc.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddKtcInfrastructure(this IServiceCollection s, IConfiguration cfg)
    {
        s.Configure<PortalOptions>(cfg.GetSection(PortalOptions.Section));
        s.Configure<EntraIdOptions>(cfg.GetSection(EntraIdOptions.Section));
        s.Configure<NotificationOptions>(cfg.GetSection(NotificationOptions.Section));
        s.Configure<CashForecastOptions>(cfg.GetSection(CashForecastOptions.Section));
        s.Configure<KtcActionsOptions>(cfg.GetSection(KtcActionsOptions.Section));
        s.Configure<TicketWriteOptions>(cfg.GetSection(TicketWriteOptions.Section));
        s.Configure<DisputeOptions>(cfg.GetSection(DisputeOptions.Section));
        s.Configure<DisputeWriteOptions>(cfg.GetSection(DisputeWriteOptions.Section));
        // One KtcOptions instance for the whole app. The HTTP pipeline (mock or live handler) is built from it at startup, so the
        // token provider, dashboard and jobs must read the very same values: before, they could disagree (pipeline live while
        // IOptions said UseMock=true), and the background jobs then sent the literal "mock-token" to the real KTC server.
        var ktc = cfg.GetSection(KtcOptions.Section).Get<KtcOptions>() ?? new KtcOptions();
        ktc.QueryDateFormatter = d => Ktc.Infrastructure.KtcApi.KtcDateFormats.Format(d, Ktc.Infrastructure.KtcApi.KtcDateFormats.Current(ktc), ktc.QueryTimeZone);
        s.AddSingleton<IOptions<KtcOptions>>(Options.Create(ktc));

        var provider = cfg["Database:Provider"] ?? "SqlServer";
        s.AddDbContext<KtcDbContext>(o =>
        {
            if (provider.Equals("InMemory", StringComparison.OrdinalIgnoreCase)) o.UseInMemoryDatabase("ktc-portal-dev");
            else o.UseSqlServer(cfg.GetConnectionString("KtcPortal"), sql => sql.EnableRetryOnFailure(5));
        });
        s.AddScoped<IUnitOfWork, UnitOfWork>();
        s.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));

        s.AddHttpContextAccessor();
        s.AddMemoryCache();
        s.AddHttpClient("notify").ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(15));
        s.AddKtcHttp(ktc);

        s.AddSingleton<PortalClock>();
        s.AddSingleton<IExportService, ExportService>();
        s.Configure<KtcStoreOptions>(cfg.GetSection(KtcStoreOptions.Section));
        s.AddSingleton<Ktc.Infrastructure.KtcApi.KtcStore>();
        s.AddScoped<Ktc.Infrastructure.KtcApi.KtcDataService>();
        s.AddScoped<IKtcDataService, Ktc.Infrastructure.KtcApi.StoredKtcDataService>();
        s.AddHostedService<KtcStoreJob>();
        s.AddScoped<IKtcActionService, Ktc.Infrastructure.KtcApi.KtcActionService>();
        s.AddScoped<IRebootService, Ktc.Infrastructure.KtcApi.RebootService>();
        s.AddScoped<ITicketWriteService, Ktc.Infrastructure.KtcApi.TicketWriteService>();
        s.AddScoped<IKtcDisputeService, Ktc.Infrastructure.KtcApi.KtcDisputeService>();
        s.AddScoped<IDisputeWriteService, Ktc.Infrastructure.KtcApi.DisputeWriteService>();
        s.AddScoped<Ktc.Application.Logic.IRebootProbe, Ktc.Infrastructure.KtcApi.KtcRebootProbe>();
        s.AddScoped<IDashboardService, DashboardService>();
        s.AddScoped<ICashForecastService, CashForecastService>();
        s.AddScoped<ICashWorkbookImportService, CashWorkbookImportService>();
        s.AddScoped<Ktc.Application.Models.ICashAtmSettingsService, CashAtmSettingsService>();
        s.AddScoped<Ktc.Application.CashPlan.ICashLoadingService, CashLoadingService>();
        s.Configure<Ktc.Application.CashPlan.ForecastingSettings>(cfg.GetSection("CashPlan"));
        s.AddScoped<Ktc.Application.CashPlan.ICashPlanService, CashPlanService>();
        s.AddScoped<Ktc.Application.CashPlan.ICashViewsService, CashPlanService>();
        s.AddScoped<Ktc.Application.CashPlan.ICashPlanOrderService, CashPlanOrderService>();
        s.Configure<BrinksOptions>(cfg.GetSection(BrinksOptions.Section));
        var brinksMode = cfg.GetSection(BrinksOptions.Section)["Mode"] ?? "Off";
        if (brinksMode.Equals("Mock", StringComparison.OrdinalIgnoreCase)) s.AddSingleton<Ktc.Application.CashPlan.IDispatchGateway, MockDispatchGateway>();
        else if (brinksMode.Equals("Http", StringComparison.OrdinalIgnoreCase)) s.AddHttpClient<Ktc.Application.CashPlan.IDispatchGateway, BrinksHttpGateway>((sp, c) => c.BaseAddress = new Uri(cfg.GetSection(BrinksOptions.Section)["BaseUrl"]!));
        else s.AddSingleton<Ktc.Application.CashPlan.IDispatchGateway, OffDispatchGateway>();
        s.AddHostedService<CashPlanJob>();
        s.AddScoped<IAlertEngine, AlertEngine>();
        s.AddScoped<INotificationSender, NotificationSender>();
        s.AddScoped<IReportService, ReportService>();
        s.AddScoped<IAuditService, AuditService>();
        s.AddScoped<IUserService, UserService>();
        s.AddScoped<IApiRegistryService, ApiRegistryService>();
        s.AddScoped<IApiExecutionService, ApiExecutionService>();
        s.AddSingleton<IRealtimeNotifier, NullRealtimeNotifier>();       // Web layer replaces this with the SignalR implementation

        s.AddHostedService<DashboardRefreshJob>();
        s.AddHostedService<ReportSchedulerJob>();
        s.AddHostedService<ApiMappingSchedulerJob>();
        s.AddHostedService<CashSnapshotJob>();
        s.AddHostedService<Ktc.Infrastructure.KtcApi.RebootWorkflowJob>();
        return s;
    }
}

public class NullRealtimeNotifier : IRealtimeNotifier
{
    public Task DashboardUpdatedAsync(DashboardSnapshot snapshot) => Task.CompletedTask;
    public Task AlertRaisedAsync(AlertHistory alert) => Task.CompletedTask;
    public Task ApiHealthChangedAsync(IReadOnlyList<ApiHealthRow> rows) => Task.CompletedTask;
}
