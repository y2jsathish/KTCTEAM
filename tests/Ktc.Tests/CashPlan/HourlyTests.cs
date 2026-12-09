using FluentAssertions;
using Ktc.Application.CashPlan;
using Ktc.Application.Logic;
using Ktc.Application.Models;
using Xunit;

namespace Ktc.Tests.CashPlan;

public class HourlyTests
{
    static readonly DateTime D = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
    static TransactionDto Tx(int hourUtc, decimal amt, bool ok = true, string type = "Cash Withdrawal") => new() { Id = hourUtc + "-" + amt, Type = type, TimeUtc = D.AddHours(hourUtc), Amount = amt, Success = ok };

    [Fact]
    public void Hourly_counts_successful_withdrawals_per_local_hour()
    {
        var h = CashForecastRules.Hourly(new[] { Tx(1, 500), Tx(1, 300), Tx(2, 100), Tx(2, 900, false), Tx(3, 200, true, "Deposit"), Tx(22, 100) }, t => t.AddHours(4));
        h.Should().HaveCount(3);
        h.Single(x => x.Hour == 5).Withdrawals.Should().Be(2);
        h.Single(x => x.Hour == 5).Amount.Should().Be(800);
        h.Single(x => x.Hour == 2).Day.Should().Be(D.AddDays(1).Date);   // 22:00 UTC is 02:00 next local day
    }

    [Fact]
    public void Hour_shape_sums_to_one_and_follows_data_when_there_is_plenty()
    {
        var obs = new double[24]; obs[9] = 5000; obs[10] = 5000;
        var s = CashForecastRules.HourShape(obs, PlanInput.DefaultShape);
        s.Sum().Should().BeApproximately(1, 1e-9);
        (s[9] + s[10]).Should().BeGreaterThan(0.9);
    }

    [Fact]
    public void Hour_shape_stays_near_default_with_no_data()
    {
        var s = CashForecastRules.HourShape(new double[24], PlanInput.DefaultShape);
        for (int h = 0; h < 24; h++) s[h].Should().BeApproximately(PlanInput.DefaultShape[h], 1e-9);
    }
}
