using Ktc.Application.Logic;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Xunit;

namespace Ktc.Tests;

public class CashValidationTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    private static TransactionDto Tx(string id, string type, decimal amount, string session = "s1", string currency = "", int minutes = 0, bool ok = true) =>
        new() { Id = id, AtmId = "1", Type = type, Success = ok, Amount = amount, Currency = currency, SessionId = session, TimeUtc = Now.AddMinutes(minutes) };

    private static decimal Withdrawn(params TransactionDto[] tx) => CashForecastRules.Daily(tx, t => t, Now.Date.AddDays(1)).Sum(d => d.Withdrawn);

    [Fact]
    public void A_repeated_transaction_counts_once_and_another_currency_not_at_all() =>
        Assert.Equal(300m, Withdrawn(Tx("1", "Withdrawal", 100), Tx("1", "Withdrawal", 100), Tx("2", "Withdrawal", 200, currency: "AED"), Tx("3", "Withdrawal", 900, currency: "USD")));

    [Fact]
    public void A_reversal_cancels_the_withdrawal_it_reverses_and_is_not_one_itself()
    {
        Assert.Equal(500m, Withdrawn(Tx("1", "Withdrawal", 500), Tx("2", "Withdrawal", 100, "s2"), Tx("3", "Withdrawal Reversal", 100, "s2", minutes: 1)));
        // another session, a failed reversal and a different amount cancel nothing
        Assert.Equal(100m, Withdrawn(Tx("1", "Withdrawal", 100), Tx("2", "Reversal", 100, "s9", minutes: 1), Tx("3", "Reversal", 100, minutes: 1, ok: false), Tx("4", "Reversal", 50, minutes: 1)));
    }

    private static AtmCashForecast Forecast(params CashUnitLevel[] units) =>
        CashForecastRules.Build(new CashForecastInput("1", "A", "", Now, Now.AddHours(4), units, null, Array.Empty<CashSnapshotPoint>(), null, null, null, Array.Empty<CashDailyPoint>()), new CashForecastOptions());

    [Fact]
    public void Old_readings_are_flagged_and_other_currency_cassettes_left_out()
    {
        var fresh = Forecast(new CashUnitLevel("CDM", "1", "Cash", "OK", 100, 1000, Now.AddDays(-3)), new CashUnitLevel("CDM", "2", "Cash", "OK", 100, 1000, Now));
        Assert.Null(fresh.StaleReading);
        var f = Forecast(new CashUnitLevel("CDM", "1", "Cash", "OK", 100, 1000, Now.AddHours(-30)), new CashUnitLevel("CDM", "2", "Cash", "OK", 20, 500, Now, "USD"));
        Assert.Contains("2026-12-14 02:00", f.StaleReading);
        Assert.Contains("20 USD", f.ForeignCash);
        Assert.Equal((100_000m, 1), (f.CashAmount, f.Units.Count));
    }
}
