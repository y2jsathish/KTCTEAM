using Ktc.Domain.Enums;

namespace Ktc.Domain.Entities;

public abstract class Entity { public int Id { get; set; } }

public class Role : Entity
{
    public string Name { get; set; } = "";          // Admin | Operator | Viewer
    public string? Description { get; set; }
    public ICollection<User> Users { get; set; } = new List<User>();
}

public class User : Entity
{
    public string Username { get; set; } = "";
    public string? DisplayName { get; set; }
    public string? Email { get; set; }
    public int RoleId { get; set; }
    public Role? Role { get; set; }
    public bool IsActive { get; set; } = true;
    public string Theme { get; set; } = "dark";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginUtc { get; set; }
}

public class AuditLog : Entity
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string UserName { get; set; } = "";
    public string Category { get; set; } = "";      // Login | Search | TicketView | IncidentView | Report | Admin ...
    public string Action { get; set; } = "";
    public string? Target { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public bool Success { get; set; } = true;
}

public class DashboardCache : Entity
{
    public string Key { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresUtc { get; set; }
}

public class SavedSearch : Entity
{
    public int UserId { get; set; }
    public User? User { get; set; }
    public string Name { get; set; } = "";
    public string SearchType { get; set; } = "";    // Atm | Ticket | Incident | Transaction | EJ
    public string QueryJson { get; set; } = "{}";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public class FavoriteAtm : Entity
{
    public int UserId { get; set; }
    public User? User { get; set; }
    public string AtmId { get; set; } = "";
    public string? AtmName { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public class AlertRule : Entity
{
    public string Name { get; set; } = "";
    public AlertRuleType RuleType { get; set; }
    public double Threshold { get; set; }           // meaning depends on rule type (count, %, minutes, seconds)
    public int WindowMinutes { get; set; } = 60;
    public Severity Severity { get; set; } = Severity.P2;
    public AlertChannels Channels { get; set; } = AlertChannels.Portal;
    public string? Recipients { get; set; }         // ; separated e-mails (overrides default)
    public int CooldownMinutes { get; set; } = 30;
    public bool Enabled { get; set; } = true;
}

public class AlertHistory : Entity
{
    public int? RuleId { get; set; }
    public AlertRule? Rule { get; set; }
    public AlertRuleType RuleType { get; set; }
    public Severity Severity { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    public string? SourceKey { get; set; }          // e.g. ATM id; used for de-duplication
    public DateTime RaisedUtc { get; set; } = DateTime.UtcNow;
    public string? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedUtc { get; set; }
    public string? NotificationStatus { get; set; }
}

public class ReportSchedule : Entity
{
    public string Name { get; set; } = "";
    public ReportType ReportType { get; set; }
    public ReportFrequency Frequency { get; set; }
    public ExportFormat Format { get; set; } = ExportFormat.Pdf;
    public string Recipients { get; set; } = "";
    public DateTime NextRunUtc { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public string? LastStatus { get; set; }
    public bool Enabled { get; set; } = true;
    public string? CreatedBy { get; set; }
}

// ---------------- API registry ----------------
public class ApiModule : Entity
{
    public string ModuleName { get; set; } = "";    // KTC controller name, e.g. "Ticket"
    public string DisplayName { get; set; } = "";
    public string? Icon { get; set; }
    public string? Description { get; set; }
    public string? ScreenName { get; set; }         // business screen the module feeds
    public bool ShowInNav { get; set; }
    public int SortOrder { get; set; }
    public ICollection<ApiEndpoint> Endpoints { get; set; } = new List<ApiEndpoint>();
}

public class ApiEndpoint : Entity
{
    public int ModuleId { get; set; }
    public ApiModule? Module { get; set; }
    public string EndpointName { get; set; } = "";
    public string HttpMethod { get; set; } = "GET";
    public string RelativeUrl { get; set; } = "";
    public string? Description { get; set; }
    public string? RequestSchema { get; set; }
    public string? ResponseSchema { get; set; }     // learned from first successful execution
    public EndpointKind Kind { get; set; }
    public bool Enabled { get; set; }
    public bool IsSensitive { get; set; }           // secrets/passwords/keys - never executable
    public ICollection<ApiMapping> Mappings { get; set; } = new List<ApiMapping>();
}

public class ApiMapping : Entity
{
    public int ApiEndpointId { get; set; }
    public ApiEndpoint? ApiEndpoint { get; set; }
    public string ScreenName { get; set; } = "";
    public WidgetType WidgetType { get; set; }
    public int RefreshInterval { get; set; } = 60;  // seconds
    public ExecutionMode ExecutionMode { get; set; } = ExecutionMode.Manual;
    public ICollection<ApiFieldMapping> Fields { get; set; } = new List<ApiFieldMapping>();
}

/// <summary>Admin-defined "API field -> UI widget" mapping (e.g. DeviceStatus -> Status Card).</summary>
public class ApiFieldMapping : Entity
{
    public int ApiMappingId { get; set; }
    public ApiMapping? ApiMapping { get; set; }
    public string FieldPath { get; set; } = "";     // JSON path, e.g. "Status" or "Items[].Count"
    public string Label { get; set; } = "";
    public WidgetType WidgetType { get; set; }
    public string? Aggregation { get; set; }        // count | sum | avg | last
}

public class IncidentAction : Entity
{
    public string IncidentKey { get; set; } = "";
    public IncidentActionType ActionType { get; set; }
    public string UserName { get; set; } = "";
    public string? Value { get; set; }              // assignee / comment text / escalation level
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Notes in one cash unit of one ATM at the daily cash snapshot (one row per ATM, unit and portal-local day; the latest run of the day wins).</summary>
public class CashSnapshot : Entity
{
    public DateTime Day { get; set; }                // portal-local date
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    public string AtmId { get; set; } = "";
    public string AtmName { get; set; } = "";
    public string Unit { get; set; } = "";
    public string? UnitType { get; set; }
    public decimal? Denomination { get; set; }
    public long Notes { get; set; }
}

/// <summary>Actual cash withdrawn / deposited at one ATM on one portal-local day (successful customer transactions), kept beyond KTC's lookback.</summary>
public class CashDailyUsage : Entity
{
    public DateTime Day { get; set; }                // portal-local date
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    public string AtmId { get; set; } = "";
    public string AtmName { get; set; } = "";
    public string Client { get; set; } = "";
    public int Withdrawals { get; set; }
    public decimal AmountWithdrawn { get; set; }
    public int Deposits { get; set; }
    public decimal AmountDeposited { get; set; }
    public int ChequeDeposits { get; set; }
    public decimal AmountChequeDeposited { get; set; }
    public bool Partial { get; set; }                // the day was not over when captured
}

/// <summary>Cash withdrawals per ATM, local day and local hour (actual). Feeds the hourly demand shape used for cash-out times and peak hours.</summary>
public class CashHourlyUsage : Entity
{
    public DateTime Day { get; set; }                // portal-local date
    public int Hour { get; set; }                    // portal-local hour 0-23
    public string AtmId { get; set; } = "";
    public int Withdrawals { get; set; }
    public decimal AmountWithdrawn { get; set; }
}

/// <summary>
/// A KTC answer kept in the database (compressed JSON) so pages read it from here instead of calling KTC every time.
/// Partition is "svc" (service-account data shared by all users) or "u:name" (that user's own data).
/// </summary>
public class KtcStoredResponse : Entity
{
    public string Key { get; set; } = "";            // partition|op|hash(args)
    public string Partition { get; set; } = "";
    public string Op { get; set; } = "";
    public string ArgsJson { get; set; } = "{}";     // lets the refresh job repeat the call
    public byte[] Payload { get; set; } = Array.Empty<byte>();   // gzip of the JSON answer
    public int Bytes { get; set; }
    public int FreshSeconds { get; set; }
    public DateTime FetchedUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastAttemptUtc { get; set; } = DateTime.UtcNow;
    public DateTime LastAccessUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastFullUtc { get; set; }      // last time the whole answer (not only the new part) was read from KTC
    public string? LastError { get; set; }
}

/// <summary>What was forecast for one ATM and note value, kept as made so it can be scored once the day has passed.</summary>
public class CashForecastHistory : Entity
{
    public DateTime ForecastDay { get; set; }        // portal-local day the forecast was made
    public DateTime TargetDay { get; set; }          // portal-local day it is for, always later
    public string AtmId { get; set; } = "";
    public int Denomination { get; set; }
    public double Notes { get; set; }                // notes expected to be taken that day
    public string Source { get; set; } = "";
    public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Per-ATM usage rates and note limits imported from the cash workbook (its Machines sheet). One row per KTC ATM.</summary>
public class CashAtmProfile : Entity
{
    public string AtmId { get; set; } = "";          // KTC ATM id, matched from the workbook's ATM name at import
    public string AtmName { get; set; } = "";
    public decimal? NormalDailyAed { get; set; }
    public decimal? PeakDailyAed { get; set; }
    public double? Mix100 { get; set; }              // share of the withdrawn amount per note value, 0 to 1
    public double? Mix500 { get; set; }
    public double? Mix1000 { get; set; }
    public int? Max100 { get; set; }                 // most notes of the value the ATM may hold; null = portal default
    public int? Max500 { get; set; }
    public int? Max1000 { get; set; }
    public bool NeverOrder { get; set; }
    public bool AlwaysAdd { get; set; }
    public bool IsTg { get; set; }
    public string? DeliverySlot { get; set; }
    public string? Location { get; set; }            // as the workbook (and the cash-in-transit company) writes it
    public string? Emirate { get; set; }
    public string SourceFile { get; set; } = "";
    public string ImportedBy { get; set; } = "";
    public DateTime ImportedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One physical loading of one ATM. Only a Confirmed record whose outcome is not Failed counts as the ATM's loading baseline;
/// generating or dispatching an order never writes one. Notes are what the ATM held after the loading.
/// </summary>
public class CashLoading : Entity
{
    public string AtmId { get; set; } = "";
    public string AtmName { get; set; } = "";
    public DateTime LoadedUtc { get; set; }
    public string Outcome { get; set; } = "Full";    // Full | Partial | Failed
    public string Status { get; set; } = "Pending";  // Pending | Confirmed | Rejected
    public string Source { get; set; } = "Manual";   // Manual | Order | KTC | Workbook
    public int? OrderId { get; set; }
    public int Notes100 { get; set; }
    public int Notes500 { get; set; }
    public int Notes1000 { get; set; }
    public string Remarks { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string? DecidedBy { get; set; }
    public DateTime? DecidedUtc { get; set; }
}

// ---------- Cash planning: stored replenishment orders, manual overrides, admin settings ----------

/// <summary>A recommended replenishment order. Draft until a second person approves it; dispatch to the CIT company is a separate step.</summary>
public class CashPlanOrder : Entity
{
    public DateTime OrderDay { get; set; }           // portal-local date
    public string Slot { get; set; } = "";           // "08:00" or "manual"
    public string Status { get; set; } = "Draft";    // Draft | Approved | Dispatched | Acknowledged | Completed | Cancelled | Rejected
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "system";
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedUtc { get; set; }
    public string? DispatchReference { get; set; }   // CIT (Brinks CPC) reference
    public string? Notes { get; set; }
    public List<CashPlanOrderLine> Lines { get; set; } = new();
}

public class CashPlanOrderLine : Entity
{
    public int OrderId { get; set; }
    public string AtmId { get; set; } = "";
    public string AtmName { get; set; } = "";
    public string Region { get; set; } = "";
    public string City { get; set; } = "";
    public string Location { get; set; } = "";
    public string Branch { get; set; } = "";
    public decimal CurrentPct { get; set; }
    public decimal ForecastPct { get; set; }
    public string Priority { get; set; } = "P4";
    public string Risk { get; set; } = "Low";
    public DateTime? ExpectedCashoutUtc { get; set; }
    public DateTime VisitFromUtc { get; set; }
    public DateTime VisitToUtc { get; set; }
    public string LoadsJson { get; set; } = "[]";    // [{denomination, currentNotes, loadNotes}]
    public int TotalNotes { get; set; }
    public decimal TotalAmount { get; set; }
    public double Confidence { get; set; }
    public bool SameSiteAddOn { get; set; }
    public bool ManualOverride { get; set; }
    public int TripNo { get; set; }
    public string Comments { get; set; } = "";
}

/// <summary>Manual change to the recommendation for one ATM (exclude, force, set load, set visit time, set priority). Reason is mandatory; it expires.</summary>
public class CashPlanOverride : Entity
{
    public string AtmId { get; set; } = "";
    public string Type { get; set; } = "";           // ForceInclude | Exclude | SetLoad | SetVisitTime | SetPriority
    public string PayloadJson { get; set; } = "{}";  // SetLoad {"100":2000}; SetVisitTime {"visitUtc":"..."}; SetPriority {"priority":"P1"}
    public string Reason { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ValidUntilUtc { get; set; }
    public bool Active { get; set; } = true;
}

/// <summary>Admin changes to the CashPlan settings (partial JSON merged over appsettings). One row, key "cashplan".</summary>
public class CashPlanSetting : Entity
{
    public string Key { get; set; } = "cashplan";
    public string Json { get; set; } = "{}";
    public string UpdatedBy { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}
