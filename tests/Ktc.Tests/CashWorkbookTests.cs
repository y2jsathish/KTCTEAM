using ClosedXML.Excel;
using Ktc.Application.CashPlan;
using Ktc.Application.Logic;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Ktc.Infrastructure.Services;

namespace Ktc.Tests;

public class CashWorkbookTests
{
    private static CashWorkbookRow Row(int n, string atm, object? normal = null, object? peak = null, double mix100 = 0.2, double mix500 = 0.3, double mix1000 = 0.5, object? max100 = null) =>
        new(n, new Dictionary<string, object?>
        {
            [CashWorkbookRules.Name] = atm, [CashWorkbookRules.Normal] = normal, [CashWorkbookRules.Peak] = peak,
            ["Trend: mix 100"] = mix100, ["Trend: mix 500"] = mix500, ["Trend: mix 1000"] = mix1000,
            ["Max 100 notes"] = max100 ?? 3000d, ["Max 500 notes"] = 1500d, ["Max 1000 notes"] = 0d,
        });

    private static readonly (string, string)[] Portal = { ("1", "ADB1"), ("2", "ADB2"), ("3", "ADB3"), ("4", "ADB3") };

    [Fact]
    public void Rows_are_matched_by_name_and_bad_or_ambiguous_rows_are_rejected_with_a_reason()
    {
        var (atms, r) = CashWorkbookRules.Read(new[]
        {
            Row(2, " adb1 ", 100_000d, 150_000d),
            Row(3, "ADB3", 100_000d),                    // two portal ATMs
            Row(4, "ADB9", 100_000d),                    // unknown
            Row(5, "ADB2", "lots"),                      // not a number
            Row(6, "ADB1", 100_000d),                    // repeated
        }, Portal);
        Assert.Equal("1", Assert.Single(atms).AtmId);
        Assert.Equal((5, 1, 4, 1, 3, false), (r.RowsRead, r.Matched, r.Rejected, r.WithRates, r.PortalAtmsWithoutRow, r.Saved));
        Assert.Contains(r.Issues, i => i.Row == 3 && i.Message.Contains("ids 3, 4"));
        Assert.Contains(r.Issues, i => i.Row == 4 && i.Message.Contains("No portal ATM"));
    }

    [Fact]
    public void A_mix_that_does_not_add_up_rejects_the_row()
    {
        var (atms, r) = CashWorkbookRules.Read(new[] { Row(2, "ADB1", 100_000d, mix100: 0.9) }, Portal);
        Assert.Empty(atms);
        Assert.Contains("adds up", Assert.Single(r.Issues).Message);
    }

    private static readonly CashAtmData Data = new(100_000m, 150_000m, new Dictionary<int, double> { [100] = 0.2, [500] = 0.8 }, new Dictionary<int, int> { [100] = 3000, [500] = 1000 });

    [Fact]
    public void Notes_per_day_come_from_the_amount_and_the_mix()
    {
        Assert.Equal(200, Data.NotesPerDay(100, false));
        Assert.Equal(300, Data.NotesPerDay(100, true));
        Assert.Null(Data.NotesPerDay(1000, false));
        Assert.Equal(200, new CashAtmData(100_000m, null, Data.Mix, Data.Max).NotesPerDay(100, true));
    }

    [Theory]
    [InlineData(25, true)] [InlineData(31, true)] [InlineData(10, true)] [InlineData(11, false)] [InlineData(24, false)]
    public void Salary_window_wraps_the_month_end(int day, bool peak) => Assert.Equal(peak, new PeakSettings().InSalaryWindow(new DateOnly(2026, 12, day)));

    private static AtmCashForecast Forecast(CashAtmData? data, params CashSnapshotPoint[] history)
    {
        var now = new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);
        var units = new[]
        {
            new CashUnitLevel("CDM", "1", "Cash", "OK", 100, 1000, now),
            new CashUnitLevel("CDM", "2", "Cash", "OK", 100, 1000, now),
        };
        return CashForecastRules.Build(new CashForecastInput("1", "ADB1", "", now, now.AddHours(4), units, null, history, null, null, null, Array.Empty<CashDailyPoint>(), null, data), new CashForecastOptions());
    }

    [Fact]
    public void Workbook_rates_fill_the_gap_and_its_limit_caps_the_load()
    {
        var without = Forecast(null);
        Assert.All(without.Units, u => Assert.Equal(CashForecastRules.SourceNone, u.RateSource));
        var f = Forecast(Data);
        Assert.All(f.Units, u => Assert.Equal((CashForecastRules.SourceWorkbook, 100d, 1500L), (u.RateSource, u.NotesPerDay!.Value, u.MaxNotes!.Value)));
        var small = Forecast(Data with { Max = new Dictionary<int, int> { [100] = 2200 }, NormalDailyAed = 500_000m });
        Assert.All(small.Suggestion!.Loads, l => Assert.Equal(1100, l.TargetNotes));
    }

    [Fact]
    public void Measured_usage_wins_over_the_workbook()
    {
        var days = Enumerable.Range(0, 8).Select(i => new DateTime(2026, 12, 1).AddDays(i)).ToArray();
        var history = days.SelectMany((d, i) => new[] { new CashSnapshotPoint(d, "1", 100, 2000 - i * 50), new CashSnapshotPoint(d, "2", 100, 2000 - i * 50) }).ToArray();
        Assert.All(Forecast(Data, history).Units, u => Assert.NotEqual(CashForecastRules.SourceWorkbook, u.RateSource));
    }

    [Fact]
    public void The_Machines_sheet_is_read_by_column_header()
    {
        using var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Machines"); var c = 1;
            foreach (var h in CashWorkbookRules.Headers) { ws.Cell(1, c).Value = h; if (h == CashWorkbookRules.Name) ws.Cell(2, c).Value = "ADB1"; else ws.Cell(2, c).Value = 1; c++; }
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        var row = Assert.Single(CashWorkbookImportService.ReadSheet(ms));
        Assert.Equal("ADB1", row.Cells[CashWorkbookRules.Name]);
        Assert.Throws<OrderRuleException>(() => CashWorkbookImportService.ReadSheet(new MemoryStream(new byte[] { 1, 2, 3 })));
    }
}
