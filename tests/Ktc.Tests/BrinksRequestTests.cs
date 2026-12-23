using ClosedXML.Excel;
using Ktc.Infrastructure.Services;

namespace Ktc.Tests;

public class BrinksRequestTests
{
    private static BrinksLine Line(string atm, string client = "ADCB", bool tg = false) =>
        new(client, atm, "Mall ATM", "Abu Dhabi", 1700, 1000, 1700, 32.15m, "13 o'clock Replenishment", tg, "At 32.1% now", 1.39);

    private static XLWorkbook Open(params BrinksLine[] lines) => new(new MemoryStream(BrinksRequest.Build(new DateTime(2026, 12, 23), lines)));

    [Fact]
    public void Rows_and_totals_follow_the_Order_sheet()
    {
        using var wb = Open(Line("ADB2", tg: true), Line("ADB1"));
        var ws = wb.Worksheet("Order");
        Assert.Equal("\"Brinks- ADCB  DN- ATM Replenishment Request\"", ws.Cell("A1").GetString());
        Assert.Equal("ADB1", ws.Cell("A4").GetString());
        Assert.Equal(new[] { "1700", "1000", "0", "1700", "2370000", "32.15", "", "Abu Dhabi", "13 o'clock Replenishment", "At 32.1% now", "1.39" },
            Enumerable.Range(3, 11).Select(c => ws.Cell(4, c).Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("13 o'clock Replenishment - TG", ws.Cell("K5").GetString());
        Assert.Equal((2, 4_740_000), ((int)ws.Cell("Q3").GetDouble(), (int)ws.Cell("Q4").GetDouble()));
    }

    [Fact]
    public void Each_client_gets_its_own_sheet()
    {
        using var wb = Open(Line("A", "Bank/One"), Line("B", "Bank Two"));
        Assert.Equal(new[] { "Bank Two", "Bank One" }.Order(), wb.Worksheets.Select(w => w.Name).Order());
    }

    [Fact]
    public void Why_and_days_left_come_from_the_order_comments()
    {
        const string c = "Workbook rule: At 32.1% now. 13 o'clock Replenishment. Cash left 1.39 days.";
        Assert.Equal(("At 32.1% now", 1.39), (BrinksRequest.Why(c), BrinksRequest.Days(c)!.Value));
        Assert.Equal("Current fill 30% (<= 45%)", BrinksRequest.Why("Current fill 30% (<= 45%). Expected cashout in 9.5h."));
        Assert.Null(BrinksRequest.Days("Expected cashout in 9h."));
    }

    /// <summary>Headings compared with the real workbook (not in the repository): set CASH_WORKBOOK to its path.</summary>
    [Fact]
    public void Headings_match_the_workbook_when_it_is_available()
    {
        var path = Environment.GetEnvironmentVariable("CASH_WORKBOOK");
        if (string.IsNullOrEmpty(path)) return;
        using var source = new XLWorkbook(path);
        using var made = Open(Line("ADB1"));
        var a = source.Worksheet("Order"); var b = made.Worksheet("Order");
        foreach (var cell in new[] { "A1", "E1", "A2", "B2", "C2", "G2", "H2", "I2", "J2", "K2", "L2", "M2", "C3", "D3", "E3", "F3", "P2", "P3", "P4", "P5", "P6", "P7" })
            Assert.Equal((cell, a.Cell(cell).Value.ToString()), (cell, b.Cell(cell).Value.ToString()));
    }
}
