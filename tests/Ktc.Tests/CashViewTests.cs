using Ktc.Application.CashPlan;
using Ktc.Domain.Entities;

namespace Ktc.Tests;

public class CashViewTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Error_and_bias_are_shares_of_what_was_withdrawn()
    {
        var s = ViewRules.Score(new[] { (120m, 100m), (80m, 100m), (130m, 100m) });
        Assert.Equal((70d / 300, 30d / 300, 3), (s.Wape!.Value, s.Bias!.Value, s.Days));
        Assert.Null(ViewRules.Score(new[] { (100m, 0m) }).Wape);
    }

    [Fact]
    public void A_passed_visit_without_a_confirmed_loading_is_an_exception()
    {
        var order = new CashPlanOrder { Status = "Approved", Lines = { new CashPlanOrderLine { AtmId = "1", AtmName = "A", VisitFromUtc = Now.AddDays(-3), VisitToUtc = Now.AddDays(-3).AddHours(2) } } };
        Assert.Single(ViewRules.Overdue(new[] { order }, Array.Empty<CashLoading>(), Now));
        var loaded = new CashLoading { AtmId = "1", Status = "Confirmed", LoadedUtc = Now.AddDays(-3).AddHours(1) };
        Assert.Empty(ViewRules.Overdue(new[] { order }, new[] { loaded }, Now));
        order.Status = "Draft";
        Assert.Empty(ViewRules.Overdue(new[] { order }, Array.Empty<CashLoading>(), Now));
    }

    [Fact]
    public void Old_pending_and_failed_loadings_are_listed()
    {
        var items = ViewRules.Loadings(new[]
        {
            new CashLoading { AtmId = "1", Status = "Pending", CreatedUtc = Now.AddDays(-2) },
            new CashLoading { AtmId = "2", Status = "Confirmed", Outcome = "Failed", LoadedUtc = Now.AddDays(-1) },
            new CashLoading { AtmId = "3", Status = "Confirmed", Outcome = "Full", LoadedUtc = Now.AddDays(-1), CreatedUtc = Now.AddDays(-2) },
        }, Now).ToList();
        Assert.Equal(new[] { ("1", "Info"), ("2", "Critical") }, items.Select(i => (i.AtmId, i.Severity)));
    }
}
