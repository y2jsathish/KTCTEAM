using FluentAssertions;
using Ktc.Application.Abstractions;
using Ktc.Application.Models;
using Ktc.Application.Options;
using Ktc.Infrastructure.Data;
using Ktc.Infrastructure.KtcApi;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ktc.Tests.CashPlan;

public class KtcStoreTests
{
    internal class FakeKtc : IKtcDataService
    {
        public int Calls; public bool Fail; public int AtmCount = 2; public int DelayMs;
        public async Task<(IReadOnlyList<AtmDto> Atms, List<string> Warnings)> GetAtmsAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref Calls); if (DelayMs > 0) await Task.Delay(DelayMs, ct);
            if (Fail) throw new HttpRequestException("KTC down");
            return (Enumerable.Range(1, AtmCount).Select(i => new AtmDto { Id = i.ToString(), Name = "ATM " + i, Region = "Dubai" }).ToList(), new List<string> { "w" });
        }
        public Task<AtmDto?> GetAtmAsync(string id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<IncidentDto>> GetIncidentsAsync(bool openOnly, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<IncidentDto>> GetHistoricalIncidentsAsync(DateTime from, DateTime to, string? atmId = null, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<TicketDto>> SearchTicketsAsync(TicketQuery query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<TicketDto?> GetTicketAsync(string id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<TicketDetails?> GetTicketDetailsAsync(string id, CancellationToken ct = default) => throw new NotImplementedException();
        public List<TransactionDto> Rows = new(); public List<DateTime?> TxFroms = new();
        public Task<IReadOnlyList<TransactionDto>> SearchTransactionsAsync(TransactionQuery query, CancellationToken ct = default)
        {
            TxFroms.Add(query.From);
            return Task.FromResult<IReadOnlyList<TransactionDto>>(Rows.Where(t => t.TimeUtc >= query.From && t.TimeUtc <= (query.To ?? DateTime.MaxValue)).OrderByDescending(t => t.TimeUtc).ToList());
        }
        public Task<TransactionDto?> GetTransactionAsync(string id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AtmGeneral?> GetAtmGeneralAsync(string atmId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AtmReplenishment?> GetReplenishmentAsync(string atmId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(IReadOnlyList<CashUnitLevel>? Units, IReadOnlyList<string> Warnings)> GetCashUnitsAsync(string atmId, CancellationToken ct = default) => throw new NotImplementedException();
        public int LoadCalls;
        public Task<IReadOnlyList<KtcLoad>?> GetReplenishmentLoadsAsync(string atmId, int days, CancellationToken ct = default) { Interlocked.Increment(ref LoadCalls); return Task.FromResult<IReadOnlyList<KtcLoad>?>(new List<KtcLoad>()); }
        public Task<AtmEjCounters?> GetEjCountersAsync(string atmId, int days, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<TransactionDetails?> GetTransactionDetailsAsync(string id, string? atmId, DateTime? timeUtc, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<EjEntryDto>> SearchEjAsync(EjQuery query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AtmAvailability> GetAvailabilityAsync(string atmId, DateTime from, DateTime to, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AtmHardware?> GetHardwareAsync(string atmId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AtmCounters?> GetCountersAsync(string atmId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    static KtcStore Make()
    {
        var sc = new ServiceCollection(); var name = Guid.NewGuid().ToString();
        sc.AddDbContext<KtcDbContext>(o => o.UseInMemoryDatabase(name));
        return new KtcStore(sc.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), Options.Create(new KtcStoreOptions()), NullLogger<KtcStore>.Instance);
    }
    static Task<AtmsResult?> Atms(KtcStore s, FakeKtc k, int fresh = 120, string part = "u:a") => s.GetAsync<AtmsResult>(part, "Atms", "{}", fresh, k, default);

    [Fact]
    public async Task Fresh_copy_is_served_without_asking_KTC_again()
    {
        var s = Make(); var k = new FakeKtc();
        (await Atms(s, k))!.Atms.Should().HaveCount(2); (await Atms(s, k))!.Atms.Should().HaveCount(2); (await Atms(s, k))!.Warnings.Should().Contain("w");
        k.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Old_copy_is_refreshed_and_shown_again_when_KTC_is_down()
    {
        var s = Make(); var k = new FakeKtc(); await Atms(s, k);
        k.AtmCount = 3; (await Atms(s, k, fresh: 0))!.Atms.Should().HaveCount(3);   // old copy: asked KTC, new answer
        k.Fail = true; (await Atms(s, k, fresh: 0))!.Atms.Should().HaveCount(3);    // KTC down: last copy shown
        k.Calls.Should().Be(3);
    }

    [Fact]
    public async Task Without_a_copy_a_KTC_failure_is_raised()
    {
        var s = Make(); var k = new FakeKtc { Fail = true };
        var f = () => Atms(s, k); await f.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task Empty_answers_are_not_kept_so_the_next_read_asks_KTC_again()
    {
        var s = Make(); var k = new FakeKtc { AtmCount = 0 };
        await Atms(s, k); await Atms(s, k); k.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Concurrent_first_reads_share_one_KTC_request()
    {
        var s = Make(); var k = new FakeKtc { DelayMs = 100 };
        var r = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Atms(s, k)));
        k.Calls.Should().Be(1); r.Should().OnlyContain(x => x!.Atms.Count == 2);
    }

    [Fact]
    public async Task Users_do_not_share_copies_unless_shared_mode_is_on()
    {
        var s = Make(); var k = new FakeKtc();
        await Atms(s, k, part: "u:a"); await Atms(s, k, part: "u:b"); await Atms(s, k, part: "u:a");
        k.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Bypass_asks_KTC_and_updates_the_copy()
    {
        var s = Make(); var k = new FakeKtc(); await Atms(s, k);
        using (KtcStoreBypass.Begin()) { k.AtmCount = 4; (await Atms(s, k))!.Atms.Should().HaveCount(4); }
        (await Atms(s, k))!.Atms.Should().HaveCount(4); k.Calls.Should().Be(2);
    }

    [Fact]
    public void Payload_is_compressed_and_round_trips()
    {
        var json = string.Concat(Enumerable.Repeat("{\"a\":\"transaction row\"},", 2000));
        var packed = KtcStore.Pack(json); packed.Length.Should().BeLessThan(json.Length / 10); KtcStore.Unpack(packed).Should().Be(json);
    }
}

public class KtcStoreMaintenanceTests
{
    [Fact]
    public async Task Cleanup_removes_unused_copies_and_access_is_recorded_on_any_database_provider()
    {
        var sc = new ServiceCollection(); var name = Guid.NewGuid().ToString();
        sc.AddDbContext<KtcDbContext>(o => o.UseInMemoryDatabase(name));
        var sp = sc.BuildServiceProvider();
        var store = new KtcStore(sp.GetRequiredService<IServiceScopeFactory>(), Options.Create(new KtcStoreOptions { RetentionDays = 3 }), NullLogger<KtcStore>.Instance);
        using (var scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KtcDbContext>();
            db.KtcStoredResponses.Add(new Ktc.Domain.Entities.KtcStoredResponse { Key = "a", Partition = "svc", Op = "Atms", LastAccessUtc = DateTime.UtcNow.AddDays(-10) });
            db.KtcStoredResponses.Add(new Ktc.Domain.Entities.KtcStoredResponse { Key = "b", Partition = "svc", Op = "Atms", LastAccessUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        (await store.CleanupAsync(default)).Should().Be(1);
        using var s2 = sp.CreateScope();
        (await s2.ServiceProvider.GetRequiredService<KtcDbContext>().KtcStoredResponses.Select(x => x.Key).ToListAsync()).Should().Equal("b");
    }
}


public class KtcStoreIncrementalTests
{
    static KtcStore Make(KtcStoreOptions? o = null)
    {
        var sc = new ServiceCollection(); var name = Guid.NewGuid().ToString();
        sc.AddDbContext<KtcDbContext>(x => x.UseInMemoryDatabase(name));
        return new KtcStore(sc.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), Options.Create(o ?? new KtcStoreOptions()), NullLogger<KtcStore>.Instance);
    }
    static TransactionDto T(string id, DateTime t) => new() { Id = id, AtmId = "1", TimeUtc = t, Success = true };
    static string Args(DateTime from) => System.Text.Json.JsonSerializer.Serialize(new TxArgs(null, null, null, null, from, null), KtcOps.Json);
    static Task<List<TransactionDto>?> Tx(KtcStore s, KtcStoreTests.FakeKtc k, DateTime from, bool bypass) { using var b = bypass ? KtcStoreBypass.Begin() : null; return s.GetAsync<List<TransactionDto>>("svc", "Tx", Args(from), 120, k, default); }

    [Fact]
    public async Task Refresh_asks_KTC_only_for_new_rows_and_merges_them()
    {
        var day = DateTime.UtcNow.Date; var s = Make(); var k = new KtcStoreTests.FakeKtc();
        for (int i = 0; i < 100; i++) k.Rows.Add(T("a" + i, DateTime.UtcNow.AddMinutes(-60 - i)));
        (await Tx(s, k, day, false))!.Should().HaveCount(100);                     // first read: everything
        k.Rows.Add(T("new1", DateTime.UtcNow.AddSeconds(-5))); k.Rows.Add(T("new2", DateTime.UtcNow.AddSeconds(-2)));
        var r = await Tx(s, k, day, bypass: true);                                  // refresh: only what is new
        r!.Should().HaveCount(102); r.Select(x => x.Id).Distinct().Should().HaveCount(102);
        r[0].Id.Should().Be("new2");                                                // newest first, as before
        k.TxFroms[0].Should().Be(day); k.TxFroms[1]!.Value.Should().BeAfter(DateTime.UtcNow.AddMinutes(-10));
    }

    [Fact]
    public async Task Whole_period_is_read_again_after_the_full_refresh_time()
    {
        var day = DateTime.UtcNow.Date; var s = Make(new KtcStoreOptions { FullRefreshMinutes = 0 }); var k = new KtcStoreTests.FakeKtc();
        k.Rows.Add(T("a", DateTime.UtcNow.AddMinutes(-30)));
        await Tx(s, k, day, false); await Task.Delay(20); await Tx(s, k, day, bypass: true);
        k.TxFroms.Should().OnlyContain(f => f == day);
    }

    [Fact]
    public async Task A_row_seen_again_in_the_overlap_is_not_duplicated()
    {
        var day = DateTime.UtcNow.Date; var s = Make(); var k = new KtcStoreTests.FakeKtc();
        k.Rows.Add(T("late", DateTime.UtcNow.AddSeconds(-30)));
        await Tx(s, k, day, false); k.Rows.Add(T("x", DateTime.UtcNow.AddSeconds(-1)));
        (await Tx(s, k, day, bypass: true))!.Select(t => t.Id).Should().Equal("x", "late");
    }
}


public class KtcStoreColdReadTests
{
    static KtcStore Make(KtcStoreOptions? o = null)
    {
        var sc = new ServiceCollection(); var name = Guid.NewGuid().ToString();
        sc.AddDbContext<KtcDbContext>(x => x.UseInMemoryDatabase(name));
        return new KtcStore(sc.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), Options.Create(o ?? new KtcStoreOptions()), NullLogger<KtcStore>.Instance);
    }
    static Task<List<KtcLoad>?> Loads(KtcStore s, KtcStoreTests.FakeKtc k, string atm) =>
        s.GetAsync<List<KtcLoad>>("svc", "ReplLoads", System.Text.Json.JsonSerializer.Serialize(new IdDaysArgs(atm, 30), KtcOps.Json), 21600, k, default);

    [Fact]
    public async Task Slow_calls_without_a_copy_are_limited_per_ten_minutes_and_the_rest_wait()
    {
        var s = Make(new KtcStoreOptions { ColdReadsPerTenMinutes = new() { ["ReplLoads"] = 3 } }); var k = new KtcStoreTests.FakeKtc();
        var results = new List<List<KtcLoad>?>();
        for (int i = 0; i < 6; i++) results.Add(await Loads(s, k, "atm" + i));
        k.LoadCalls.Should().Be(3); results.Take(3).Should().OnlyContain(r => r != null); results.Skip(3).Should().OnlyContain(r => r == null);
        await Loads(s, k, "atm0"); k.LoadCalls.Should().Be(3);      // a stored copy is never limited
    }

    [Fact]
    public async Task Stored_replenishment_copy_is_used_even_when_KTC_is_asked_to_be_read_now()
    {
        var s = Make(); var k = new KtcStoreTests.FakeKtc(); await Loads(s, k, "atm1");
        using (KtcStoreBypass.Begin()) await Loads(s, k, "atm1");
        k.LoadCalls.Should().Be(1);
    }
}
