using System.Collections.Concurrent;

namespace Ktc.Application.Abstractions;

public record CashLoadItem(string AtmId, string Name, string State, bool HasLoads, string? Note, DateTime AtUtc);
public record CashLoadSnapshot(bool Running, int Total, int Done, DateTime? StartedUtc, DateTime? FinishedUtc, IReadOnlyList<CashLoadItem> Items);

/// <summary>Progress of the running cash recalculation (one run at a time), polled by the page to show which machines are loaded.</summary>
public static class CashLoadProgress
{
    private static readonly object L = new();
    private static readonly ConcurrentDictionary<string, CashLoadItem> Items = new();
    private static int _total, _done; private static bool _running; private static DateTime? _start, _end;

    public static void Begin(IEnumerable<(string Id, string Name)> atms)
    {
        lock (L)
        {
            Items.Clear(); _done = 0; _running = true; _start = DateTime.UtcNow; _end = null;
            foreach (var (id, name) in atms) Items[id] = new(id, name, "Waiting", false, null, DateTime.UtcNow);
            _total = Items.Count;
        }
    }
    public static void Loading(string id) { if (Items.TryGetValue(id, out var i)) Items[id] = i with { State = "Loading", AtUtc = DateTime.UtcNow }; }
    public static void Finished(string id, string state, bool hasLoads, string? note)
    {
        if (!Items.TryGetValue(id, out var i)) return;
        Items[id] = i with { State = state, HasLoads = hasLoads, Note = note, AtUtc = DateTime.UtcNow };
        Interlocked.Increment(ref _done);
    }
    public static void End() { lock (L) { _running = false; _end = DateTime.UtcNow; } }
    public static CashLoadSnapshot Get() { lock (L) return new(_running, _total, _done, _start, _end, Items.Values.OrderBy(x => x.AtUtc).ThenBy(x => x.Name).ToList()); }
}
