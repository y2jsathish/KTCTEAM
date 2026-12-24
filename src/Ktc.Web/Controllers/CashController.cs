using Ktc.Application.Abstractions;
using Ktc.Application.Models;
using Ktc.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ktc.Web.Controllers;

/// <summary>Cash Forecasting menu (phase 1): cash position, run-out estimates, suggested replenishment and reconciliation. Results are estimates.</summary>
public class CashController : Controller
{
    private readonly Ktc.Application.CashPlan.ICashPlanService _plan; private readonly Ktc.Application.CashPlan.ICashPlanOrderService _orders;
    private readonly ICashForecastService _cash; private readonly IAuditService _audit; private readonly ILogger<CashController> _log;
    public CashController(ICashForecastService cash, Ktc.Application.CashPlan.ICashPlanService plan, Ktc.Application.CashPlan.ICashPlanOrderService orders, IAuditService audit, ILogger<CashController> log) { _plan = plan; _orders = orders; _cash = cash; _audit = audit; _log = log; }

    [Audit("CashView", "Cash forecasting")]
    public IActionResult Index() => View();

    [Audit("CashView", "Cash replenishment plan")]
    public IActionResult Plan() => View();

    [Audit("CashView", "Cash forecast of one ATM")]
    public IActionResult Atm(string id) { ViewBag.AtmId = id; return View(); }

    [Authorize(Policy = Policies.Admin)]
    public IActionResult Import() => View();

    /// <summary>Checks (commit = false) or imports the cash workbook's per-ATM usage rates and note limits.</summary>
    [HttpPost("/data/cash/workbook"), Authorize(Policy = Policies.Admin), RequestSizeLimit(12_000_000)]
    public async Task<IActionResult> Workbook(IFormFile? file, bool commit, [FromServices] ICashWorkbookImportService import, CancellationToken ct)
    {
        if (file == null || file.Length == 0) return BadRequest(new { error = "Choose the workbook (.xlsx or .xlsm)." });
        if (Path.GetExtension(file.FileName).ToLowerInvariant() is not (".xlsx" or ".xlsm")) return BadRequest(new { error = "Upload the workbook as .xlsx or .xlsm." });
        await using var s = file.OpenReadStream();
        return await Run(async () => Ok(await import.ImportAsync(s, Path.GetFileName(file.FileName), commit, Actor, ct)));
    }

    [Authorize(Policy = Policies.Admin)]
    public IActionResult AtmSettings() => View();

    [HttpGet("/data/cash/atm-settings"), Authorize(Policy = Policies.Admin)]
    public Task<IActionResult> AtmSettingsList([FromServices] ICashAtmSettingsService settings, CancellationToken ct) => Run(async () => Ok(await settings.ListAsync(ct)));

    [HttpPost("/data/cash/atm-settings/{id}"), Authorize(Policy = Policies.Admin)]
    public Task<IActionResult> AtmSettingsSave(string id, [FromBody] Ktc.Application.Models.CashAtmSettingsInput? input, [FromServices] ICashAtmSettingsService settings, CancellationToken ct) =>
        input == null ? Task.FromResult<IActionResult>(BadRequest(new { error = "Invalid request body." }))
                      : Run(async () => { await settings.SaveAsync(id, input, Actor, ct); return Ok(new { saved = true }); });

    [Audit("CashView", "Cash forecast views")]
    public IActionResult Forecasts() => View();

    [Audit("CashView", "Cash forecast accuracy")]
    public IActionResult Accuracy() => View();

    [Audit("CashView", "Cash exceptions")]
    public IActionResult Exceptions() => View();

    [HttpGet("/data/cash/views/forecast")]
    public async Task<IActionResult> ViewForecast([FromServices] Ktc.Application.CashPlan.ICashViewsService views, CancellationToken ct) => Ok(await views.GetForecastAsync(ct));

    [HttpGet("/data/cash/views/accuracy")]
    public async Task<IActionResult> ViewAccuracy([FromServices] Ktc.Application.CashPlan.ICashViewsService views, CancellationToken ct) => Ok(await views.GetAccuracyAsync(ct));

    [HttpGet("/data/cash/views/exceptions")]
    public async Task<IActionResult> ViewExceptions([FromServices] Ktc.Application.CashPlan.ICashViewsService views, CancellationToken ct) => Ok(await views.GetExceptionsAsync(ct));

