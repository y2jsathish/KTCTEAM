using ClosedXML.Excel;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Logic;
using Ktc.Application.Models;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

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
        return new(p.NormalDailyAed, p.PeakDailyAed, mix, max) { NeverOrder = p.NeverOrder, AlwaysAdd = p.AlwaysAdd, IsTg = p.IsTg, DeliverySlot = p.DeliverySlot, Location = p.Location, Emirate = p.Emirate };
    }
}

public class CashWorkbookImportService : ICashWorkbookImportService
{
    private const string Sheet = "Machines";
    private readonly IDashboardService _dash; private readonly IUnitOfWork _uow; private readonly IAuditService _audit; private readonly ForecastingSettings _base;
    public CashWorkbookImportService(IDashboardService dash, IUnitOfWork uow, IAuditService audit, IOptions<ForecastingSettings> s) { _dash = dash; _uow = uow; _audit = audit; _base = s.Value; }

    public async Task<CashWorkbookImportResult> ImportAsync(Stream workbook, string fileName, bool commit, string actor, CancellationToken ct = default)
    {
        var rows = ReadSheet(workbook);
        workbook.Position = 0;
        var tg = ReadTg(workbook);
        workbook.Position = 0;
        var current = ReadCurrentLoads(workbook);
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
            p.NeverOrder = d.NeverOrder; p.AlwaysAdd = d.AlwaysAdd; p.DeliverySlot = d.DeliverySlot; p.Location = d.Location; p.Emirate = d.Emirate;
            if (tg.Count > 0) p.IsTg = d.IsTg;     // an empty or missing list never clears the marks
            p.SourceFile = fileName.Length > 260 ? fileName[^260..] : fileName; p.ImportedBy = actor; p.ImportedUtc = now;
            double? Share(int v) => d.Mix.TryGetValue(v, out var s) ? s : null;
        }
        var loadings = await AddCurrentLoadsAsync(current, atms, actor, now, ct);
        await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashForecast", "Workbook imported", fileName, $"{atms.Count} ATM(s) saved, {result.Rejected} row(s) rejected, {loadings} pending loading(s)", userOverride: actor);
        return result with { Saved = true, PendingLoadings = loadings };
    }

    /// <summary>The workbook's current loads become Pending records: they count only after someone confirms them.</summary>
    private async Task<int> AddCurrentLoadsAsync(List<CurrentLoad> rows, List<CashWorkbookAtm> atms, string actor, DateTime now, CancellationToken ct)
    {
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
        var byName = atms.ToDictionary(a => CashWorkbookRules.Clean(a.AtmName));
        var have = (await _uow.Repo<CashLoading>().Query().AsNoTracking().Where(l => l.Source == "Workbook").ToListAsync(ct))
            .Select(l => (l.AtmId, l.LoadedUtc, l.Notes100, l.Notes500, l.Notes1000)).ToHashSet();
        var added = 0;
        // the workbook uses the LOWEST row of each machine as its current load
        foreach (var row in rows.GroupBy(r => CashWorkbookRules.Clean(r.Atm)).Select(g => g.Last()))
        {
            if (!byName.TryGetValue(CashWorkbookRules.Clean(row.Atm), out var atm) || row.LoadedLocal is not { } local) continue;
            var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
            if (utc > now || row.Notes100 + row.Notes500 + row.Notes1000 == 0 || !have.Add((atm.AtmId, utc, row.Notes100, row.Notes500, row.Notes1000))) continue;
            await _uow.Repo<CashLoading>().AddAsync(new CashLoading
            {
                AtmId = atm.AtmId, AtmName = atm.AtmName, LoadedUtc = utc, Source = "Workbook", CreatedBy = actor, CreatedUtc = now,
                Notes100 = row.Notes100, Notes500 = row.Notes500, Notes1000 = row.Notes1000, Remarks = $"Workbook Current Load row {row.Row}"
            }, ct);
            added++;
        }
        return added;
    }

    public record CurrentLoad(int Row, string Atm, DateTime? LoadedLocal, int Notes100, int Notes500, int Notes1000);

    /// <summary>Rows of the 'Current Load' sheet (A = ATM, C/D/E = notes of 100/500/1000, G = load date). Rows with unreadable notes are left out.</summary>
    public static List<CurrentLoad> ReadCurrentLoads(Stream content)
    {
        using var wb = new XLWorkbook(content);
        var list = new List<CurrentLoad>();
        if (!wb.TryGetWorksheet("Current Load", out var ws)) return list;
        var last = Math.Min(ws.LastRowUsed()?.RowNumber() ?? 1, 20_000);
        for (var r = 2; r <= last; r++)
        {
            var atm = ws.Cell(r, 1).GetFormattedString().Trim();
            if (atm.Length == 0) continue;
            int? Notes(int col)
            {
                var cell = ws.Cell(r, col); var v = cell.HasFormula ? cell.CachedValue : cell.Value;
                return v.IsBlank ? 0 : v.IsNumber && v.GetNumber() is var n && n >= 0 && n <= 100_000 && n == Math.Floor(n) ? (int)n : null;
            }
            var d = ws.Cell(r, 7); var dv = d.HasFormula ? d.CachedValue : d.Value;
            if (Notes(3) is { } a && Notes(4) is { } b && Notes(5) is { } c)
                list.Add(new(r, atm, dv.IsDateTime ? dv.GetDateTime() : null, a, b, c));
        }
        return list;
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
