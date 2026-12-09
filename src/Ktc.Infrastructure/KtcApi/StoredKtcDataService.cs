using System.Text.Json;
using Ktc.Application.Abstractions;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.KtcApi;

/// <summary>
/// IKtcDataService that reads KTC answers from the database copy (see <see cref="KtcStore"/>) and only calls KTC when a copy is missing or
/// old. Calls that change state or are not listed here go straight to KTC. Times in the questions are rounded (to 5 or 10 minutes) so that
/// "the last 12 hours" asked a minute apart is the same stored copy; transaction answers are filtered back to the exact period asked.
/// </summary>
public class StoredKtcDataService : IKtcDataService
{
    private readonly KtcDataService _live; private readonly KtcStore _store; private readonly KtcStoreOptions _o; private readonly KtcOptions _ktc; private readonly IHttpContextAccessor _http;

    public StoredKtcDataService(KtcDataService live, KtcStore store, IOptions<KtcStoreOptions> o, IOptions<KtcOptions> ktc, IHttpContextAccessor http)
    { _live = live; _store = store; _o = o.Value; _ktc = ktc.Value; _http = http; }

    private bool Shared => _ktc.UseMock || _ktc.ServiceAccount.Configured;
    private bool UseShared => _o.ShareAcrossUsers && Shared;
    private string Partition => UseShared || KtcTokenScope.IsServiceForced || !(_http.HttpContext?.User.Identity?.IsAuthenticated ?? false) ? "svc" : "u:" + _http.HttpContext!.User.Identity!.Name;
    private int Fresh(string op) => _o.FreshSeconds.TryGetValue(op, out var s) ? s : _o.DefaultFreshSeconds;

    private async Task<T?> Get<T>(string op, object args, CancellationToken ct)
    {
        if (!_o.Enabled) return (T?)(await KtcOps.RunAsync(_live, op, JsonSerializer.Serialize(args, KtcOps.Json), ct)).Value;
        // the shared copy is always read with the service account, whoever asks
        using var forced = UseShared ? KtcTokenScope.ForceService() : null;
        return await _store.GetAsync<T>(Partition, op, JsonSerializer.Serialize(args, KtcOps.Json), Fresh(op), _live, ct);
    }

    static DateTime Floor(DateTime d, int minutes) => new(d.Ticks - d.Ticks % TimeSpan.FromMinutes(minutes).Ticks, d.Kind);
    static DateTime? Floor(DateTime? d, int minutes) => d == null ? null : Floor(d.Value, minutes);

    public async Task<(IReadOnlyList<AtmDto> Atms, List<string> Warnings)> GetAtmsAsync(CancellationToken ct = default)
    { var r = await Get<AtmsResult>("Atms", new { }, ct); return (r?.Atms ?? Array.Empty<AtmDto>(), r?.Warnings ?? new()); }

    public Task<AtmDto?> GetAtmAsync(string id, CancellationToken ct = default) => Get<AtmDto>("Atm", new IdArgs(id), ct);
    public async Task<IReadOnlyList<IncidentDto>> GetIncidentsAsync(bool openOnly, CancellationToken ct = default) => await Get<List<IncidentDto>>("Incidents", new IncidentsArgs(openOnly), ct) ?? new();
    public async Task<IReadOnlyList<IncidentDto>> GetHistoricalIncidentsAsync(DateTime from, DateTime to, string? atmId = null, CancellationToken ct = default) =>
        await Get<List<IncidentDto>>("HistIncidents", new HistArgs(Floor(from, 10), Floor(to, 10), atmId), ct) ?? new();
    public async Task<IReadOnlyList<TicketDto>> SearchTicketsAsync(TicketQuery q, CancellationToken ct = default) =>
        await Get<List<TicketDto>>("Tickets", q with { From = Floor(q.From, 10), To = Floor(q.To, 10) }, ct) ?? new();
    public Task<TicketDto?> GetTicketAsync(string id, CancellationToken ct = default) => Get<TicketDto>("Ticket", new IdArgs(id), ct);
    public Task<TicketDetails?> GetTicketDetailsAsync(string id, CancellationToken ct = default) => Get<TicketDetails>("TicketDetails", new IdArgs(id), ct);

    public async Task<IReadOnlyList<TransactionDto>> SearchTransactionsAsync(TransactionQuery q, CancellationToken ct = default)
    {
        // no start time = a very wide question: ask KTC directly
        if (q.From == null) return await _live.SearchTransactionsAsync(q, ct);
        var live = q.To == null || q.To.Value >= DateTime.UtcNow.AddMinutes(-10);   // "up to now": the copy is as new as its freshness
        var from = Floor(q.From.Value, 5);
        var rows = await Get<List<TransactionDto>>(live ? "Tx" : "TxPast", new TxArgs(q.AtmId, q.Client, q.Region, q.Success, from, live ? null : q.To), ct) ?? new();
        return rows.Where(t => t.TimeUtc >= q.From.Value && (q.To == null || t.TimeUtc <= q.To.Value)).ToList();
    }

    public Task<TransactionDto?> GetTransactionAsync(string id, CancellationToken ct = default) => Get<TransactionDto>("Transaction", new IdArgs(id), ct);
    public Task<AtmGeneral?> GetAtmGeneralAsync(string atmId, CancellationToken ct = default) => Get<AtmGeneral>("AtmGeneral", new IdArgs(atmId), ct);
    public Task<AtmReplenishment?> GetReplenishmentAsync(string atmId, CancellationToken ct = default) => Get<AtmReplenishment>("Replenishment", new IdArgs(atmId), ct);
    public async Task<(IReadOnlyList<CashUnitLevel>? Units, IReadOnlyList<string> Warnings)> GetCashUnitsAsync(string atmId, CancellationToken ct = default)
    { var r = await Get<CashUnitsResult>("CashUnits", new IdArgs(atmId), ct); return (r?.Units, r?.Warnings ?? Array.Empty<string>()); }
    public async Task<IReadOnlyList<KtcLoad>?> GetReplenishmentLoadsAsync(string atmId, int days, CancellationToken ct = default) => await Get<List<KtcLoad>>("ReplLoads", new IdDaysArgs(atmId, days), ct);
    public Task<AtmEjCounters?> GetEjCountersAsync(string atmId, int days, CancellationToken ct = default) => Get<AtmEjCounters>("EjCounters", new IdDaysArgs(atmId, days), ct);
    public Task<TransactionDetails?> GetTransactionDetailsAsync(string id, string? atmId, DateTime? timeUtc, CancellationToken ct = default) => Get<TransactionDetails>("TxDetails", new TxDetailsArgs(id, atmId, timeUtc), ct);
    public async Task<IReadOnlyList<EjEntryDto>> SearchEjAsync(EjQuery q, CancellationToken ct = default) => await Get<List<EjEntryDto>>("SearchEj", q with { From = Floor(q.From, 10), To = Floor(q.To, 10) }, ct) ?? new();
    public async Task<AtmAvailability> GetAvailabilityAsync(string atmId, DateTime from, DateTime to, CancellationToken ct = default) =>
        (await Get<AtmAvailability>("Availability", new AvailArgs(atmId, Floor(from, 10), Floor(to, 10)), ct))!;
    public Task<AtmHardware?> GetHardwareAsync(string atmId, CancellationToken ct = default) => Get<AtmHardware>("Hardware", new IdArgs(atmId), ct);
    public Task<AtmCounters?> GetCountersAsync(string atmId, CancellationToken ct = default) => Get<AtmCounters>("Counters", new IdArgs(atmId), ct);
}