    [Authorize(Policy = Policies.Operator), Audit("CashView", "Cash loadings")]
    public IActionResult Loadings() => View();

    // ---- physical loadings: recorded as pending, counted only once confirmed ----
    [HttpGet("/data/cash/loadings"), Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> LoadingList(string? status, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, int take = 300, CancellationToken ct = default) => Ok(await loadings.ListAsync(status, take, ct));

    [HttpPost("/data/cash/loadings"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> AddLoading([FromBody] Ktc.Application.CashPlan.CashLoadingInput r, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.AddAsync(r, Actor, ct)));

    public record ConfirmReq(Ktc.Application.CashPlan.CashLoadingInput? Corrected);
    [HttpPost("/data/cash/loadings/{id:int}/confirm"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> ConfirmLoading(int id, [FromBody] ConfirmReq? r, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.ConfirmAsync(id, r?.Corrected, Actor, ct)));

    [HttpPost("/data/cash/loadings/{id:int}/reject"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> RejectLoading(int id, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.RejectAsync(id, Actor, ct)));

    [HttpPost("/data/cash/loadings/confirm-all"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> ConfirmAllLoadings(string source, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.ConfirmAllAsync(source, Actor, ct)));

    [HttpPost("/data/cash/loadings/from-ktc"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> LoadingsFromKtc([FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.FromKtcAsync(Actor, ct)));

    [HttpPost("/data/cash/loadings/from-order/{id:int}"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> LoadingsFromOrder(int id, [FromServices] Ktc.Application.CashPlan.ICashLoadingService loadings, CancellationToken ct) => Run(async () => Ok(await loadings.FromOrderAsync(id, Actor, ct)));

    /// <summary>The latest stored estate forecast (computed on first use). lowPct = low-cash threshold, % of cassette capacity (empty = configured).</summary>
    [HttpGet("/data/cash/forecast")]
    public async Task<IActionResult> Forecast(double? lowPct, CancellationToken ct)
        => Bad(lowPct) is { } e ? BadRequest(new { error = e }) : Ok(await _cash.GetEstateAsync(lowPct, ct));

    private static string? Bad(double? lowPct) => lowPct is { } p && (!double.IsFinite(p) || p < 0 || p > 100) ? "The low-cash threshold must be a percent from 0 to 100." : null;

    /// <summary>Which ATMs the running recalculation has loaded so far (polled by the page).</summary>
    [HttpGet("/data/cash/recalculate/progress")]
    public IActionResult Progress() => Ok(CashLoadProgress.Get());

    /// <summary>Recalculates the estate now (reads every ATM's cash units; takes a while on a large estate).</summary>
    [HttpPost("/data/cash/recalculate"), Authorize(Policy = Policies.Operator)]
    public async Task<IActionResult> Recalculate(double? lowPct, CancellationToken ct)
    {
        if (Bad(lowPct) is { } e) return BadRequest(new { error = e });
        // not tied to the request: leaving the page must not cancel the KTC reads half way
        var f = await _cash.RunAsync("by " + (User.Identity?.Name ?? "user"), CancellationToken.None);
        // keeping the history must not fail the recalculation that was asked for
        try { await HttpContext.RequestServices.GetRequiredService<Ktc.Application.CashPlan.ICashViewsService>().RecordForecastAsync(CancellationToken.None); }
        catch (Exception ex) { _log.LogWarning(ex, "Could not record the forecast history"); }
        await _audit.LogAsync("CashForecast", "Recalculate", null, $"{f.Atms.Count} ATMs");
        return Ok(await _cash.GetEstateAsync(lowPct, ct));
    }

    /// <summary>One ATM, live: forecast, reconciliation XFS / EJ / application counters, daily cash and snapshots.</summary>
    [HttpGet("/data/cash/atm/{id}")]
    public async Task<IActionResult> AtmData(string id, double? lowPct, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id)) return BadRequest(new { error = "Select an ATM." });
        if (Bad(lowPct) is { } e) return BadRequest(new { error = e });
        var d = await _cash.GetAtmAsync(id.Trim(), lowPct, ct);
        return d == null ? NotFound(new { error = $"No ATM matches \"{id.Trim()}\"." }) : Ok(d);
    }

    /// <summary>Actual cash withdrawn / deposited per day across the estate (stored history).</summary>
    [HttpGet("/data/cash/daily")]
    public async Task<IActionResult> Daily(int days = 14, CancellationToken ct = default) => Ok(await _cash.GetDailyAsync(days, ct));

    /// <summary>Recommended replenishment plan (estimate, draft only): visits with load per denomination, priority P1-P4, visit window and trips.</summary>
    [HttpGet("/data/cash/plan")]
    public async Task<IActionResult> Plan(CancellationToken ct) => Ok(await _plan.GetPlanAsync(ct));

    // ---- replenishment orders, overrides, settings ----
    private string Actor => User.Identity?.Name ?? "user";
    private async Task<IActionResult> Run(Func<Task<IActionResult>> f)
    { try { return await f(); } catch (Ktc.Application.CashPlan.OrderRuleException e) { return BadRequest(new { error = e.Message }); } }

    [HttpGet("/data/cash/orders")]
    public async Task<IActionResult> Orders(string? status, int take = 50, CancellationToken ct = default) => Ok(await _orders.ListAsync(status, take, ct));

    [HttpGet("/data/cash/orders/{id:int}")]
    public async Task<IActionResult> Order(int id, CancellationToken ct = default) => await _orders.GetAsync(id, ct) is { } o ? Ok(o) : NotFound();

    public record GenerateReq(string? Slot);
    [HttpPost("/data/cash/orders/generate"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> Generate([FromBody] GenerateReq? r, CancellationToken ct) => Run(async () => Ok(await _orders.GenerateAsync(string.IsNullOrWhiteSpace(r?.Slot) ? "Manual" : r!.Slot!, Actor, ct)));

    [HttpPost("/data/cash/orders/{id:int}/approve"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> Approve(int id, CancellationToken ct) => Run(async () => Ok(await _orders.ApproveAsync(id, Actor, User.IsInRole("Admin"), ct)));

    [HttpPost("/data/cash/orders/{id:int}/dispatch"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> Dispatch(int id, CancellationToken ct) => Run(async () => { var r = await _orders.DispatchAsync(id, Actor, ct); return r.Accepted ? Ok(r) : BadRequest(new { error = r.Error }); });

    public record StatusReq(string Status);
    [HttpPost("/data/cash/orders/{id:int}/status"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> SetStatus(int id, [FromBody] StatusReq r, CancellationToken ct) => Run(async () => Ok(await _orders.SetStatusAsync(id, r.Status, Actor, ct)));

    [HttpGet("/data/cash/orders/{id:int}/export")]
    public Task<IActionResult> Export(int id, string format = "xlsx", CancellationToken ct = default) => Run(async () => { var f = await _orders.ExportAsync(id, format, ct); return File(f.Data, f.Mime, f.FileName); });

    [HttpGet("/data/cash/overrides")]
    public async Task<IActionResult> Overrides(CancellationToken ct) => Ok(await _orders.ListOverridesAsync(ct));

    public record OverrideReq(string AtmId, string Type, string? PayloadJson, string Reason, int ValidHours);
    [HttpPost("/data/cash/overrides"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> AddOverride([FromBody] OverrideReq r, CancellationToken ct) => Run(async () => Ok(await _orders.AddOverrideAsync(r.AtmId, r.Type, r.PayloadJson ?? "{}", r.Reason, r.ValidHours <= 0 ? 24 : r.ValidHours, Actor, ct)));

    [HttpDelete("/data/cash/overrides/{id:int}"), Authorize(Policy = Policies.Operator)]
    public Task<IActionResult> RevokeOverride(int id, CancellationToken ct) => Run(async () => { await _orders.RevokeOverrideAsync(id, Actor, ct); return Ok(); });

    [HttpGet("/data/cash/plan-settings"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> PlanSettings(CancellationToken ct) => Content(await _orders.GetSettingsJsonAsync(ct), "application/json");

    public record SettingsReq(string Json);
    [HttpPut("/data/cash/plan-settings"), Authorize(Policy = Policies.Admin)]
    public Task<IActionResult> SavePlanSettings([FromBody] SettingsReq r, CancellationToken ct) => Run(async () => { await _orders.SaveSettingsAsync(r.Json, Actor, ct); return Ok(new { saved = true }); });
}
