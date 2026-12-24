namespace Ktc.Application.Models;

/// <summary>What the cash workbook says about one ATM: usage per day in AED, its split by note value and the most notes per value.</summary>
public record CashAtmData(decimal? NormalDailyAed, decimal? PeakDailyAed, IReadOnlyDictionary<int, double> Mix, IReadOnlyDictionary<int, int> Max)
{
    public bool NeverOrder { get; init; }
    public bool AlwaysAdd { get; init; }
    public bool IsTg { get; init; }
    public string? Location { get; init; }
    public string? Emirate { get; init; }
    public string? DeliverySlot { get; init; }          // used when no slot follows from the fill %

    /// <summary>Notes of one value taken per day; the normal rate is used when there is no peak rate. Null when the workbook gives none.</summary>
    public double? NotesPerDay(decimal denomination, bool peak)
    {
        var aed = peak ? PeakDailyAed ?? NormalDailyAed : NormalDailyAed;
        return aed > 0 && denomination > 0 && Mix.TryGetValue((int)denomination, out var share) && share > 0
            ? (double)aed.Value * share / (double)denomination : null;
    }
    public int? MaxFor(decimal denomination) => Max.TryGetValue((int)denomination, out var n) ? n : null;

    /// <summary>The same data without the usage rates and note mix unless Workbook.Usage is "Workbook"; note limits and order marks always stay.</summary>
    public CashAtmData ForUsage(string? usage) => string.Equals(usage, "Workbook", StringComparison.OrdinalIgnoreCase)
        ? this : this with { NormalDailyAed = null, PeakDailyAed = null, Mix = new Dictionary<int, double>() };
}

public record CashWorkbookIssue(int Row, string Atm, bool Rejected, string Message);
public record CashWorkbookImportResult(bool Saved, int RowsRead, int Matched, int Rejected, int WithRates, int PortalAtmsWithoutRow, IReadOnlyList<CashWorkbookIssue> Issues)
{
    public int PendingLoadings { get; init; }
}
