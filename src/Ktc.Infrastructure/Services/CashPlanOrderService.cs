using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Ktc.Infrastructure.Services;

/// <summary>
/// Stored replenishment orders: generated from the plan (Draft), approved by a second person, dispatched to the CIT company, tracked to Completed.
/// Every step is audited. Orders are recommendations; nothing is dispatched without an explicit approve and dispatch.
/// </summary>
public class CashPlanOrderService : ICashPlanOrderService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly string[] OpenStatuses = { "Draft", "Approved", "Dispatched", "Acknowledged" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string, string[]> Transitions = new()
    {
        ["Draft"] = new[] { "Rejected", "Cancelled" }, ["Approved"] = new[] { "Cancelled" },
        ["Dispatched"] = new[] { "Acknowledged", "Completed", "Cancelled" }, ["Acknowledged"] = new[] { "Completed", "Cancelled" },
    };

    private readonly ICashPlanService _plan; private readonly IUnitOfWork _uow; private readonly IAuditService _audit; private readonly IDispatchGateway _gw;
    private readonly INotificationSender _mail; private readonly IDashboardService? _dash; private readonly ForecastingSettings _base; private readonly PortalClock _clock; private readonly ILogger<CashPlanOrderService> _log;

    public CashPlanOrderService(ICashPlanService plan, IUnitOfWork uow, IAuditService audit, IDispatchGateway gw, INotificationSender mail, IOptions<ForecastingSettings> s, PortalClock clock, ILogger<CashPlanOrderService> log, IDashboardService? dash = null)
    { _plan = plan; _uow = uow; _audit = audit; _gw = gw; _mail = mail; _base = s.Value; _clock = clock; _log = log; _dash = dash; }

