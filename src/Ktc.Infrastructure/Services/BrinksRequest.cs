using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace Ktc.Infrastructure.Services;

public record BrinksLine(string Client, string AtmName, string Location, string Emirate, int Notes1000, int Notes500, int Notes100,
    decimal FillPct, string Slot, bool IsTg, string Why, double? CashLeftDays);

/// <summary>
/// The "ATM Replenishment Request" sent to Brinks, laid out like the cash workbook's Order sheet (columns A to M and the order totals),
/// one sheet per client. Trip Number is left blank, as in the workbook.
/// </summary>
public static class BrinksRequest
{
    private static readonly Regex WorkbookWhy = new(@"Workbook rule: (.+?)\.(?: |$)", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex CashLeft = new(@"Cash left (\d+(?:\.\d+)?) days\.", RegexOptions.None, TimeSpan.FromSeconds(1));

    /// <summary>The "Why" text: the workbook rule's reason, else the planner's first sentence.</summary>
    public static string Why(string comments)
    {
        var m = WorkbookWhy.Match(comments);
        if (m.Success) return m.Groups[1].Value;
        // only the first sentence: the rest are planning notes that are not for the cash-in-transit company
        var end = comments.IndexOf(". ", StringComparison.Ordinal);
        var first = (end < 0 ? comments : comments[..end]).TrimEnd('.');
        return first.Length > 200 ? first[..200] : first;
    }

    public static double? Days(string comments) => CashLeft.Match(comments) is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    public static byte[] Build(DateTime orderDate, IReadOnlyList<BrinksLine> lines)
    {
        using var wb = new XLWorkbook();
        var clients = lines.GroupBy(l => l.Client).OrderBy(g => g.Key).ToList();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var client in clients)
        {
            var name = clients.Count == 1 ? "Order" : Regex.Replace(client.Key, @"[\[\]\*\?/\\:']", " ").Trim();
            if (name.Length == 0) name = "Order";
            if (name.Length > 28) name = name[..28];
            for (var i = 2; !used.Add(name); i++) name = $"{name} {i}";
            Sheet(wb.AddWorksheet(name), client.Key, orderDate, client.OrderBy(l => l.AtmName, StringComparer.OrdinalIgnoreCase).ToList());
        }
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    private static void Sheet(IXLWorksheet ws, string client, DateTime orderDate, List<BrinksLine> lines)
    {
        ws.Cell("A1").Value = $"\"Brinks- {client}  DN- ATM Replenishment Request\""; ws.Cell("A1").Style.Font.Bold = true; ws.Cell("A1").Style.Font.FontSize = 13;
        ws.Cell("E1").Value = "Order date:"; ws.Cell("G1").Value = orderDate.Date; ws.Cell("G1").Style.DateFormat.Format = "dd-mmm-yyyy";
        ws.Cell("E1").Style.Font.Bold = true; ws.Cell("G1").Style.Font.Bold = true;
        string[] head = { "ATM ID", "ATM Location", "Denominations Numbers of Notes", "", "", "", "Total Amount", "Fill Factor %", "Trip Number", "Emirate", "Remarks", "Why", "Cash left (days)" };
        for (var c = 0; c < head.Length; c++)
        {
            if (head[c].Length > 0) ws.Cell(2, c + 1).Value = head[c];
            if (c is < 2 or > 5) ws.Range(2, c + 1, 3, c + 1).Merge();
        }
        ws.Range("C2:F2").Merge();
        int[] notes = { 1000, 500, 50, 100 };
        for (var c = 0; c < notes.Length; c++) ws.Cell(3, c + 3).Value = notes[c];
        var header = ws.Range("A2:M3").Style;
        header.Font.Bold = true; header.Font.FontColor = XLColor.White; header.Fill.BackgroundColor = XLColor.FromHtml("#0B3D91");
        header.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; header.Alignment.Vertical = XLAlignmentVerticalValues.Center; header.Alignment.WrapText = true;

        var row = 4;
        foreach (var l in lines)
        {
            ws.Cell(row, 1).Value = l.AtmName; ws.Cell(row, 2).Value = l.Location;
            ws.Cell(row, 3).Value = l.Notes1000; ws.Cell(row, 4).Value = l.Notes500; ws.Cell(row, 5).Value = 0; ws.Cell(row, 6).Value = l.Notes100;
            ws.Cell(row, 7).Value = l.Notes1000 * 1000m + l.Notes500 * 500m + l.Notes100 * 100m;
            ws.Range(row, 3, row, 7).Style.NumberFormat.Format = "#,##0";
            ws.Cell(row, 8).Value = Math.Round(l.FillPct, 2);
            ws.Cell(row, 10).Value = l.Emirate;
            ws.Cell(row, 11).Value = !l.IsTg ? l.Slot : l.Slot.Length == 0 ? "TG" : l.Slot + " - TG";
            ws.Cell(row, 12).Value = l.Why;
            if (l.CashLeftDays is { } d) ws.Cell(row, 13).Value = Math.Round(d, 2);
            if (l.IsTg)
            {
                var tg = ws.Range(row, 1, row, 13).Style;
                tg.Fill.BackgroundColor = XLColor.FromHtml("#FFC7CE"); tg.Font.FontColor = XLColor.FromHtml("#9C0006");
            }
            else if (SlotColour(l.Slot) is { } colour) ws.Cell(row, 11).Style.Fill.BackgroundColor = XLColor.FromHtml(colour);
            row++;
        }
        if (lines.Count > 0)
        {
            var body = ws.Range(4, 1, row - 1, 13).Style;
            body.Border.InsideBorder = XLBorderStyleValues.Thin; body.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }

        ws.Cell("P2").Value = "Summary"; ws.Cell("P2").Style.Font.Bold = true;
        (string, long)[] totals =
        {
            ("Machines in order", lines.Count), ("Total amount (AED)", lines.Sum(l => l.Notes1000 * 1000L + l.Notes500 * 500L + l.Notes100 * 100L)),
            ("AED 1000 notes", lines.Sum(l => (long)l.Notes1000)), ("AED 500 notes", lines.Sum(l => (long)l.Notes500)), ("AED 100 notes", lines.Sum(l => (long)l.Notes100)),
        };
        for (var i = 0; i < totals.Length; i++)
        {
            ws.Cell(3 + i, 16).Value = totals[i].Item1; ws.Cell(3 + i, 17).Value = totals[i].Item2;
            ws.Cell(3 + i, 17).Style.NumberFormat.Format = "#,##0"; ws.Cell(3 + i, 17).Style.Font.Bold = true;
        }
        double[] widths = { 11, 40, 8, 8, 6, 8, 14.4, 10, 9.4, 11, 33.6, 26, 10, 13, 8, 20, 16 };
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(3);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.PrintAreas.Add(1, 1, Math.Max(row - 1, 8), 17); ws.PageSetup.SetRowsToRepeatAtTop(2, 3);
    }

    private static string? SlotColour(string slot) => slot switch
    {
        "Early Morning Replenishment" => "#FFF2CC",
        "7 o'clock Replenishment" or "8 o'clock Replenishment" or "9 o'clock Replenishment" => "#FDE7E5",
        "Evening Replenishment" => "#DDEBF7",
        _ => null
    };
}
