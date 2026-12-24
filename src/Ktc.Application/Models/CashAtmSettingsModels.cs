namespace Ktc.Application.Models;

/// <summary>What a person maintains per ATM for cash planning: order marks, delivery slot, note limits and the cash carrier's location names.</summary>
public record CashAtmSettingsInput(bool NeverOrder, bool AlwaysAdd, bool IsTg, string? DeliverySlot, int? Max100, int? Max500, int? Max1000, string? Location, string? Emirate);

public record CashAtmSettingsRow(string AtmId, string AtmName, string Client, bool NeverOrder, bool AlwaysAdd, bool IsTg, string? DeliverySlot,
    int? Max100, int? Max500, int? Max1000, string? Location, string? Emirate, string? UpdatedBy, DateTime? UpdatedUtc);

public interface ICashAtmSettingsService
{
    /// <summary>Every portal ATM, with its settings where it has any.</summary>
    Task<IReadOnlyList<CashAtmSettingsRow>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(string atmId, CashAtmSettingsInput input, string actor, CancellationToken ct = default);
}
