namespace Ktc.Application.CashPlan;

public record CashPlanLoad(decimal Denomination, long CurrentNotes, int LoadNotes);
public record CashPlanVisit(string AtmId, string AtmName, string Region, decimal CurrentPct, decimal ForecastPct, string Priority, string Risk,
    DateTime? ExpectedCashoutUtc, DateTime VisitFromUtc, DateTime VisitToUtc, IReadOnlyList<CashPlanLoad> Loads, int TotalNotes, decimal TotalAmount,
    double Confidence, bool SameSiteAddOn, IReadOnlyList<string> Comments);
public record CashPlanTrip(string Region, DateOnly Date, int Stops, decimal TotalCash, double Km, decimal Cost, IReadOnlyList<string> AtmIds);
/// <summary>Recommended replenishment orders (estimate). Draft only: nothing is dispatched. Basis explains where the numbers come from.</summary>
public record CashPlanResult(DateTime GeneratedUtc, int AtmsConsidered, int AtmsWithoutHistory, IReadOnlyList<CashPlanVisit> Visits, IReadOnlyList<CashPlanTrip> Trips, IReadOnlyList<string> Warnings);

public interface ICashPlanService
{
    Task<CashPlanResult> GetPlanAsync(CancellationToken ct = default);
}
