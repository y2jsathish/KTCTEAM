namespace Ktc.Application.CashPlan;

public record CashLoadingDto(int Id, string AtmId, string AtmName, DateTime LoadedUtc, string Outcome, string Status, string Source, int? OrderId,
    int Notes100, int Notes500, int Notes1000, decimal Amount, string Remarks, string CreatedBy, DateTime CreatedUtc, string? DecidedBy, DateTime? DecidedUtc);

public record CashLoadingInput(string AtmId, DateTime LoadedUtc, string Outcome, int Notes100, int Notes500, int Notes1000, string? Remarks);

public record CashLoadingDraftResult(int Added, int Skipped, string Message);

/// <summary>Physical loadings: recorded as Pending, counted only after a person confirms them.</summary>
public interface ICashLoadingService
{
    Task<IReadOnlyList<CashLoadingDto>> ListAsync(string? status, int take, CancellationToken ct = default);
    Task<CashLoadingDto> AddAsync(CashLoadingInput input, string actor, CancellationToken ct = default);
    /// <summary>Pending records for the lines of a dispatched order, with the ordered notes, to be corrected and confirmed.</summary>
    Task<CashLoadingDraftResult> FromOrderAsync(int orderId, string actor, CancellationToken ct = default);
    /// <summary>Pending records for replenishments KTC reports that are newer than what is recorded here.</summary>
    Task<CashLoadingDraftResult> FromKtcAsync(string actor, CancellationToken ct = default);
    Task<CashLoadingDto> ConfirmAsync(int id, CashLoadingInput? corrected, string actor, CancellationToken ct = default);
    Task<CashLoadingDto> RejectAsync(int id, string actor, CancellationToken ct = default);
    /// <summary>Confirms every pending record of one source that the actor did not create.</summary>
    Task<CashLoadingDraftResult> ConfirmAllAsync(string source, string actor, CancellationToken ct = default);
}
