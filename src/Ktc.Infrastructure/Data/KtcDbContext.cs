using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Ktc.Infrastructure.Data;

public class KtcDbContext : DbContext
{
    public KtcDbContext(DbContextOptions<KtcDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DashboardCache> DashboardCaches => Set<DashboardCache>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<FavoriteAtm> FavoriteAtms => Set<FavoriteAtm>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertHistory> AlertHistories => Set<AlertHistory>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<ApiModule> ApiModules => Set<ApiModule>();
    public DbSet<ApiEndpoint> ApiEndpoints => Set<ApiEndpoint>();
    public DbSet<ApiMapping> ApiMappings => Set<ApiMapping>();
    public DbSet<ApiFieldMapping> ApiFieldMappings => Set<ApiFieldMapping>();
    public DbSet<IncidentAction> IncidentActions => Set<IncidentAction>();
    public DbSet<CashSnapshot> CashSnapshots => Set<CashSnapshot>();
    public DbSet<CashDailyUsage> CashDailyUsages => Set<CashDailyUsage>();
    public DbSet<KtcStoredResponse> KtcStoredResponses => Set<KtcStoredResponse>();
    public DbSet<CashHourlyUsage> CashHourlyUsages => Set<CashHourlyUsage>();
    public DbSet<CashPlanOrder> CashPlanOrders => Set<CashPlanOrder>();
    public DbSet<CashPlanOrderLine> CashPlanOrderLines => Set<CashPlanOrderLine>();
    public DbSet<CashPlanOverride> CashPlanOverrides => Set<CashPlanOverride>();
    public DbSet<CashPlanSetting> CashPlanSettings => Set<CashPlanSetting>();
    public DbSet<CashAtmProfile> CashAtmProfiles => Set<CashAtmProfile>();
    public DbSet<CashLoading> CashLoadings => Set<CashLoading>();
    public DbSet<CashForecastHistory> CashForecastHistories => Set<CashForecastHistory>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Role>(e => { e.HasIndex(x => x.Name).IsUnique(); e.Property(x => x.Name).HasMaxLength(50); });
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(200);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Theme).HasMaxLength(20);
            e.HasOne(x => x.Role).WithMany(r => r.Users).HasForeignKey(x => x.RoleId);
        });
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.TimestampUtc); e.HasIndex(x => new { x.Category, x.TimestampUtc }); e.HasIndex(x => x.UserName);
            e.Property(x => x.UserName).HasMaxLength(200); e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.Action).HasMaxLength(200); e.Property(x => x.Target).HasMaxLength(400); e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.Details).HasMaxLength(4000);
        });
        b.Entity<DashboardCache>(e => { e.HasIndex(x => x.Key).IsUnique(); e.Property(x => x.Key).HasMaxLength(200); });
        b.Entity<SavedSearch>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.SearchType).HasMaxLength(50);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<FavoriteAtm>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.AtmId }).IsUnique(); e.Property(x => x.AtmId).HasMaxLength(100);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AlertRule>(e => { e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Recipients).HasMaxLength(1000); });
        b.Entity<AlertHistory>(e =>
        {
            e.HasIndex(x => x.RaisedUtc); e.HasIndex(x => new { x.RuleType, x.SourceKey, x.RaisedUtc });
            e.Property(x => x.Title).HasMaxLength(300); e.Property(x => x.SourceKey).HasMaxLength(200);
            e.HasOne(x => x.Rule).WithMany().HasForeignKey(x => x.RuleId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<ReportSchedule>(e => { e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Recipients).HasMaxLength(1000); });
        b.Entity<ApiModule>(e => { e.HasIndex(x => x.ModuleName).IsUnique(); e.Property(x => x.ModuleName).HasMaxLength(100); e.Property(x => x.DisplayName).HasMaxLength(200); e.Property(x => x.Icon).HasMaxLength(60); e.Property(x => x.ScreenName).HasMaxLength(200); });
        b.Entity<ApiEndpoint>(e =>
        {
            e.HasIndex(x => new { x.HttpMethod, x.RelativeUrl }).IsUnique();
            e.Property(x => x.HttpMethod).HasMaxLength(10); e.Property(x => x.RelativeUrl).HasMaxLength(450); e.Property(x => x.EndpointName).HasMaxLength(500);
            e.HasOne(x => x.Module).WithMany(m => m.Endpoints).HasForeignKey(x => x.ModuleId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ApiMapping>(e =>
        {
            e.Property(x => x.ScreenName).HasMaxLength(200);
            e.HasOne(x => x.ApiEndpoint).WithMany(x => x.Mappings).HasForeignKey(x => x.ApiEndpointId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ApiFieldMapping>(e =>
        {
            e.Property(x => x.FieldPath).HasMaxLength(300); e.Property(x => x.Label).HasMaxLength(200); e.Property(x => x.Aggregation).HasMaxLength(20);
            e.HasOne(x => x.ApiMapping).WithMany(x => x.Fields).HasForeignKey(x => x.ApiMappingId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<IncidentAction>(e => { e.HasIndex(x => x.IncidentKey); e.Property(x => x.IncidentKey).HasMaxLength(100); e.Property(x => x.UserName).HasMaxLength(200); e.Property(x => x.Value).HasMaxLength(2000); });
        b.Entity<CashSnapshot>(e =>
        {
            e.HasIndex(x => new { x.AtmId, x.Day, x.Unit }).IsUnique(); e.HasIndex(x => x.Day);
            e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AtmName).HasMaxLength(200); e.Property(x => x.Unit).HasMaxLength(50);
            e.Property(x => x.UnitType).HasMaxLength(100); e.Property(x => x.Denomination).HasPrecision(18, 2);
        });
        b.Entity<CashDailyUsage>(e =>
        {
            e.HasIndex(x => new { x.AtmId, x.Day }).IsUnique(); e.HasIndex(x => x.Day);
            e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AtmName).HasMaxLength(200); e.Property(x => x.Client).HasMaxLength(200);
            e.Property(x => x.AmountWithdrawn).HasPrecision(18, 2); e.Property(x => x.AmountDeposited).HasPrecision(18, 2); e.Property(x => x.AmountChequeDeposited).HasPrecision(18, 2);
        });
        b.Entity<KtcStoredResponse>(e =>
        {
            e.HasIndex(x => x.Key).IsUnique(); e.HasIndex(x => new { x.Partition, x.LastAccessUtc });
            e.Property(x => x.Key).HasMaxLength(200); e.Property(x => x.Partition).HasMaxLength(200); e.Property(x => x.Op).HasMaxLength(60); e.Property(x => x.LastError).HasMaxLength(500);
        });
        b.Entity<CashHourlyUsage>(e =>
        {
            e.HasIndex(x => new { x.AtmId, x.Day, x.Hour }).IsUnique(); e.HasIndex(x => x.Day);
            e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AmountWithdrawn).HasPrecision(18, 2);
        });
        b.Entity<CashPlanOrder>(e =>
        {
            e.HasIndex(x => new { x.OrderDay, x.Slot }); e.HasIndex(x => x.Status);
            e.Property(x => x.Slot).HasMaxLength(20); e.Property(x => x.Status).HasMaxLength(20); e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.ApprovedBy).HasMaxLength(200); e.Property(x => x.DispatchReference).HasMaxLength(100); e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<CashPlanOrderLine>(e =>
        {
            e.HasIndex(x => x.AtmId); e.HasIndex(x => x.OrderId);
            e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AtmName).HasMaxLength(200); e.Property(x => x.Region).HasMaxLength(200); e.Property(x => x.City).HasMaxLength(200); e.Property(x => x.Location).HasMaxLength(400); e.Property(x => x.Branch).HasMaxLength(200);
            e.Property(x => x.Priority).HasMaxLength(4); e.Property(x => x.Risk).HasMaxLength(20); e.Property(x => x.Comments).HasMaxLength(2000);
            e.Property(x => x.CurrentPct).HasPrecision(6, 2); e.Property(x => x.ForecastPct).HasPrecision(6, 2); e.Property(x => x.TotalAmount).HasPrecision(18, 2);
        });
        b.Entity<CashPlanOverride>(e =>
        {
            e.HasIndex(x => new { x.AtmId, x.Active });
            e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.Type).HasMaxLength(30); e.Property(x => x.Reason).HasMaxLength(1000); e.Property(x => x.CreatedBy).HasMaxLength(200);
        });
        b.Entity<CashAtmProfile>(e => { e.HasIndex(x => x.AtmId).IsUnique(); e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AtmName).HasMaxLength(200); e.Property(x => x.SourceFile).HasMaxLength(260); e.Property(x => x.DeliverySlot).HasMaxLength(100); e.Property(x => x.Location).HasMaxLength(200); e.Property(x => x.Emirate).HasMaxLength(100); e.Property(x => x.ImportedBy).HasMaxLength(200); e.Property(x => x.NormalDailyAed).HasPrecision(18, 2); e.Property(x => x.PeakDailyAed).HasPrecision(18, 2); });
        b.Entity<CashLoading>(e => { e.HasIndex(x => new { x.AtmId, x.Status, x.LoadedUtc }); e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.AtmName).HasMaxLength(200); e.Property(x => x.Outcome).HasMaxLength(20); e.Property(x => x.Status).HasMaxLength(20); e.Property(x => x.Source).HasMaxLength(20); e.Property(x => x.Remarks).HasMaxLength(500); e.Property(x => x.CreatedBy).HasMaxLength(200); e.Property(x => x.DecidedBy).HasMaxLength(200); });
        b.Entity<CashForecastHistory>(e => { e.HasIndex(x => new { x.ForecastDay, x.AtmId, x.Denomination, x.TargetDay }).IsUnique(); e.HasIndex(x => x.TargetDay); e.Property(x => x.AtmId).HasMaxLength(100); e.Property(x => x.Source).HasMaxLength(50); });
        b.Entity<CashPlanSetting>(e => { e.HasIndex(x => x.Key).IsUnique(); e.Property(x => x.Key).HasMaxLength(50); e.Property(x => x.UpdatedBy).HasMaxLength(200); });
    }
}
