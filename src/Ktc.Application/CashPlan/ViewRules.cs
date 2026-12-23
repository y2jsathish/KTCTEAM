using Ktc.Domain.Entities;

namespace Ktc.Application.CashPlan;

/// <summary>Accuracy and exception rules of the forecast views. Pure.</summary>
public static class ViewRules
{
    /// <summary>Scores (forecast, actual) amounts per day; empty when nothing was withdrawn.</summary>
    public static ErrorScore Score(IReadOnlyList<(decimal Forecast, decimal Actual)> days)
    {
        var actual = days.Sum(d => d.Actual);
        if (actual <= 0) return new(null, null, days.Count);
        return new((double)(days.Sum(d => Math.Abs(d.Forecast - d.Actual)) / actual), (double)((days.Sum(d => d.Forecast) - actual) / actual), days.Count);
    }

    /// <summary>Order lines whose visit ended over a day ago with no confirmed loading since it began.</summary>
    public static IEnumerable<CashException> Overdue(IEnumerable<CashPlanOrder> orders, IReadOnlyList<CashLoading> loadings, DateTime nowUtc) =>
        from o in orders
        where o.Status is "Approved" or "Dispatched" or "Acknowledged" or "Completed"
        from l in o.Lines
        where l.VisitToUtc < nowUtc.AddDays(-1) && l.VisitToUtc > nowUtc.AddDays(-14)
              && !loadings.Any(x => x.AtmId == l.AtmId && x.Status == LoadingStatus.Confirmed && x.LoadedUtc >= l.VisitFromUtc - LoadingRules.SameVisit)
        select new CashException("Warning", "Loading not confirmed", l.AtmId, l.AtmName, $"Order {o.Id} ({o.Status}): the visit window has passed and no confirmed loading is recorded.");

    public static IEnumerable<CashException> Loadings(IEnumerable<CashLoading> loadings, DateTime nowUtc)
    {
        foreach (var l in loadings)
        {
            if (l.Status == LoadingStatus.Pending && l.CreatedUtc < nowUtc.AddDays(-1))
                yield return new("Info", "Waiting for confirmation", l.AtmId, l.AtmName, $"{l.Source} loading of {l.LoadedUtc:dd MMM} has been pending for over a day.");
            if (l.Status == LoadingStatus.Confirmed && l.Outcome != LoadingOutcome.Full && l.LoadedUtc > nowUtc.AddDays(-7))
                yield return new(l.Outcome == LoadingOutcome.Failed ? "Critical" : "Warning", l.Outcome + " loading", l.AtmId, l.AtmName,
                    $"{l.LoadedUtc:dd MMM}: {(l.Remarks.Length > 0 ? l.Remarks : "no remarks")}");
        }
    }
}