    // ---------- generate ----------
    public async Task<GenerateOrderResult> GenerateAsync(string slot, string actor, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
            var plan = await _plan.GetPlanAsync(ct);
            var open = await _uow.Repo<CashPlanOrderLine>().Query().AsNoTracking()
                .Where(l => _uow.Repo<CashPlanOrder>().Query().Any(o => o.Id == l.OrderId && OpenStatuses.Contains(o.Status))).ToListAsync(ct);
            var openBy = open.GroupBy(l => l.AtmId).ToDictionary(g => g.Key, g => g.Min(l => l.Priority));   // "P1" sorts before "P2"
            var chosen = new List<CashPlanVisit>(); int skipped = 0, escalated = 0;
            foreach (var v in plan.Visits)
            {
                if (openBy.TryGetValue(v.AtmId, out var ex))
                {
                    if (string.CompareOrdinal(v.Priority, ex) < 0) escalated++; else { skipped++; continue; }
                }
                chosen.Add(v);
            }
            if (chosen.Count == 0) return new(null, skipped, 0, skipped > 0 ? $"No new visits: {skipped} ATM(s) already have an open order." : "No ATM needs a visit now.");
            var order = new CashPlanOrder { OrderDay = _clock.ToLocal(DateTime.UtcNow).Date, Slot = slot, CreatedBy = actor, CreatedUtc = DateTime.UtcNow, Status = "Draft" };
            foreach (var v in chosen) order.Lines.Add(new CashPlanOrderLine
            {
                AtmId = v.AtmId, AtmName = v.AtmName, Region = v.Region, City = v.City, Location = v.Location, Branch = v.Branch, CurrentPct = v.CurrentPct, ForecastPct = v.ForecastPct, Priority = v.Priority, Risk = v.Risk,
                ExpectedCashoutUtc = v.ExpectedCashoutUtc, VisitFromUtc = v.VisitFromUtc, VisitToUtc = v.VisitToUtc, LoadsJson = JsonSerializer.Serialize(v.Loads, Json),
                TotalNotes = v.TotalNotes, TotalAmount = v.TotalAmount, Confidence = v.Confidence, SameSiteAddOn = v.SameSiteAddOn, ManualOverride = v.Manual, TripNo = v.TripNo,
                Comments = string.Join(" ", v.Comments).Length > 2000 ? string.Join(" ", v.Comments)[..2000] : string.Join(" ", v.Comments)
            });
            await _uow.Repo<CashPlanOrder>().AddAsync(order, ct);
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashPlan", "Order generated", order.Id.ToString(), $"slot {slot}, {order.Lines.Count} ATMs, AED {order.Lines.Sum(l => l.TotalAmount):N0}", userOverride: actor);
            if (s.Orders.EmailOnCreate) await TryEmailAsync(order, s, ct);
            return new(ToDto(order, true), skipped, escalated, $"Order {order.Id} created with {order.Lines.Count} ATM(s).");
        }
        finally { Gate.Release(); }
    }

    private async Task TryEmailAsync(CashPlanOrder o, ForecastingSettings s, CancellationToken ct)
    {
        try
        {
            var (xlsx, name, mime) = BuildExcel(ToDto(o, true)!);
            var body = $"<h3>Replenishment order {o.Id}: {o.OrderDay:yyyy-MM-dd} {WebUtility.HtmlEncode(o.Slot)}</h3><p>{o.Lines.Count} ATMs, AED {o.Lines.Sum(l => l.TotalAmount):N0}. Status: {o.Status}. This is a recommendation and needs approval before dispatch.</p>"
                + "<table border='1' cellpadding='4'><tr><th>ATM</th><th>Region</th><th>Location</th><th>Priority</th><th>Cash %</th><th>Forecast %</th><th>Load (AED)</th><th>Visit from</th></tr>"
                + string.Concat(o.Lines.OrderBy(l => l.Priority).Take(60).Select(l => $"<tr><td>{WebUtility.HtmlEncode(l.AtmName)}</td><td>{WebUtility.HtmlEncode(l.Region)}</td><td>{WebUtility.HtmlEncode(l.Location)}</td><td>{l.Priority}</td><td>{l.CurrentPct:0}</td><td>{l.ForecastPct:0}</td><td>{l.TotalAmount:N0}</td><td>{_clock.ToLocal(l.VisitFromUtc):dd MMM HH:mm}</td></tr>"))
                + "</table>";
            await _mail.SendEmailAsync(s.Orders.Recipients.Count > 0 ? s.Orders.Recipients : Array.Empty<string>(), $"ATM replenishment order {o.Id} ({o.Slot})", body, (name, xlsx, mime), ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Order {Id} created, e-mail not sent", o.Id); }
    }

    // ---------- read ----------
    public async Task<IReadOnlyList<CashPlanOrderDto>> ListAsync(string? status, int take, CancellationToken ct = default)
    {
        var q = _uow.Repo<CashPlanOrder>().Query().AsNoTracking().Include(o => o.Lines).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(o => o.Status == status);
        var rows = await q.OrderByDescending(o => o.CreatedUtc).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return rows.Select(o => ToDto(o, false)!).ToList();
    }

    public async Task<CashPlanOrderDto?> GetAsync(int id, CancellationToken ct = default)
    {
        var o = await _uow.Repo<CashPlanOrder>().Query().AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct);
        return o == null ? null : ToDto(o, true);
    }

    private static CashPlanOrderDto? ToDto(CashPlanOrder o, bool detail) => new(o.Id, o.OrderDay, o.Slot, o.Status, o.CreatedUtc, o.CreatedBy, o.ApprovedBy, o.ApprovedUtc, o.DispatchReference, o.Lines.Count, o.Lines.Sum(l => l.TotalAmount),
        detail ? o.Lines.OrderBy(l => l.Priority).ThenBy(l => l.VisitFromUtc).Select(l => new CashPlanOrderLineDto(l.Id, l.AtmId, l.AtmName, l.Region, l.City, l.Location, l.Branch, l.CurrentPct, l.ForecastPct, l.Priority, l.Risk, l.ExpectedCashoutUtc, l.VisitFromUtc, l.VisitToUtc,
            JsonSerializer.Deserialize<List<CashPlanLoad>>(l.LoadsJson, Json) ?? new(), l.TotalNotes, l.TotalAmount, l.Confidence, l.SameSiteAddOn, l.ManualOverride, l.TripNo, l.Comments)).ToList() : null);

    // ---------- workflow ----------
    private async Task<CashPlanOrder> Load(int id, CancellationToken ct) =>
        await _uow.Repo<CashPlanOrder>().Query().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new OrderRuleException("Order not found.");

    public async Task<CashPlanOrderDto> ApproveAsync(int id, string actor, bool isAdmin, CancellationToken ct = default)
    {
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var o = await Load(id, ct);
        if (o.Status != "Draft") throw new OrderRuleException($"Only a Draft order can be approved (this one is {o.Status}).");
        if (s.Orders.RequireFourEyes && o.CreatedBy != "system" && string.Equals(o.CreatedBy, actor, StringComparison.OrdinalIgnoreCase))
            throw new OrderRuleException("An order must be approved by someone other than the person who generated it.");
        o.Status = "Approved"; o.ApprovedBy = actor; o.ApprovedUtc = DateTime.UtcNow;
        await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashPlan", "Order approved", id.ToString(), null, userOverride: actor);
        return ToDto(o, true)!;
    }

    public async Task<DispatchResult> DispatchAsync(int id, string actor, CancellationToken ct = default)
    {
        var o = await Load(id, ct);
        if (o.Status != "Approved") throw new OrderRuleException("The order must be Approved before it is dispatched.");
        var dto = ToDto(o, true)!;
        var res = await _gw.SubmitAsync(dto, o.Lines.ToDictionary(l => l.AtmId, l => l.AtmName), ct);
        if (res.Accepted) { o.Status = "Dispatched"; o.DispatchReference = res.Reference; await _uow.SaveChangesAsync(ct); }
        await _audit.LogAsync("CashPlan", res.Accepted ? "Order dispatched" : "Dispatch failed", id.ToString(), res.Accepted ? res.Reference : res.Error, res.Accepted, actor);
        return res;
    }

    public async Task<CashPlanOrderDto> SetStatusAsync(int id, string status, string actor, CancellationToken ct = default)
    {
        var o = await Load(id, ct);
        if (!Transitions.TryGetValue(o.Status, out var ok) || !ok.Contains(status)) throw new OrderRuleException($"An order cannot go from {o.Status} to {status}.");
        if (status == "Cancelled" && o.DispatchReference != null) await _gw.CancelAsync(o.DispatchReference, ct);
        o.Status = status; await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashPlan", "Order " + status.ToLowerInvariant(), id.ToString(), null, userOverride: actor);
        return ToDto(o, true)!;
    }

    // ---------- export ----------
    public async Task<(byte[] Data, string FileName, string Mime)> ExportAsync(int id, string format, CancellationToken ct = default)
    {
        var dto = await GetAsync(id, ct) ?? throw new OrderRuleException("Order not found.");
        return format.ToLowerInvariant() switch { "xlsx" => BuildExcel(dto), "pdf" => BuildPdf(dto), "brinks" => await BuildBrinksAsync(dto, ct), _ => throw new OrderRuleException("Format must be xlsx, pdf or brinks.") };
    }

    private async Task<(byte[], string, string)> BuildBrinksAsync(CashPlanOrderDto o, CancellationToken ct)
    {
        if (o.Status is "Draft" or "Rejected" or "Cancelled") throw new OrderRuleException($"The Brinks request is made from an approved order (this one is {o.Status}).");
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        var atms = _dash == null ? Array.Empty<Ktc.Application.Models.AtmDto>() : await _dash.GetAtmsAsync(new Ktc.Application.Models.AtmFilter(), ct);
        var clients = atms.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().Client);
        var profiles = await CashWorkbookStore.LoadAsync(_uow, ct);
        var lines = (o.Detail ?? new List<CashPlanOrderLineDto>()).Select(l =>
        {
            var p = profiles.GetValueOrDefault(l.AtmId);
            var hour = _clock.ToLocal(l.VisitFromUtc).Hour;
            var slot = s.Workbook.DeliverySlots.FirstOrDefault(x => x.Hour == hour)?.Name ?? $"{hour} o'clock Replenishment";
            int Of(int d) => l.Loads.FirstOrDefault(x => x.Denomination == d)?.LoadNotes ?? 0;
            var client = clients.GetValueOrDefault(l.AtmId);
            return new BrinksLine(string.IsNullOrWhiteSpace(client) ? "Unknown client" : client, l.AtmName, p?.Location ?? l.Location, p?.Emirate ?? l.City,
                Of(1000), Of(500), Of(100), l.CurrentPct, slot, p?.IsTg == true, BrinksRequest.Why(l.Comments), BrinksRequest.Days(l.Comments));
        }).ToList();
        // the order date is the day the cash is delivered
        var date = o.Detail is { Count: > 0 } d ? _clock.ToLocal(d.Min(x => x.VisitFromUtc)).Date : o.OrderDay;
        return (BrinksRequest.Build(date, lines), $"brinks-request-{o.Id}-{date:yyyyMMdd}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static readonly string[] Heads = { "ATM ID", "ATM", "Region", "City", "Location", "Branch", "Current %", "Forecast %", "AED100 now", "AED100 load", "AED500 now", "AED500 load", "AED1000 now", "AED1000 load", "Notes", "Amount (AED)", "Visit from (UTC)", "Visit to (UTC)", "Priority", "Trip", "Comments" };
    private static IEnumerable<object[]> Rows(CashPlanOrderDto o) => (o.Detail ?? new List<CashPlanOrderLineDto>()).Select(l =>
    {
        long Now(int d) => l.Loads.FirstOrDefault(x => x.Denomination == d)?.CurrentNotes ?? 0; int Ld(int d) => l.Loads.FirstOrDefault(x => x.Denomination == d)?.LoadNotes ?? 0;
        return new object[] { l.AtmId, l.AtmName, l.Region, l.City, l.Location, l.Branch, l.CurrentPct, l.ForecastPct, Now(100), Ld(100), Now(500), Ld(500), Now(1000), Ld(1000), l.TotalNotes, l.TotalAmount, l.VisitFromUtc.ToString("yyyy-MM-dd HH:mm"), l.VisitToUtc.ToString("yyyy-MM-dd HH:mm"), l.Priority, l.TripNo, l.Comments };
    });

    private static (byte[], string, string) BuildExcel(CashPlanOrderDto o)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Order");
        ws.Cell(1, 1).Value = $"Replenishment order {o.Id}: {o.OrderDay:yyyy-MM-dd} {o.Slot} ({o.Status})"; ws.Cell(1, 1).Style.Font.Bold = true;
        for (int c = 0; c < Heads.Length; c++) { var cell = ws.Cell(3, c + 1); cell.Value = Heads[c]; cell.Style.Font.Bold = true; cell.Style.Fill.BackgroundColor = XLColor.LightGray; }
        int r = 4; foreach (var row in Rows(o)) { for (int c = 0; c < row.Length; c++) ws.Cell(r, c + 1).Value = XLCellValue.FromObject(row[c]); r++; }
        ws.Cell(r + 1, 14).Value = "TOTAL"; ws.Cell(r + 1, 15).Value = (o.Detail ?? new List<CashPlanOrderLineDto>()).Sum(l => l.TotalNotes); ws.Cell(r + 1, 16).Value = o.TotalAmount;
        ws.Columns().AdjustToContents(); ws.SheetView.FreezeRows(3);
        using var ms = new MemoryStream(); wb.SaveAs(ms);
        return (ms.ToArray(), $"order-{o.Id}-{o.OrderDay:yyyyMMdd}.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static (byte[], string, string) BuildPdf(CashPlanOrderDto o)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var rows = Rows(o).ToList(); int[] idx = { 1, 2, 4, 6, 7, 9, 11, 13, 15, 16, 18, 19 };
        var bytes = Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape()); p.Margin(20); p.DefaultTextStyle(t => t.FontSize(8));
            p.Header().Text($"ATM replenishment order {o.Id}  |  {o.OrderDay:yyyy-MM-dd} {o.Slot}  |  {o.Lines} ATMs  |  AED {o.TotalAmount:N0}  |  {o.Status}").Bold().FontSize(11);
            p.Content().PaddingTop(8).Table(t =>
            {
                t.ColumnsDefinition(c => { foreach (var _ in idx) c.RelativeColumn(); });
                foreach (var i in idx) t.Cell().Background(Colors.Grey.Lighten2).Padding(2).Text(Heads[i]).Bold();
                foreach (var row in rows) foreach (var i in idx) t.Cell().BorderBottom(0.5f).Padding(2).Text(row[i]?.ToString() ?? "");
            });
            p.Footer().AlignRight().Text(x => { x.Span("Page "); x.CurrentPageNumber(); });
        })).GeneratePdf();
        return (bytes, $"order-{o.Id}-{o.OrderDay:yyyyMMdd}.pdf", "application/pdf");
    }

    // ---------- overrides ----------
    public async Task<IReadOnlyList<CashPlanOverrideDto>> ListOverridesAsync(CancellationToken ct = default) =>
        (await _uow.Repo<CashPlanOverride>().Query().AsNoTracking().Where(o => o.Active && o.ValidUntilUtc > DateTime.UtcNow).OrderByDescending(o => o.CreatedUtc).ToListAsync(ct))
        .Select(o => new CashPlanOverrideDto(o.Id, o.AtmId, o.Type, o.PayloadJson, o.Reason, o.CreatedBy, o.CreatedUtc, o.ValidUntilUtc)).ToList();

    public async Task<CashPlanOverrideDto> AddOverrideAsync(string atmId, string type, string payloadJson, string reason, int validHours, string actor, CancellationToken ct = default)
    {
        var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new OrderRuleException("A reason is required for a manual override.");
        if (string.IsNullOrWhiteSpace(atmId)) throw new OrderRuleException("Choose an ATM.");
        if (!Enum.TryParse<OverrideType>(type, out var t)) throw new OrderRuleException("Unknown override type.");
        payloadJson = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson;
        try
        {
            using var d = JsonDocument.Parse(payloadJson);
            if (t == OverrideType.SetLoad) _ = d.RootElement.EnumerateObject().ToDictionary(p => int.Parse(p.Name), p => p.Value.GetInt32());
            if (t == OverrideType.SetVisitTime) _ = d.RootElement.GetProperty("visitUtc").GetDateTime();
            if (t == OverrideType.SetPriority) _ = Enum.Parse<Priority>(d.RootElement.GetProperty("priority").GetString()!);
        }
        catch { throw new OrderRuleException("The payload does not match the override type (SetLoad {\"100\":2000}, SetVisitTime {\"visitUtc\":\"...\"}, SetPriority {\"priority\":\"P1\"})."); }
        var o = new CashPlanOverride { AtmId = atmId.Trim(), Type = type, PayloadJson = payloadJson, Reason = reason.Trim(), CreatedBy = actor, ValidUntilUtc = DateTime.UtcNow.AddHours(Math.Clamp(validHours, 1, s.Orders.OverrideMaxDays * 24)) };
        await _uow.Repo<CashPlanOverride>().AddAsync(o, ct); await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashPlan", "Override added", o.AtmId, $"{type}: {o.Reason}", userOverride: actor);
        return new(o.Id, o.AtmId, o.Type, o.PayloadJson, o.Reason, o.CreatedBy, o.CreatedUtc, o.ValidUntilUtc);
    }

    public async Task RevokeOverrideAsync(int id, string actor, CancellationToken ct = default)
    {
        var o = await _uow.Repo<CashPlanOverride>().GetAsync(id, ct) ?? throw new OrderRuleException("Override not found.");
        o.Active = false; await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashPlan", "Override revoked", o.AtmId, o.Type, userOverride: actor);
    }

    // ---------- settings ----------
    public async Task<string> GetSettingsJsonAsync(CancellationToken ct = default) => SettingsMerge.ToJson(await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct));

    public async Task<ForecastingSettings> SaveSettingsAsync(string json, string actor, CancellationToken ct = default)
    {
        ForecastingSettings merged;
        try { merged = SettingsMerge.Resolve(SettingsMerge.ToJson(_base), json); } catch (Exception e) { throw new OrderRuleException("Invalid settings JSON: " + e.Message); }
        void Req(bool ok, string m) { if (!ok) throw new OrderRuleException(m); }
        Req(merged.CoverageDays is >= 1 and <= 14, "CoverageDays must be 1 to 14");
        Req(merged.ProjectedRemainingTriggerPct is >= 0 and <= 100 && merged.CurrentFillTriggerPct is >= 0 and <= 100 && merged.TargetUtilizationPct is > 0 and <= 100 && merged.SameSiteTriggerPct is >= 0 and <= 100, "Percent settings must be within 0 to 100");
        Req(merged.TargetUtilizationPct <= merged.MaxFillPct, "TargetUtilizationPct must not exceed MaxFillPct");
        Req(merged.ServiceLevel is > 0.5 and < 0.9999, "ServiceLevel must be between 0.5 and 0.9999");
        Req(merged.Denominations.All(d => d.Value > 0 && d.MinLoadNotes >= 0 && d.MaxLoadNotes >= d.MinLoadNotes), "Denomination min/max load invalid");
        Req(merged.PriorityHours.Count == 4 && merged.PriorityHours.Zip(merged.PriorityHours.Skip(1), (a, b) => a < b).All(x => x), "PriorityHours needs 4 ascending values");
        Req(merged.PlanningSlotsLocal.All(x => TimeOnly.TryParse(x, out _)), "PlanningSlotsLocal must be HH:mm");
        Req(merged.OperatingStartHour < merged.OperatingEndHour, "Operating hours invalid");
        Req(merged.OrderRule is OrderRules.Planner or OrderRules.Workbook, "OrderRule must be Planner or Workbook");
        Req(merged.FillBasis is null or "" or FillBases.LastConfirmedLoad or FillBases.CassetteCapacity, "FillBasis must be LastLoad or Capacity");
        foreach (var (who, o) in merged.Clients.Concat(merged.Atms))
        {
            ForecastingSettings one;
            try { one = SettingsMerge.Resolve(SettingsMerge.ToJson(merged), o.ToJsonString()); } catch (Exception e) { throw new OrderRuleException($"Invalid settings for {who}: {e.Message}"); }
            Req(one.OrderRule is OrderRules.Planner or OrderRules.Workbook, $"{who}: OrderRule must be Planner or Workbook");
            Req(one.FillBasis is null or "" or FillBases.LastConfirmedLoad or FillBases.CassetteCapacity, $"{who}: FillBasis must be LastLoad or Capacity");
            Req(one.CoverageDays is >= 1 and <= 14 && one.TargetUtilizationPct is > 0 and <= 100 && one.CurrentFillTriggerPct is >= 0 and <= 100 && one.ProjectedRemainingTriggerPct is >= 0 and <= 100, $"{who}: cover days or a percent is out of range");
        }
        var repo = _uow.Repo<CashPlanSetting>();
        var row = await repo.Query().FirstOrDefaultAsync(x => x.Key == CashPlanSettingsStore.Key, ct);
        if (row == null) { row = new CashPlanSetting(); await repo.AddAsync(row, ct); }
        row.Json = json; row.UpdatedBy = actor; row.UpdatedUtc = DateTime.UtcNow;
        await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashPlan", "Settings updated", null, json.Length > 900 ? json[..900] : json, userOverride: actor);
        return merged;
    }
}
