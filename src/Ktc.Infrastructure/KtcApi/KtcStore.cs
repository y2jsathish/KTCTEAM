using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ktc.Application.Abstractions;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Ktc.Domain.Entities;
using Ktc.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.KtcApi;

/// <summary>Makes the next KTC reads on this async flow go to KTC (and update the stored copy) instead of using a stored copy. For "recalculate now" and refresh jobs.</summary>
public static class KtcStoreBypass
{
    private static readonly AsyncLocal<bool> On = new();
    public static bool Active => On.Value;
    public static IDisposable Begin() { On.Value = true; return new Reset(); }
    private sealed class Reset : IDisposable { public void Dispose() => On.Value = false; }
}

public record AtmsResult(IReadOnlyList<AtmDto> Atms, List<string> Warnings);
public record CashUnitsResult(IReadOnlyList<CashUnitLevel>? Units, IReadOnlyList<string> Warnings);
public record IdArgs(string Id);
public record IncidentsArgs(bool OpenOnly);
public record HistArgs(DateTime From, DateTime To, string? AtmId);
public record TxArgs(string? AtmId, string? Client, string? Region, bool? Success, DateTime From, DateTime? To);
public record IdDaysArgs(string Id, int Days);
public record TxDetailsArgs(string Id, string? AtmId, DateTime? TimeUtc);
public record AvailArgs(string Id, DateTime From, DateTime To);

