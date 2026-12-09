namespace Ktc.Application.CashPlan;

public record CashPlanLoad(decimal Denomination, long CurrentNotes, int LoadNotes);
public record CashPlanVisit(string AtmId, string AtmName, string Region, decimal CurrentPct, decimal ForecastPct, string Priority, string Risk,
    DateTime? ExpectedCashoutUtc, DateTime VisitFromUtc, DateTime VisitToUtc, IReadOnlyList<CashPlanLoad> Loads, int TotalNotes, decimal TotalAmount,
    double Confidence, bool SameSiteAddOn, IReadOnlyList<string> Comments, bool Manual = false, int TripNo = 0, string Location = "", string City = "", string Branch = "");
public record CashPlanTrip(string Region, DateOnly Date, int Stops, decimal TotalCash, double Km, decimal Cost, IReadOnlyList<string> AtmIds);
/// <summary>Recommended replenishment orders (estimate). Draft only: nothing is dispatched. Basis explains where the numbers come from.</summary>
public record CashPlanResult(DateTime GeneratedUtc, int AtmsConsidered, int AtmsWithoutHistory, IReadOnlyList<CashPlanVisit> Visits, IReadOnlyList<CashPlanTrip> Trips, IReadOnlyList<string> Warnings);

public interface ICashPlanService
{
    Task<CashPlanResult> GetPlanAsync(CancellationToken ct = default);
}

public record CashPlanOrderLineDto(int Id, string AtmId, string AtmName, string Region, string City, string Location, string Branch, decimal CurrentPct, decimal ForecastPct, string Priority, string Risk, DateTime? ExpectedCashoutUtc,
    DateTime VisitFromUtc, DateTime VisitToUtc, IReadOnlyList<CashPlanLoad> Loads, int TotalNotes, decimal TotalAmount, double Confidence, bool SameSiteAddOn, bool ManualOverride, int TripNo, string Comments);
public record CashPlanOrderDto(int Id, DateTime OrderDay, string Slot, string Status, DateTime CreatedUtc, string CreatedBy, string? ApprovedBy, DateTime? ApprovedUtc, string? DispatchReference,
    int Lines, decimal TotalAmount, IReadOnlyList<CashPlanOrderLineDto>? Detail = null);
public record GenerateOrderResult(CashPlanOrderDto? Order, int Skipped, int Escalated, string Message);
public record CashPlanOverrideDto(int Id, string AtmId, string Type, string PayloadJson, string Reason, string CreatedBy, DateTime CreatedUtc, DateTime ValidUntilUtc);
public record DispatchResult(bool Accepted, string? Reference, string? Error);
public class OrderRuleException : Exception { public OrderRuleException(string m) : base(m) { } }

/// <summary>CIT dispatch (Brinks CPC). The real interface is not confirmed; see BrinksGateways.</summary>
public interface IDispatchGateway
{
    Task<DispatchResult> SubmitAsync(CashPlanOrderDto order, IReadOnlyDictionary<string, string> atmLocations, CancellationToken ct);
    Task<bool> CancelAsync(string reference, CancellationToken ct);
}

public interface ICashPlanOrderService
{
    Task<GenerateOrderResult> GenerateAsync(string slot, string actor, CancellationToken ct = default);
    Task<IReadOnlyList<CashPlanOrderDto>> ListAsync(string? status, int take, CancellationToken ct = default);
    Task<CashPlanOrderDto?> GetAsync(int id, CancellationToken ct = default);
    Task<CashPlanOrderDto> ApproveAsync(int id, string actor, bool isAdmin, CancellationToken ct = default);
    Task<DispatchResult> DispatchAsync(int id, string actor, CancellationToken ct = default);
    Task<CashPlanOrderDto> SetStatusAsync(int id, string status, string actor, CancellationToken ct = default);
    Task<(byte[] Data, string FileName, string Mime)> ExportAsync(int id, string format, CancellationToken ct = default);
    Task<IReadOnlyList<CashPlanOverrideDto>> ListOverridesAsync(CancellationToken ct = default);
    Task<CashPlanOverrideDto> AddOverrideAsync(string atmId, string type, string payloadJson, string reason, int validHours, string actor, CancellationToken ct = default);
    Task RevokeOverrideAsync(int id, string actor, CancellationToken ct = default);
    Task<string> GetSettingsJsonAsync(CancellationToken ct = default);
    Task<ForecastingSettings> SaveSettingsAsync(string json, string actor, CancellationToken ct = default);
}
