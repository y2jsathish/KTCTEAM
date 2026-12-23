using ClosedXML.Excel;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Logic;
using Ktc.Application.Models;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Ktc.Infrastructure.Services;

/// <summary>The imported per-ATM workbook values, keyed by KTC ATM id.</summary>
public static class CashWorkbookStore
{
    public static async Task<Dictionary<string, CashAtmData>> LoadAsync(IUnitOfWork uow, CancellationToken ct) =>
        (await uow.Repo<CashAtmProfile>().Query().AsNoTracking().ToListAsync(ct)).ToDictionary(p => p.AtmId, ToData);

    private static CashAtmData ToData(CashAtmProfile p)
    {
        var mix = new Dictionary<int, double>(); var max = new Dictionary<int, int>();
        foreach (var (value, share, limit) in new[] { (100, p.Mix100, p.Max100), (500, p.Mix500, p.Max500), (1000, p.Mix1000, p.Max1000) })
        {
            if (share is { } s) mix[value] = s;
            if (limit is { } n) max[value] = n;
        }
        return new(p.NormalDailyAed, p.PeakDailyAed, mix, max) { NeverOrder = p.NeverOrder, AlwaysAdd = p.AlwaysAdd, IsTg = p.IsTg, DeliverySlot = p.DeliverySlot };
    }
}

public class CashWorkbookImportService : ICashWorkbookImportService
{
    private const string Sheet = "Machines";
    private readonly IDashboardService _dash; private readonly IUnitOfWork _uow; private readonly IAuditService _audit;
    public CashWorkbookImportService(IDashboardService dash, IUnitOfWork uow, IAuditService audit) { _dash = dash; _uow = uow; _audit = audit; }

    public async Task<CashWorkbookImportResult> ImportAsync(Stream workbook, string fileName, bool commit, string actor, CancellationToken ct = default)
    {
        var rows = ReadSheet(workbook);
        workbook.Position = 0;
        var tg = ReadTg(workbook);
        var portal = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).Select(a => (a.Id, a.Name)).ToList();
        if (portal.Count == 0) throw new OrderRuleException("KTC returned no ATMs, so nothing can be matched. Try again when KTC is reachable.");
        var (atms, result) = CashWorkbookRules.Read(rows, portal, tg);
        if (!commit) return result;
        if (atms.Count == 0) throw new OrderRuleException("No row of the workbook could be matched to a portal ATM, so nothing was imported.");

        // add or replace per ATM; ATMs that are not in this file keep what they had
        var repo = _uow.Repo<CashAtmProfile>();
        var existing = (await repo.Query().ToListAsync(ct)).ToDictionary(p => p.AtmId);
        var now = DateTime.UtcNow;
        foreach (var a in atms)
        {
            if (!existing.TryGetValue(a.AtmId, out var p)) { p = new CashAtmProfile { AtmId = a.AtmId }; await repo.AddAsync(p, ct); }
            else repo.Update(p);
            var d = a.Data;
            p.AtmName = a.AtmName; p.NormalDailyAed = d.NormalDailyAed; p.PeakDailyAed = d.PeakDailyAed;
            p.Mix100 = Share(100); p.Mix500 = Share(500); p.Mix1000 = Share(1000);
            p.Max100 = d.MaxFor(100); p.Max500 = d.MaxFor(500); p.Max1000 = d.MaxFor(1000);
            p.NeverOrder = d.NeverOrder; p.AlwaysAdd = d.AlwaysAdd; p.DeliverySlot = d.DeliverySlot;
            if (tg.Count > 0) p.IsTg = d.IsTg;     // an empty or missing list never clears the marks
            p.SourceFile = fileName.Length > 260 ? fileName[^260..] : fileName; p.ImportedBy = actor; p.ImportedUtc = now;
            double? Share(int v) => d.Mix.TryGetValue(v, out var s) ? s : null;
        }
        await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashForecast", "Workbook imported", fileName, $"{atms.Count} ATM(s) saved, {result.Rejected} row(s) rejected", userOverride: actor);
        return result with { Saved = true };
    }

    /// <summary>ATM names in column A of the 'TG Machines' sheet (empty when there is no such sheet).</summary>
    public static List<string> ReadTg(Stream content)
    {
        using var wb = new XLWorkbook(content);
        if (!wb.TryGetWorksheet("TG Machines", out var ws)) return new();
        var last = Math.Min(ws.Column(1).LastCellUsed()?.Address.RowNumber ?? 1, 20_000);
        return Enumerable.Range(2, Math.Max(0, last - 1)).Select(r => ws.Cell(r, 1).GetFormattedString().Trim()).Where(v => v.Length > 0).ToList();
    }

    /// <summary>Data rows of the Machines sheet, keyed by header. Formula cells give their saved value.</summary>
    public static List<CashWorkbookRow> ReadSheet(Stream content)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(content); }
        catch (Exception e) { throw new OrderRuleException("The file could not be read as a workbook: " + e.Message); }
        using (wb)
        {
            if (!wb.TryGetWorksheet(Sheet, out var ws)) throw new OrderRuleException($"The workbook has no '{Sheet}' sheet.");
            var headers = ws.Row(1).CellsUsed().GroupBy(c => c.GetString().Trim()).ToDictionary(g => g.Key, g => g.First().Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
            var missing = CashWorkbookRules.Headers.Where(h => !headers.ContainsKey(h)).ToList();
            if (missing.Count > 0) throw new OrderRuleException($"The '{Sheet}' sheet is missing the column(s): {string.Join(", ", missing)}.");
            var last = ws.LastRowUsed()?.RowNumber() ?? 1;
            if (last > 20_000) throw new OrderRuleException($"The '{Sheet}' sheet has too many rows.");
            var rows = new List<CashWorkbookRow>();
            for (var r = 2; r <= last; r++)
                rows.Add(new(r, CashWorkbookRules.Headers.ToDictionary(h => h, h =>
                {
                    var cell = ws.Cell(r, headers[h]);
                    var v = cell.HasFormula ? cell.CachedValue : cell.Value;
                    return v.IsNumber ? v.GetNumber() : v.IsText ? v.GetText() : v.IsBlank || v.IsError ? null : (object?)v.ToString();
                })));
            return rows;
        }
    }
}