/// <summary>One place that knows every stored KTC call: runs it against the real service, and says whether the answer is worth keeping.</summary>
public static class KtcOps
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static T A<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;

    public static async Task<(object? Value, bool Keep)> RunAsync(IKtcDataService s, string op, string args, CancellationToken ct)
    {
        switch (op)
        {
            case "Atms": { var r = await s.GetAtmsAsync(ct); return (new AtmsResult(r.Atms, r.Warnings), r.Atms.Count > 0); }
            case "Atm": { var v = await s.GetAtmAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "Incidents": { var v = await s.GetIncidentsAsync(A<IncidentsArgs>(args).OpenOnly, ct); return (v, v.Count > 0); }
            case "HistIncidents": { var a = A<HistArgs>(args); var v = await s.GetHistoricalIncidentsAsync(a.From, a.To, a.AtmId, ct); return (v, v.Count > 0); }
            case "Tickets": { var v = await s.SearchTicketsAsync(A<TicketQuery>(args), ct); return (v, v.Count > 0); }
            case "Ticket": { var v = await s.GetTicketAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "TicketDetails": { var v = await s.GetTicketDetailsAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "Tx": case "TxPast":
            {
                var a = A<TxArgs>(args); var v = await s.SearchTransactionsAsync(new TransactionQuery(a.AtmId, a.Client, a.Region, a.From, a.To ?? DateTime.UtcNow, a.Success), ct);
                return (v, v.Count > 0);
            }
            case "Transaction": { var v = await s.GetTransactionAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "AtmGeneral": { var v = await s.GetAtmGeneralAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "Replenishment": { var v = await s.GetReplenishmentAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "CashUnits": { var r = await s.GetCashUnitsAsync(A<IdArgs>(args).Id, ct); return (new CashUnitsResult(r.Units, r.Warnings), r.Units != null); }
            case "ReplLoads": { var a = A<IdDaysArgs>(args); var v = await s.GetReplenishmentLoadsAsync(a.Id, a.Days, ct); return (v, v != null); }
            case "EjCounters": { var a = A<IdDaysArgs>(args); var v = await s.GetEjCountersAsync(a.Id, a.Days, ct); return (v, v != null); }
            case "TxDetails": { var a = A<TxDetailsArgs>(args); var v = await s.GetTransactionDetailsAsync(a.Id, a.AtmId, a.TimeUtc, ct); return (v, v != null); }
            case "SearchEj": { var v = await s.SearchEjAsync(A<EjQuery>(args), ct); return (v, v.Count > 0); }
            case "Availability": { var a = A<AvailArgs>(args); var v = await s.GetAvailabilityAsync(a.Id, a.From, a.To, ct); return (v, true); }
            case "Hardware": { var v = await s.GetHardwareAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            case "Counters": { var v = await s.GetCountersAsync(A<IdArgs>(args).Id, ct); return (v, v != null); }
            default: throw new InvalidOperationException("Unknown stored KTC call " + op);
        }
    }
}

/// <summary>
/// Keeps KTC answers in the database. A copy younger than its freshness is returned as is. An older one is refreshed: for the shared service-account
/// copy the old answer is returned at once and refreshed in the background; for a user's own copy the refresh is done in the request. When KTC
/// cannot be reached the last copy (up to MaxStaleHours) is still returned. Concurrent readers of the same call share one KTC request.
/// </summary>
public class KtcStore
{
    private readonly IServiceScopeFactory _sf; private readonly IOptions<KtcStoreOptions> _opt; private readonly ILogger<KtcStore> _log;
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inflight = new();
    public KtcStore(IServiceScopeFactory sf, IOptions<KtcStoreOptions> opt, ILogger<KtcStore> log) { _sf = sf; _opt = opt; _log = log; }

    private readonly object _coldLock = new(); private readonly Dictionary<string, Queue<DateTime>> _cold = new();
    private bool TakeColdSlot(string op, int limit)
    {
        lock (_coldLock)
        {
            if (!_cold.TryGetValue(op, out var q)) _cold[op] = q = new();
            var cut = DateTime.UtcNow.AddMinutes(-10); while (q.Count > 0 && q.Peek() < cut) q.Dequeue();
            if (q.Count >= limit) return false;
            q.Enqueue(DateTime.UtcNow); return true;
        }
    }

    public static string KeyOf(string partition, string op, string args) =>
        partition + "|" + op + "|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(args)))[..32];

    public static byte[] Pack(string json) { using var ms = new MemoryStream(); using (var gz = new GZipStream(ms, CompressionLevel.Fastest)) gz.Write(Encoding.UTF8.GetBytes(json)); return ms.ToArray(); }
    public static string Unpack(byte[] b) { using var gz = new GZipStream(new MemoryStream(b), CompressionMode.Decompress); using var r = new StreamReader(gz, Encoding.UTF8); return r.ReadToEnd(); }

    /// <summary>The answer of <paramref name="op"/> as T, from the stored copy or from KTC through <paramref name="live"/> (the caller's own service, so a user's own KTC rights apply).</summary>
    public async Task<T?> GetAsync<T>(string partition, string op, string args, int freshSeconds, IKtcDataService live, CancellationToken ct)
    {
        var o = _opt.Value; var key = KeyOf(partition, op, args); var now = DateTime.UtcNow;
        KtcStoredResponse? row = null;
        try
        {
            using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>();
            row = await db.KtcStoredResponses.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, ct);
            if (row == null && o.ColdReadsPerTenMinutes.TryGetValue(op, out var limit) && !TakeColdSlot(op, limit)) return default;   // not read yet; a later run reads it
            if (row != null && (!KtcStoreBypass.Active || o.IgnoreBypass.Contains(op)))
            {
                var age = now - row.FetchedUtc;
                if (age <= TimeSpan.FromSeconds(freshSeconds)) { await TouchAsync(db, row, now, ct); return Read<T>(row); }
                if (partition == "svc" && age <= TimeSpan.FromHours(o.MaxStaleHours))
                {
                    if (now - row.LastAttemptUtc > TimeSpan.FromSeconds(o.RetryAfterFailureSeconds)) _ = Task.Run(() => RefreshAsync(key, CancellationToken.None));
                    await TouchAsync(db, row, now, ct); return Read<T>(row);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning(ex, "Stored KTC copy of {Op} could not be read; asking KTC", op); }

        try
        {
            var json = await SharedAsync(key, async () => await FetchAndStoreAsync(live, partition, op, args, freshSeconds, ct));
            return json == null ? default : JsonSerializer.Deserialize<T>(json, KtcOps.Json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && row != null && now - row.FetchedUtc <= TimeSpan.FromHours(o.MaxStaleHours))
        {
            _log.LogWarning("KTC {Op} failed ({Error}); showing the copy from {Fetched:u}", op, ex.Message, row.FetchedUtc);
            await MarkAttemptAsync(key, ex.Message);
            return Read<T>(row);
        }
    }

    private static T? Read<T>(KtcStoredResponse row) => JsonSerializer.Deserialize<T>(Unpack(row.Payload), KtcOps.Json);

    private Task<string?> SharedAsync(string key, Func<Task<string?>> f)
    {
        var lazy = _inflight.GetOrAdd(key, _ => new Lazy<Task<string?>>(async () => { try { return await f(); } finally { _inflight.TryRemove(key, out var __); } }));
        return lazy.Value;
    }

    private async Task<string?> FetchAndStoreAsync(IKtcDataService inner, string partition, string op, string args, int freshSeconds, CancellationToken ct)
    {
        if (op == "Tx" && _opt.Value.IncrementalTransactions && await TryIncrementalAsync(inner, partition, args, freshSeconds, ct) is { } merged) return merged;
        var (value, keep) = await KtcOps.RunAsync(inner, op, args, ct);
        var json = JsonSerializer.Serialize(value, KtcOps.Json);
        if (keep) await UpsertAsync(partition, op, args, json, freshSeconds, DateTime.UtcNow);
        return value == null ? null : json;
    }

    /// <summary>
    /// Transactions "from X up to now": when a copy exists that was read less than FullRefreshMinutes ago, ask KTC only for the rows since that read
    /// (minus a small overlap), merge them into the copy by transaction id and keep the order. Null = no usable copy, read everything.
    /// </summary>
    private async Task<string?> TryIncrementalAsync(IKtcDataService inner, string partition, string args, int freshSeconds, CancellationToken ct)
    {
        var o = _opt.Value; var key = KeyOf(partition, "Tx", args); var now = DateTime.UtcNow;
        KtcStoredResponse? prior;
        using (var sc = _sf.CreateScope()) { var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>(); prior = await db.KtcStoredResponses.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, ct); }
        if (prior?.LastFullUtc == null || now - prior.LastFullUtc.Value > TimeSpan.FromMinutes(o.FullRefreshMinutes) || now - prior.FetchedUtc > TimeSpan.FromHours(6)) return null;
        var a = JsonSerializer.Deserialize<TxArgs>(args, KtcOps.Json)!;
        var oldRows = JsonSerializer.Deserialize<List<TransactionDto>>(Unpack(prior.Payload), KtcOps.Json) ?? new();
        var since = prior.FetchedUtc.AddMinutes(-Math.Max(1, o.OverlapMinutes));
        var fresh = await inner.SearchTransactionsAsync(new TransactionQuery(a.AtmId, a.Client, a.Region, since, now, a.Success), ct);
        var ids = fresh.Select(t => t.Id).ToHashSet();
        var merged = oldRows.Where(t => t.TimeUtc < since && !ids.Contains(t.Id)).Concat(fresh).ToList();
        if (oldRows.Count > 1)   // keep the order KTC gave (newest first or oldest first); with one old row there is nothing to tell it by, so the rows stay as read
            merged = (oldRows[0].TimeUtc >= oldRows[^1].TimeUtc ? merged.OrderByDescending(t => t.TimeUtc) : merged.OrderBy(t => t.TimeUtc)).ToList();
        else merged = fresh.Concat(merged.Where(t => !ids.Contains(t.Id))).ToList();
        var json = JsonSerializer.Serialize(merged, KtcOps.Json);
        _log.LogDebug("Transactions refreshed incrementally: {New} new row(s) since {Since:u}, {Total} in the copy", fresh.Count, since, merged.Count);
        await UpsertAsync(partition, "Tx", args, json, freshSeconds, prior.LastFullUtc);
        return json;
    }

    private async Task UpsertAsync(string partition, string op, string args, string json, int freshSeconds, DateTime? lastFull)
    {
        try
        {
            var key = KeyOf(partition, op, args); var now = DateTime.UtcNow; var bytes = Pack(json);
            using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>();
            var row = await db.KtcStoredResponses.FirstOrDefaultAsync(x => x.Key == key);
            if (row == null) { row = new KtcStoredResponse { Key = key, Partition = partition, Op = op, ArgsJson = args, LastAccessUtc = now }; db.KtcStoredResponses.Add(row); }
            row.Payload = bytes; row.Bytes = bytes.Length; row.FreshSeconds = freshSeconds; row.FetchedUtc = now; row.LastAttemptUtc = now; row.LastFullUtc = lastFull; row.LastError = null;
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { _log.LogWarning(ex, "Could not store the KTC copy of {Op}", op); }
    }

    private async Task TouchAsync(KtcDbContext db, KtcStoredResponse row, DateTime now, CancellationToken ct)
    {
        if (now - row.LastAccessUtc < TimeSpan.FromMinutes(5)) return;
        // plain load and save (bulk ExecuteUpdate is not available on every database provider)
        try { var r = await db.KtcStoredResponses.FirstOrDefaultAsync(x => x.Id == row.Id, ct); if (r != null) { r.LastAccessUtc = now; await db.SaveChangesAsync(ct); } } catch { /* not worth failing a read */ }
    }

    private async Task MarkAttemptAsync(string key, string error)
    {
        try
        {
            using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>(); var now = DateTime.UtcNow;
            var e = error.Length > 480 ? error[..480] : error;
            var r = await db.KtcStoredResponses.FirstOrDefaultAsync(x => x.Key == key);
            if (r != null) { r.LastAttemptUtc = now; r.LastError = e; await db.SaveChangesAsync(); }
        }
        catch { }
    }

    /// <summary>Repeats the stored call with the service account and replaces the copy. Used by the background refresh (shared "svc" copies only).</summary>
    public async Task RefreshAsync(string key, CancellationToken ct)
    {
        KtcStoredResponse? row;
        using (var sc = _sf.CreateScope()) { var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>(); row = await db.KtcStoredResponses.AsNoTracking().FirstOrDefaultAsync(x => x.Key == key, ct); }
        if (row == null || row.Partition != "svc") return;
        try
        {
            await SharedAsync(key, async () =>
            {
                using var sc = _sf.CreateScope(); using var f = KtcTokenScope.ForceService(); using var b = KtcStoreBypass.Begin();
                var inner = sc.ServiceProvider.GetRequiredService<KtcDataService>();
                return await FetchAndStoreAsync(inner, row.Partition, row.Op, row.ArgsJson, row.FreshSeconds, ct);
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("Background refresh of KTC {Op} failed: {Error}", row.Op, ex.Message); await MarkAttemptAsync(key, ex.Message); }
    }

    /// <summary>Keys of shared copies that are due: past their freshness, opened in the last day, not tried again within the retry time. Oldest first.</summary>
    public async Task<List<string>> DueKeysAsync(int take, CancellationToken ct)
    {
        var o = _opt.Value; var now = DateTime.UtcNow; var retry = now.AddSeconds(-o.RetryAfterFailureSeconds); var active = now.AddDays(-1);
        using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>();
        var rows = await db.KtcStoredResponses.AsNoTracking().Where(x => x.Partition == "svc" && x.LastAccessUtc > active && x.LastAttemptUtc < retry)
            .Select(x => new { x.Key, x.FetchedUtc, x.FreshSeconds }).ToListAsync(ct);
        return rows.Where(x => (now - x.FetchedUtc).TotalSeconds > x.FreshSeconds).OrderBy(x => x.FetchedUtc).Take(take).Select(x => x.Key).ToList();
    }

    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var cut = DateTime.UtcNow.AddDays(-Math.Max(1, _opt.Value.RetentionDays));
        using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>();
        var old = await db.KtcStoredResponses.Where(x => x.LastAccessUtc < cut).Take(500).ToListAsync(ct);   // in batches; the job runs hourly
        if (old.Count == 0) return 0;
        db.KtcStoredResponses.RemoveRange(old); await db.SaveChangesAsync(ct);
        return old.Count;
    }

    public async Task<object> StatusAsync(CancellationToken ct)
    {
        using var sc = _sf.CreateScope(); var db = sc.ServiceProvider.GetRequiredService<KtcDbContext>(); var now = DateTime.UtcNow;
        var rows = await db.KtcStoredResponses.AsNoTracking().Select(x => new { x.Partition, x.Op, x.Bytes, x.FetchedUtc, x.FreshSeconds, x.LastError }).ToListAsync(ct);
        return new
        {
            copies = rows.Count, megabytes = Math.Round(rows.Sum(r => (double)r.Bytes) / 1048576, 2),
            stale = rows.Count(r => (now - r.FetchedUtc).TotalSeconds > r.FreshSeconds), withError = rows.Count(r => r.LastError != null),
            byCall = rows.GroupBy(r => r.Op).Select(g => new { call = g.Key, copies = g.Count(), oldestMinutes = Math.Round((now - g.Min(r => r.FetchedUtc)).TotalMinutes, 1) }).OrderBy(x => x.call)
        };
    }
}
