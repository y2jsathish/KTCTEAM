using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Ktc.Tests.CashPlan;

/// <summary>The single-flight cache pattern used by KtcDataService.Cached (same code shape, tested without a KTC server).</summary>
public class SingleFlightTests
{
    static Task<T> Cached<T>(IMemoryCache c, string k, Func<Task<T>> f, Func<T, bool>? fail = null)
    {
        var lazy = c.GetOrCreate(k, e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
            return new Lazy<Task<T>>(async () =>
            {
                try { var r = await f(); if (fail?.Invoke(r) == true) c.Set(k, new Lazy<Task<T>>(() => Task.FromResult(r)), TimeSpan.FromMinutes(3)); return r; }
                catch { c.Remove(k); throw; }
            }, LazyThreadSafetyMode.ExecutionAndPublication);
        })!;
        return lazy.Value;
    }

    [Fact]
    public async Task Concurrent_callers_share_one_request()
    {
        using var c = new MemoryCache(new MemoryCacheOptions()); int calls = 0;
        var r = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Cached(c, "v", async () => { Interlocked.Increment(ref calls); await Task.Delay(50); return 7; })));
        calls.Should().Be(1); r.Should().OnlyContain(x => x == 7);
    }

    [Fact]
    public async Task Failed_request_is_not_kept_and_is_retried()
    {
        using var c = new MemoryCache(new MemoryCacheOptions()); int calls = 0;
        var bad = () => Cached<int>(c, "v", () => { calls++; throw new InvalidOperationException("down"); });
        await bad.Should().ThrowAsync<InvalidOperationException>();
        (await Cached(c, "v", () => { calls++; return Task.FromResult(5); })).Should().Be(5);
        calls.Should().Be(2);
    }
}
