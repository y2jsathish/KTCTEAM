using ClosedXML.Excel;
using Ktc.Application.CashPlan;
using Ktc.Domain.Entities;
using Ktc.Infrastructure.Services;

namespace Ktc.Tests;

public class CashLoadingTests
{
    private static readonly DateTime At = new(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);
    private static CashLoading Loading(string status = "Confirmed", string outcome = "Full") => new() { AtmId = "1", LoadedUtc = At, Status = status, Outcome = outcome, Notes100 = 2000, Notes500 = 1000 };

    [Theory]
    [InlineData("Confirmed", "Full", true)] [InlineData("Confirmed", "Partial", true)] [InlineData("Confirmed", "Failed", false)]
    [InlineData("Pending", "Full", false)] [InlineData("Rejected", "Full", false)]
    public void Only_a_confirmed_loading_that_happened_counts(string status, string outcome, bool counts) => Assert.Equal(counts, LoadingRules.Counts(Loading(status, outcome)));

    [Fact]
    public void A_later_KTC_replenishment_stops_an_old_confirmed_loading_being_used()
    {
        var c = Loading();
        Assert.Equal((c, false), LoadingRules.Baseline(c, null));
        Assert.Equal((c, false), LoadingRules.Baseline(c, At.AddHours(3)));      // the same visit, timed differently
        Assert.Equal((c, false), LoadingRules.Baseline(c, At.AddDays(-2)));
        Assert.Equal((null, true), LoadingRules.Baseline(c, At.AddDays(2)));
        Assert.Equal((null, false), LoadingRules.Baseline(null, At));
    }

    [Fact]
    public void An_order_line_becomes_the_notes_held_after_loading()
    {
        var s = new ForecastingSettings();
        Assert.False(LoadingRules.ReplacesCassettes("Current fill 30% (<= 45%).", s));
        Assert.True(LoadingRules.ReplacesCassettes("Workbook rule: At 30.0% now.", s));
        Assert.Equal((1500, 1900), (LoadingRules.NotesAfter(400, 1500, true), LoadingRules.NotesAfter(400, 1500, false)));
        s.Workbook.LoadModel = LoadModels.TopUp;
        Assert.False(LoadingRules.ReplacesCassettes("Workbook rule: At 30.0% now.", s));
    }

    [Fact]
    public void Current_Load_rows_are_read_and_unreadable_ones_left_out()
    {
        using var ms = new MemoryStream();
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Current Load");
            ws.Cell("A2").Value = "ADB1"; ws.Cell("C2").Value = 1500; ws.Cell("E2").Value = 100; ws.Cell("G2").Value = new DateTime(2026, 11, 19);
            ws.Cell("A3").Value = "ADB2"; ws.Cell("C3").Value = "lots";
            wb.SaveAs(ms);
        }
        ms.Position = 0;
        var row = Assert.Single(CashWorkbookImportService.ReadCurrentLoads(ms));
        Assert.Equal(("ADB1", 1500, 0, 100, new DateTime(2026, 11, 19)), (row.Atm, row.Notes100, row.Notes500, row.Notes1000, row.LoadedLocal!.Value));
    }
}
