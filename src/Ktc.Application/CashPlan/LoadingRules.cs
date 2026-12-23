using Ktc.Domain.Entities;

namespace Ktc.Application.CashPlan;

public static class LoadingStatus { public const string Pending = "Pending", Confirmed = "Confirmed", Rejected = "Rejected"; }
public static class LoadingOutcome { public const string Full = "Full", Partial = "Partial", Failed = "Failed"; }

/// <summary>Which loading is an ATM's baseline. Pure.</summary>
public static class LoadingRules
{
    /// <summary>KTC and the record may time the same visit differently.</summary>
    public static readonly TimeSpan SameVisit = TimeSpan.FromHours(12);

    public static bool Counts(CashLoading l) => l.Status == LoadingStatus.Confirmed && l.Outcome != LoadingOutcome.Failed;

    public static int NotesOf(CashLoading l, int denomination) => denomination switch { 100 => l.Notes100, 500 => l.Notes500, 1000 => l.Notes1000, _ => 0 };

    /// <summary>The workbook rule with full swap orders the whole new content; the planner and top-up order notes to add.</summary>
    public static bool ReplacesCassettes(string orderComments, ForecastingSettings s) =>
        orderComments.Contains("Workbook rule:", StringComparison.Ordinal) && !string.Equals(s.Workbook.LoadModel, LoadModels.TopUp, StringComparison.OrdinalIgnoreCase);

    public static int NotesAfter(int currentNotes, int loadNotes, bool replaces) => replaces ? loadNotes : currentNotes + loadNotes;

    /// <summary>
    /// The confirmed loading, unless KTC shows a later replenishment that nobody has confirmed: then KTC's own figure is used
    /// (<c>Unconfirmed</c> = true) so an old record is never measured against newer cash.
    /// </summary>
    public static (CashLoading? Use, bool Unconfirmed) Baseline(CashLoading? confirmed, DateTime? ktcReplenishedUtc) =>
        confirmed == null ? (null, false)
        : ktcReplenishedUtc is { } k && k - confirmed.LoadedUtc > SameVisit ? (null, true)
        : (confirmed, false);
}
