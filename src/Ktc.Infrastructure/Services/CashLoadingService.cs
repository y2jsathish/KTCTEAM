using System.Globalization;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Models;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.Services;

public static class CashLoadingStore
{
    /// <summary>The newest counting (confirmed, not failed) loading of each ATM.</summary>
    public static async Task<Dictionary<string, CashLoading>> BaselinesAsync(IUnitOfWork uow, CancellationToken ct) =>
        (await uow.Repo<CashLoading>().Query().AsNoTracking().Where(l => l.Status == LoadingStatus.Confirmed && l.Outcome != LoadingOutcome.Failed).ToListAsync(ct))
        .GroupBy(l => l.AtmId).ToDictionary(g => g.Key, g => g.OrderByDescending(l => l.LoadedUtc).ThenByDescending(l => l.Id).First());
}

public class CashLoadingService : ICashLoadingService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly IUnitOfWork _uow; private readonly IAuditService _audit; private readonly IDashboardService _dash; private readonly ICashForecastService _cash; private readonly ForecastingSettings _base;
    public CashLoadingService(IUnitOfWork uow, IAuditService audit, IDashboardService dash, ICashForecastService cash, IOptions<ForecastingSettings> s)
    { _uow = uow; _audit = audit; _dash = dash; _cash = cash; _base = s.Value; }

    private IQueryable<CashLoading> All => _uow.Repo<CashLoading>().Query();

    public async Task<IReadOnlyList<CashLoadingDto>> ListAsync(string? status, int take, CancellationToken ct = default)
    {
        var q = All.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(l => l.Status == status);
        return (await q.OrderByDescending(l => l.LoadedUtc).ThenByDescending(l => l.Id).Take(Math.Clamp(take, 1, 1000)).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<CashLoadingDto> AddAsync(CashLoadingInput input, string actor, CancellationToken ct = default)
    {
        var atm = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).FirstOrDefault(a => a.Id == input.AtmId?.Trim()) ?? throw new OrderRuleException("Choose an ATM from the list.");
        var row = new CashLoading { AtmId = atm.Id, AtmName = atm.Name, Source = "Manual", CreatedBy = actor, CreatedUtc = DateTime.UtcNow };
        Apply(row, input);
        await _uow.Repo<CashLoading>().AddAsync(row, ct); await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashForecast", "Loading recorded", row.AtmId, Describe(row), userOverride: actor);
        return ToDto(row);
    }

    public async Task<CashLoadingDraftResult> FromOrderAsync(int orderId, string actor, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var order = await _uow.Repo<CashPlanOrder>().Query().AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == orderId, ct)
                ?? throw new OrderRuleException("Order not found.");
            // Approved counts too: without a CIT connection the order is sent outside the portal and stays Approved
            if (order.Status is not ("Approved" or "Dispatched" or "Acknowledged" or "Completed")) throw new OrderRuleException($"Loadings can be recorded once an order is approved (this one is {order.Status}).");
            var have = (await All.AsNoTracking().Where(l => l.OrderId == orderId && l.Status != LoadingStatus.Rejected).Select(l => l.AtmId).ToListAsync(ct)).ToHashSet();
            var lines = order.Lines.Where(l => !have.Contains(l.AtmId)).ToList();
            var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
            var clients = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().Client);
            foreach (var line in lines)
            {
                var loads = System.Text.Json.JsonSerializer.Deserialize<List<CashPlanLoad>>(line.LoadsJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) ?? new();
                var swapped = LoadingRules.ReplacesCassettes(line.Comments, SettingsMerge.ForAtm(s, clients.GetValueOrDefault(line.AtmId) ?? "", line.AtmId));
                int Of(int d) => loads.FirstOrDefault(x => x.Denomination == d) is { } x ? LoadingRules.NotesAfter((int)x.CurrentNotes, x.LoadNotes, swapped) : 0;
                await _uow.Repo<CashLoading>().AddAsync(new CashLoading
                {
                    AtmId = line.AtmId, AtmName = line.AtmName, OrderId = orderId, Source = "Order", CreatedBy = actor, CreatedUtc = DateTime.UtcNow,
                    LoadedUtc = line.VisitFromUtc < DateTime.UtcNow ? line.VisitFromUtc : DateTime.UtcNow,
                    Notes100 = Of(100), Notes500 = Of(500), Notes1000 = Of(1000),
                    Remarks = swapped ? "Ordered notes (cassettes replaced): correct to what was loaded" : "Ordered notes added to the cash at planning time: correct to what was loaded"
                }, ct);
            }
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashForecast", "Loadings drafted from order", orderId.ToString(CultureInfo.InvariantCulture), $"{lines.Count} ATM(s)", userOverride: actor);
            return new(lines.Count, have.Count, $"{lines.Count} pending loading(s) added for order {orderId}.");
        }
        finally { Gate.Release(); }
    }

    public async Task<CashLoadingDraftResult> FromKtcAsync(string actor, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var estate = await _cash.GetEstateAsync(null, ct);
            var latest = (await All.AsNoTracking().Where(l => l.Status != LoadingStatus.Rejected || l.Source == "KTC").ToListAsync(ct))
                .GroupBy(l => l.AtmId).ToDictionary(g => g.Key, g => g.Max(l => l.LoadedUtc));
            int added = 0, skipped = 0;
            foreach (var a in estate.Atms)
            {
                // only what KTC's own replenishment record names; counter and snapshot estimates are not evidence of a loading
                if (a.LastReplenishmentUtc is not { } when || !a.Units.Any(u => u.LoadedSource?.StartsWith(Ktc.Application.Logic.CashForecastRules.LoadedFromKtc, StringComparison.Ordinal) == true)) continue;
                if (latest.TryGetValue(a.AtmId, out var last) && when - last <= LoadingRules.SameVisit) { skipped++; continue; }
                int Of(int d) => (int)a.Units.Where(u => u.Denomination == d).Sum(u => u.Loaded ?? 0);
                await _uow.Repo<CashLoading>().AddAsync(new CashLoading
                {
                    AtmId = a.AtmId, AtmName = a.AtmName, Source = "KTC", CreatedBy = "KTC", CreatedUtc = DateTime.UtcNow, LoadedUtc = when,
                    Notes100 = Of(100), Notes500 = Of(500), Notes1000 = Of(1000), Remarks = "From KTC's replenishment record"
                }, ct);
                added++;
            }
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashForecast", "Loadings drafted from KTC", null, $"{added} added by {actor}", userOverride: actor);
            return new(added, skipped, added == 0 ? "KTC reports no newer replenishment record." : $"{added} pending loading(s) added from KTC.");
        }
        finally { Gate.Release(); }
    }

    public async Task<CashLoadingDto> ConfirmAsync(int id, CashLoadingInput? corrected, string actor, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var row = await Pending(id, ct);
            var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
            if (corrected != null)
            {
                var before = (row.Outcome, row.Notes100, row.Notes500, row.Notes1000, Minute(row.LoadedUtc));
                Apply(row, corrected);
                // changed figures are a new entry by this person, so they too need a second person
                if (s.Orders.RequireFourEyes && before != (row.Outcome, row.Notes100, row.Notes500, row.Notes1000, Minute(row.LoadedUtc)))
                {
                    row.Source = "Manual"; row.CreatedBy = actor; row.CreatedUtc = DateTime.UtcNow;
                    await _uow.SaveChangesAsync(ct);
                    await _audit.LogAsync("CashForecast", "Loading corrected", row.AtmId, Describe(row), userOverride: actor);
                    return ToDto(row);
                }
            }
            var typedByActor = row.Source is "Manual" or "Workbook" && Same(row.CreatedBy, actor);
            if (s.Orders.RequireFourEyes && typedByActor) throw new OrderRuleException("A loading must be confirmed by someone other than the person who entered it.");
            Decide(row, LoadingStatus.Confirmed, actor);
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashForecast", "Loading confirmed", row.AtmId, Describe(row), userOverride: actor);
            return ToDto(row);
        }
        finally { Gate.Release(); }
    }

    public async Task<CashLoadingDto> RejectAsync(int id, string actor, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var row = await Pending(id, ct);
            Decide(row, LoadingStatus.Rejected, actor);
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashForecast", "Loading rejected", row.AtmId, Describe(row), userOverride: actor);
            return ToDto(row);
        }
        finally { Gate.Release(); }
    }

    public async Task<CashLoadingDraftResult> ConfirmAllAsync(string source, string actor, CancellationToken ct = default)
    {
        if (source is not ("Workbook" or "KTC")) throw new OrderRuleException("Only workbook or KTC records can be confirmed together.");
        await Gate.WaitAsync(ct);
        try
        {
            var s = await CashPlanSettingsStore.ResolveAsync(_uow, _base, ct);
            var rows = await All.Where(l => l.Status == LoadingStatus.Pending && l.Source == source).ToListAsync(ct);
            var mine = s.Orders.RequireFourEyes && source == "Workbook" ? rows.Count(r => Same(r.CreatedBy, actor)) : 0;
            if (mine > 0) rows = rows.Where(r => !Same(r.CreatedBy, actor)).ToList();
            foreach (var r in rows) { Decide(r, LoadingStatus.Confirmed, actor); _uow.Repo<CashLoading>().Update(r); }
            await _uow.SaveChangesAsync(ct);
            await _audit.LogAsync("CashForecast", "Loadings confirmed together", source, $"{rows.Count} confirmed, {mine} left", userOverride: actor);
            return new(rows.Count, mine, $"{rows.Count} confirmed." + (mine > 0 ? $" {mine} were imported by you, so another person has to confirm them." : ""));
        }
        finally { Gate.Release(); }
    }

    private static long Minute(DateTime t) => t.Ticks / TimeSpan.TicksPerMinute;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private async Task<CashLoading> Pending(int id, CancellationToken ct)
    {
        var row = await All.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new OrderRuleException("Loading not found.");
        if (row.Status != LoadingStatus.Pending) throw new OrderRuleException($"This loading is already {row.Status.ToLowerInvariant()}.");
        _uow.Repo<CashLoading>().Update(row);
        return row;
    }

    private static void Decide(CashLoading row, string status, string actor) { row.Status = status; row.DecidedBy = actor; row.DecidedUtc = DateTime.UtcNow; }

    private static void Apply(CashLoading row, CashLoadingInput i)
    {
        if (i.Outcome is not (LoadingOutcome.Full or LoadingOutcome.Partial or LoadingOutcome.Failed)) throw new OrderRuleException("Outcome must be Full, Partial or Failed.");
        var at = i.LoadedUtc.Kind == DateTimeKind.Local ? i.LoadedUtc.ToUniversalTime() : DateTime.SpecifyKind(i.LoadedUtc, DateTimeKind.Utc);
        if (at > DateTime.UtcNow.AddMinutes(10) || at < DateTime.UtcNow.AddYears(-2)) throw new OrderRuleException("The loading time cannot be in the future or years ago.");
        if (new[] { i.Notes100, i.Notes500, i.Notes1000 }.Any(n => n < 0 || n > 100_000)) throw new OrderRuleException("Notes must be between 0 and 100,000.");
        if (i.Outcome != LoadingOutcome.Failed && i.Notes100 + i.Notes500 + i.Notes1000 == 0) throw new OrderRuleException("Enter the notes in the ATM after loading, or mark the loading Failed.");
        row.LoadedUtc = at; row.Outcome = i.Outcome; row.Notes100 = i.Notes100; row.Notes500 = i.Notes500; row.Notes1000 = i.Notes1000;
        if (i.Remarks != null) row.Remarks = i.Remarks.Length > 500 ? i.Remarks[..500] : i.Remarks.Trim();
    }

    private static string Describe(CashLoading l) => $"{l.Outcome}, 100x{l.Notes100} 500x{l.Notes500} 1000x{l.Notes1000}, {l.LoadedUtc:yyyy-MM-dd HH:mm}Z, {l.Source}";

    private static CashLoadingDto ToDto(CashLoading l) => new(l.Id, l.AtmId, l.AtmName, DateTime.SpecifyKind(l.LoadedUtc, DateTimeKind.Utc), l.Outcome, l.Status, l.Source, l.OrderId,
        l.Notes100, l.Notes500, l.Notes1000, l.Notes100 * 100m + l.Notes500 * 500m + l.Notes1000 * 1000m, l.Remarks, l.CreatedBy, l.CreatedUtc, l.DecidedBy, l.DecidedUtc);
}
