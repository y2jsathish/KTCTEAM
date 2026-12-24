using System.Text.RegularExpressions;
using Ktc.Application.Models;
using Ktc.Application.Options;

namespace Ktc.Application.Logic;

/// <summary>
/// Cash forecasting (phase 1): usage per cassette, run-out estimate, suggested replenishment and reconciliation between the
/// XFS cash units, the EJ counter report and the application (per-transaction) counters. Pure functions; every result except the
/// counts is an estimate.
/// </summary>
public static class CashForecastRules
{
    public const string SourceHistory = "Daily snapshots", SourceCounters = "Dispensed since last replenishment", SourceAmounts = "Withdrawal amounts", SourceLoaded = "Loaded minus remaining", SourceNone = "No usage data";
    public const string SourceWorkbook = "Workbook rates";
    public const string LoadedFromKtc = "KTC replenishment record", LoadedFromCounters = "Remaining + notes dispensed since reset", LoadedFromSnapshots = "Highest daily snapshot since replenishment";
    public const string StatusNotLoaded = "Not loaded", StatusOut = "Out", StatusCritical = "Critical", StatusWarning = "Warning", StatusOk = "OK", StatusUnknown = "No usage data";
    public const string Match = "Match", Differs = "Differs", NotComparable = "Not comparable";
    /// <summary>Run-out estimates are capped here; beyond it the page says "more than N days".</summary>
    public const double MaxDays = 90;

    private static readonly Regex NotDispensing = new(@"reject|retract|cash\s*-?\s*in\b|deposit|escrow", RegexOptions.IgnoreCase);
    private static readonly Regex Recycling = new(@"recycl", RegexOptions.IgnoreCase);

    /// <summary>A cash unit customers are paid from: it has a note value and is not a reject / retract / cash-in unit.</summary>
    public static bool IsDispensing(CashUnitLevel u) => u.Value is > 0 && !NotDispensing.IsMatch(u.Type) && !NotDispensing.IsMatch(u.Unit);

    /// <summary>
    /// The dispensing units with each physical cassette once. KTC can list one cassette under several components:
    /// (1) empty copies: every unit of a device reads 0 while another device holds cash under the same unit numbers and note values;
    /// (2) mirrors: every unit of a device matches a unit of another with the same note value and non-zero count (unit numbers may
    /// differ). Between a dispenser and an acceptor / recycler the counts may be a little apart (read at different moments).
    /// The Cash Dispenser is kept (else a device that is not an acceptor/recycler, else the first).
    /// </summary>
    public static (List<CashUnitLevel> Units, List<CashUnitLevel> Mirrors, List<CashUnitLevel> Empty) OncePerCassette(IReadOnlyList<CashUnitLevel> units)
    {
        static int Pref(string d) => Regex.IsMatch(d, "dispens", RegexOptions.IgnoreCase) ? 0 : Regex.IsMatch(d, "accept|recycl", RegexOptions.IgnoreCase) ? 2 : 1;
        var by = units.GroupBy(u => u.Device).OrderBy(g => Pref(g.Key)).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => (Device: g.Key, Units: g.ToList())).ToList();
        var empty = by.Where(d => d.Units.All(u => u.Count <= 0) && by.Any(o => o.Device != d.Device && o.Units.Any(x => x.Count > 0)
            && d.Units.All(u => o.Units.Any(x => x.Unit == u.Unit && x.Value == u.Value)))).ToList();
        by = by.Except(empty).ToList();
        var mirrors = new List<CashUnitLevel>(); var gone = new HashSet<string>();
        foreach (var da in by)
            foreach (var db in by)
            {
                if (da.Device == db.Device || gone.Contains(da.Device) || gone.Contains(db.Device)) continue;
                if (db.Units.Count > da.Units.Count) continue;
                // an empty cassette reads 0 on both devices: allowed when two others still match, or when a dispenser and acceptor are both all empty
                var filled = db.Units.Count(u => u.Count > 0);
                if (filled < db.Units.Count && filled < 2 && !(filled == 0 && db.Units.Count > 1 && da.Units.All(u => u.Count <= 0) && Pref(da.Device) == 0 && Pref(db.Device) == 2)) continue;
                var near = db.Units.Count > 1 && Pref(da.Device) == 0 && Pref(db.Device) == 2;
                var pool = da.Units.ToList(); var ok = true;
                foreach (var u in db.Units)
                {
                    var m = pool.Where(x => x.Value == u.Value && Math.Abs(x.Count - u.Count) <= (near && x.Count > 0 && u.Count > 0 ? Math.Max(20, Math.Max(x.Count, u.Count) / 50) : 0))
                        .OrderBy(x => Math.Abs(x.Count - u.Count)).FirstOrDefault();
                    if (m == null) { ok = false; break; }
                    pool.Remove(m);
                }
                if (ok) { gone.Add(db.Device); mirrors.AddRange(db.Units); }
            }
        var drop = mirrors.Concat(empty.SelectMany(d => d.Units)).ToList();
        return (units.Where(u => !drop.Contains(u)).ToList(), mirrors, empty.SelectMany(d => d.Units).ToList());
    }

    /// <summary>True only when KTC names a 3-letter currency that is not <paramref name="currency"/>; an unnamed or unreadable one is not treated as foreign.</summary>
    public static bool IsForeign(string? named, string currency) =>
        named is { Length: 3 } && named.All(char.IsAsciiLetter) && !named.Equals(currency, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The transactions cash usage is counted from: each one once (by ATM and id), none in another currency, and without reversals.
    /// A successful reversal also cancels the withdrawal or deposit it reverses: the latest one before it in the same session with the
    /// same amount. A reversal that cannot be matched that way cancels nothing.
    /// </summary>
    public static List<TransactionDto> CleanCash(IEnumerable<TransactionDto> tx, string currency = "AED")
    {
        var once = tx.DistinctBy(t => (t.AtmId, t.Id)).Where(t => !IsForeign(t.Currency, currency)).OrderBy(t => t.TimeUtc).ToList();
        static bool Reversal(TransactionDto t) => t.Type.Contains("revers", StringComparison.OrdinalIgnoreCase);
        var keep = once.Where(t => !Reversal(t)).ToList();
        foreach (var r in once.Where(t => Reversal(t) && t.Success && t.SessionId.Length > 0))
        {
            var at = keep.FindLastIndex(t => t.Success && t.AtmId == r.AtmId && t.SessionId == r.SessionId && t.TimeUtc <= r.TimeUtc
                && CounterRules.IsCashTransaction(t) && (r.Amount is null or 0 || t.Amount == Math.Abs(r.Amount.Value)));
            if (at >= 0) keep.RemoveAt(at);
        }
        return keep;
    }

    /// <summary>
    /// Notes per day from the daily snapshots of one unit: the drops between consecutive snapshots, over the days they span.
    /// Intervals where the count went up (replenishment or recycled deposits) are left out, usage and days alike.
    /// Null when fewer than <paramref name="minIntervals"/> usable intervals.
    /// </summary>
    public static (double? Rate, double Days) HistoryRate(IEnumerable<CashSnapshotPoint> points, int minIntervals)
    {
        var p = points.OrderBy(x => x.Day).ToList();
        double drop = 0, days = 0; var n = 0;
        for (int i = 1; i < p.Count; i++)
        {
            var gap = (p[i].Day - p[i - 1].Day).TotalDays;
            if (gap <= 0 || p[i].Notes > p[i - 1].Notes) continue;
            drop += p[i - 1].Notes - p[i].Notes; days += gap; n++;
        }
        return n >= Math.Max(1, minIntervals) && days > 0 ? (drop / days, days) : (null, days);
    }

    /// <summary>Notes per day since the reset; recycling units count dispensed minus accepted (deposits refill them). Null without a reset time.</summary>
    public static (double? Rate, double Days) CounterRate(long dispensed, long accepted, bool recycling, DateTime? resetUtc, DateTime nowUtc)
    {
        if (resetUtc is not { } r || r > nowUtc) return (null, 0);
        var days = Math.Max(0.25, (nowUtc - r).TotalDays);
        var net = recycling ? Math.Max(0, dispensed - accepted) : dispensed;
        return (net / days, days);
    }

    /// <summary>
    /// Weekday factors (index = DayOfWeek) from full days of actual withdrawals: average of the weekday / average of all days.
    /// Null below <paramref name="minDays"/> full days. Weekdays without a sample get 1.
    /// </summary>
    public static double[]? WeekdayFactors(IEnumerable<CashDailyPoint> daily, int minDays)
    {
        var full = daily.Where(d => !d.Partial).ToList();
        if (full.Count < Math.Max(7, minDays)) return null;
        var avg = (double)full.Average(d => d.Withdrawn);
        if (avg <= 0) return null;
        var f = new double[7];
        for (int i = 0; i < 7; i++)
        {
            var w = full.Where(d => (int)d.Day.DayOfWeek == i).ToList();
            f[i] = w.Count == 0 ? 1 : Math.Clamp((double)w.Average(d => d.Withdrawn) / avg, 0.3, 3);
        }
        return f;
    }

    /// <summary>
    /// Days until <paramref name="notes"/> drops to <paramref name="lowNotes"/> at <paramref name="ratePerDay"/> (scaled per weekday when
    /// factors are given), from <paramref name="nowLocal"/>. 0 when already at or below; null without a usage rate; capped at <see cref="MaxDays"/>.
    /// </summary>
    public static double? DaysLeft(long notes, long lowNotes, double? ratePerDay, double[]? factors, DateTime nowLocal)
    {
        var usable = (double)(notes - lowNotes);
        if (usable <= 0) return 0;
        if (ratePerDay is not { } rate || rate <= 0) return null;
        if (factors == null) return Math.Min(MaxDays, usable / rate);
        double t = 0; var day = nowLocal;
        var frac = 1 - day.TimeOfDay.TotalHours / 24;           // rest of today
        while (t < MaxDays)
        {
            var use = rate * factors[(int)day.DayOfWeek] * frac;
            if (use >= usable) return t + frac * (usable / use);
            usable -= use; t += frac; day = day.Date.AddDays(1); frac = 1;
        }
        return MaxDays;
    }

    public static string StatusFor(long notes, long lowNotes, double? daysLeft) =>
        notes <= lowNotes ? StatusOut : daysLeft is not { } d ? StatusUnknown : d <= 1 ? StatusCritical : d <= 3 ? StatusWarning : StatusOk;

    private static int Rank(string status) => status switch { StatusOut => 0, StatusCritical => 1, StatusWarning => 2, StatusOk => 3, StatusNotLoaded => 5, _ => 4 };

    /// <summary>The low-cash share in percent: LowNotes as a percent of CassetteCapacity (the threshold control).</summary>
    public static double LowPct(CashForecastOptions o) => o.CassetteCapacity <= 0 ? 0 : o.LowNotes * 100.0 / o.CassetteCapacity;

    /// <summary>
    /// The low-cash level of ONE cassette in notes: the low-cash percent of that cassette's own loaded count, or of the capacity when the
    /// loaded count is unknown. Each cassette is judged against what it was loaded with, not a fixed number of notes.
    /// </summary>
    public static long LowFor(CashForecastOptions o, long? loaded) =>
        loaded is > 0 ? (long)Math.Ceiling(loaded.Value * LowPct(o) / 100.0) : o.LowNotes;

    /// <summary>The rule behind a cassette's low level, e.g. "20% of its loaded 3,000 notes = 600".</summary>
    public static string LowRule(CashForecastOptions o, long? loaded) =>
        loaded is > 0 ? $"{LowPct(o):0.##}% of its loaded {loaded:N0} notes = {LowFor(o, loaded):N0}"
                      : $"{LowPct(o):0.##}% of the capacity {o.CassetteCapacity:N0} notes = {o.LowNotes:N0} (loaded count unknown)";

    /// <summary>Why the ATM has its status: the worst cassette, with its notes, low level or usage. Null when nothing is low.</summary>
    public static string? StatusReason(IReadOnlyList<CashUnitForecast> units, CashForecastOptions o)
    {
        var u = units.Where(x => x.Status is StatusOut or StatusCritical or StatusWarning).OrderBy(x => Rank(x.Status)).ThenBy(x => x.DaysLeft ?? 0).FirstOrDefault();
        if (u == null) return null;
        var name = $"Cassette {u.Unit}{Den(u.Denomination)}";
        return u.Status == StatusOut
            ? $"{name} holds {u.Notes:N0} notes, at or below its low level: {LowRule(o, u.Loaded)}."
            : $"{name} holds {u.Notes:N0} notes and is estimated to run out in about {u.DaysLeft:0.#} day(s) at {u.NotesPerDay:N0} notes/day ({u.RateSource}).";
    }
    private static int ConfidenceRank(string c) => c switch { "Medium" => 0, "Low" => 1, "Very low" => 2, _ => 3 };

    /// <summary>Forecast of one ATM: usage per dispensing cassette (best source first), run-out, status and replenishment suggestion.</summary>
    public static AtmCashForecast Build(CashForecastInput i, CashForecastOptions o)
    {
        var warnings = new List<string>();
        var factors = WeekdayFactors(i.Daily, o.MinDaysForWeekdayPattern);
        var disp = i.Units.Where(IsDispensing).ToList();
        string? foreignCash = null, stale = null;
        var foreign = disp.Where(u => IsForeign(u.Currency, o.Currency)).ToList();
        if (foreign.Count > 0)
        {
            disp = disp.Except(foreign).ToList();
            foreignCash = $"{foreign.Count} cassette(s) hold another currency and are left out of the {o.Currency} forecast: {string.Join(", ", foreign.Select(u => $"{u.Unit} ({u.Value:0.##} {u.Currency!.ToUpperInvariant()})"))}.";
            warnings.Add(foreignCash);
        }
        // the newest timestamp: KTC may only update the units whose count changed
        var read = disp.Select(u => u.UpdatedUtc).Where(t => t.HasValue).DefaultIfEmpty().Max();
        if (o.StaleReadingHours > 0 && read is { } at && i.NowUtc - at > TimeSpan.FromHours(o.StaleReadingHours))
        {
            stale = $"KTC's newest cash reading is from {at:yyyy-MM-dd HH:mm} UTC, more than {o.StaleReadingHours} hours old, so the balance may not be current.";
            warnings.Add(stale);
        }
        // one physical cassette may be reported by more than one component: counted once, see OncePerCassette
        var once = OncePerCassette(disp);
        var dropped = once.Mirrors;
        disp = once.Units;
        if (once.Empty.Count > 0)
            warnings.Add($"{once.Empty.Count} empty cash unit(s) on {string.Join(", ", once.Empty.Select(d => d.Device).Distinct())} are ignored: the same unit numbers and note values hold cash on another device.");
        if (dropped.Count > 0)
        {
            warnings.Add($"{dropped.Count} cassette reading(s) reported by two devices with the same note value and count were counted once (the same cassettes under another component) ({string.Join(", ", dropped.Select(d => $"{d.Unit}{Den(d.Value)} on {d.Device}"))} ignored in favour of the other device).");
        }
        if (i.Units.Count == 0) warnings.Add("KTC returned no cash units for this ATM, so there is nothing to forecast.");
        else if (disp.Count == 0) warnings.Add("None of the cash units has a note value, so there is nothing to forecast.");

        if (disp.Count > 0 && disp.All(u => u.Count == 0))
            warnings.Add("Every cassette reports 0 notes: the ATM is out of cash, or KTC has not received the cash counts yet.");
        // KTC's newest replenishment record counts only if it is not older than the last replenishment seen elsewhere (transactions, counter reset):
        // a stale record would give the load of an earlier visit and a usage rate over the wrong period.
        var ktcLoads = i.KtcLoads;
        if (ktcLoads is { Count: > 0 } && ktcLoads[0].TimeUtc is { } recTime)
        {
            var seen = new[] { i.LastReplenishmentUtc, i.ResetUtc }.Where(t => t.HasValue).Select(t => t!.Value).DefaultIfEmpty().Max();
            if (seen != default && recTime < seen.AddHours(-1))
            {
                warnings.Add($"KTC's newest replenishment record ({recTime:yyyy-MM-dd HH:mm} UTC) is older than the last replenishment ({seen:yyyy-MM-dd HH:mm} UTC), so it is not used for the loaded count.");
                ktcLoads = null;
            }
        }
        var dupUnits = disp.GroupBy(u => u.Unit).Where(g => g.Select(x => x.Device).Distinct().Count() > 1).Select(g => g.Key).OrderBy(x => x).ToList();
        if (dupUnits.Count > 0)
            warnings.Add($"Unit number(s) {string.Join(", ", dupUnits)} are reported by more than one device ({string.Join(", ", disp.Where(u => dupUnits.Contains(u.Unit)).Select(u => u.Device).Distinct())}); each is counted separately. If they are the same cassettes, the cash is counted twice.");
        var sameReading = disp.GroupBy(u => (u.Value, u.Count)).Where(g => g.Count() > 1 && g.Select(x => x.Device).Distinct().Count() > 1).ToList();
        if (sameReading.Count > 0)
            warnings.Add($"{sameReading.Count} pair(s) of cassettes on different devices have the same note value and count ({string.Join(", ", sameReading.Select(g => $"{g.Key.Value:0.##} x {g.Key.Count:N0}"))}): possibly one cassette reported twice.");
        var units = new List<CashUnitForecast>();
        foreach (var u in disp)
        {
            double? rate = null; double rateDays = 0; var source = SourceNone; var conf = "None";
            long? loaded = null; string? loadedSource = null;
            long? dispensed = null;     // notes taken out since the last replenishment (counters), for the unit's share
            // 1. notes per denomination since the reset (= the last replenishment), split over the units holding that note value. They give the
            //    usage (dispensed / elapsed) and, with what is in the cassette now, the loaded count when KTC's record has none.
            if (i.NotesSinceReset != null)
            {
                var nb = i.NotesSinceReset.Where(n => n.Value == u.Value).ToList();
                if (nb.Count > 0 && i.ResetUtc is { } reset && reset <= i.NowUtc)
                {
                    var same = disp.Where(x => x.Value == u.Value).ToList();
                    var share = same.Count == 1 ? 1.0 : same.Sum(x => x.Count) is var tot and > 0 ? (double)u.Count / tot : 1.0 / same.Count;
                    var recycling = Recycling.IsMatch(u.Type);
                    var (cr, cd) = CounterRate(nb.Sum(n => n.NotesDispensed), nb.Sum(n => n.NotesAccepted), recycling, i.ResetUtc, i.NowUtc);
                    if (cr.HasValue)
                    {
                        dispensed = (long)Math.Round(cr.Value * cd * share);
                        if (cd >= o.MinUsageDays) { rate = cr * share; rateDays = cd; source = SourceCounters; conf = "Low"; }
                        loaded = u.Count + dispensed; loadedSource = LoadedFromCounters;
                    }
                }
            }
            // 2. KTC's own replenishment record names what was loaded (matched by cassette number, else by note value): it wins over the counters.
            //    A record that holds fewer notes than the cassette has now is ignored (stale or a different cassette mapping).
            DateTime? loadedAt = null;
            var ktc = ktcLoads?.FirstOrDefault(k => k.Unit != null && k.Unit == KtcJson.NormId(u.Unit) && (k.Denomination == null || k.Denomination == u.Value));
            double ktcShare = 1;
            if (ktc == null && ktcLoads?.Where(k => k.Unit == null && k.Denomination == u.Value).ToList() is { Count: 1 } byValue)
            {
                // a load per note value is split over the cassettes holding that value, by what each holds now
                ktc = byValue[0];
                var same = disp.Where(x => x.Value == u.Value).ToList();
                ktcShare = same.Count == 1 ? 1.0 : same.Sum(x => x.Count) is var tot and > 0 ? (double)u.Count / tot : 1.0 / same.Count;
            }
            var ktcNotes = ktc == null ? 0 : (long)Math.Round(ktc.Notes * ktcShare);
            string? check = null; var countersBad = false;
            if (ktc != null && ktcNotes >= u.Count)
            {
                loaded = ktcNotes; loadedSource = LoadedFromKtc + (ktc.TimeUtc is { } kt ? $" {kt:yyyy-MM-dd HH:mm} UTC" : "");
                loadedAt = ktc.TimeUtc is { } k2 ? k2.Add(i.NowLocal - i.NowUtc) : null;
                // cross-check: loaded - dispensed since then should be what the cassette holds
                if (dispensed is { } dsp)
                {
                    var expected = ktcNotes - dsp; var diff = u.Count - expected;
                    if (Math.Abs(diff) > Math.Max(50, ktcNotes / 50))
                    {
                        check = $"Holds {u.Count:N0}, but loaded {ktcNotes:N0} - dispensed {dsp:N0} = {expected:N0} ({Math.Abs(diff):N0} {(diff > 0 ? "more" : "fewer")}): a refill, rejects or a different cassette mapping.";
                        // the application counters disagree with the replenishment record and the cassette count (XFS): the counters are the
                        // likelier culprit (they are sometimes not updated), so the usage comes from the record plus the cassette count instead.
                        countersBad = true;
                        if (source == SourceCounters) { rate = null; rateDays = 0; source = SourceNone; conf = "None"; dispensed = null; }
                    }
                }
            }
            // 2b. no record and no counters: the highest daily snapshot since the last replenishment is the best known load
            DateTime? repLocal = i.LastReplenishmentUtc?.Add(i.NowLocal - i.NowUtc);
            if (loaded == null && repLocal is { } rl)
            {
                var since = i.History.Where(h => h.Unit == u.Unit && h.Denomination == u.Value && h.Day >= rl.Date).ToList();
                // only a snapshot from the replenishment day or the next one, holding more than now, says something about the load: a later one,
                // or the reading just taken, is only what is left
                if (since.Any(h => h.Day <= rl.Date.AddDays(1) && h.Notes > u.Count)) { loaded = Math.Max(u.Count, since.Max(h => h.Notes)); loadedSource = LoadedFromSnapshots; }
            }
            // 3. no counters (the estate run does not read them): loaded minus what is left, over the time since the replenishment. This is the
            //    notes dispensed since then, as the counters would give.
            if (loadedSource == LoadedFromSnapshots) loadedAt = repLocal;
            if (rate == null && loadedSource != LoadedFromCounters && loaded > u.Count && loadedAt is { } r3 && (i.NowLocal - r3).TotalDays >= o.MinUsageDays)
            {
                rateDays = (i.NowLocal - r3).TotalDays;
                rate = (loaded.Value - u.Count) / rateDays; source = SourceLoaded; conf = countersBad ? "Very low" : "Low";
                dispensed ??= loaded.Value - u.Count;
            }
            // 4. only without a usable replenishment window: the unit's own daily snapshots
            if (rate == null)
            {
                var (hr, hd) = HistoryRate(i.History.Where(h => h.Unit == u.Unit && h.Denomination == u.Value), o.MinHistoryDays);
                if (hr.HasValue) { rate = hr; rateDays = hd; source = SourceHistory; conf = hd >= 28 ? "Medium" : "Low"; }
            }
            // 5. the ATM's average amount withdrawn per day, split by the cash each unit holds (rough)
            if (rate == null && i.WithdrawnPerDay is > 0 && u.Value is > 0)
            {
                var total = disp.Sum(x => x.Amount ?? 0);
                if (total > 0) { rate = (double)(i.WithdrawnPerDay.Value * ((u.Amount ?? 0) / total) / u.Value.Value); source = SourceAmounts; conf = "Very low"; }
            }
            // 6. nothing measured yet: the workbook's usage per day for this ATM and note value, shared by the cassettes holding that value
            var sameValue = disp.Where(x => x.Value == u.Value).ToList();
            if (rate == null && i.Workbook?.NotesPerDay(u.Value!.Value, i.PeakDay) is { } wb)
            {
                var held = sameValue.Sum(x => x.Count);
                rate = wb * (held > 0 ? (double)u.Count / held : 1.0 / sameValue.Count); source = SourceWorkbook; conf = "Very low";
                if (rate <= 0) rate = wb / sameValue.Count;   // an empty cassette next to a full one still has usage
            }
            // the workbook's limit is per ATM and note value
            long? max = i.Workbook?.MaxFor(u.Value!.Value) is { } m ? m / sameValue.Count : null;
            // KTC's newest replenishment record lists what was loaded per note value: an empty cassette whose note value it does not list was
            // never loaded (an unused cassette), so it is not "out of cash" and needs no load.
            if (ktcLoads is { Count: > 0 } && ktc == null && u.Count <= o.LowNotes)
            {
                units.Add(new CashUnitForecast(u.Device, u.Unit, u.Type, u.Value, u.Count, u.Amount, null, SourceNone, 0, "None", null, null, StatusNotLoaded, 0, LoadedFromKtc, MaxNotes: max));
                continue;
            }
            rate = rate is { } rr ? Math.Round(rr, 1) : null;   // the stored rate, so a later Rethreshold gives the same days left
            var low = LowFor(o, loaded);
            var left = DaysLeft(u.Count, low, rate, factors, i.NowLocal);
            units.Add(new CashUnitForecast(u.Device, u.Unit, u.Type, u.Value, u.Count, u.Amount, rate, source,
                Math.Round(rateDays, 1), conf, left is { } l0 ? Math.Round(l0, 1) : null, left is { } l1 ? i.NowUtc.AddDays(l1) : null, StatusFor(u.Count, low, left),
                loaded, loadedSource, low, LowRule(o, loaded), dispensed, check, countersBad, max));
        }
        string? countersNote = null;
        if (units.Any(u => u.CountersUnreliable))
        {
            countersNote = $"Counters unreliable: the application's dispensed counters do not match the replenishment record and the cassette counts for {string.Join(", ", units.Where(u => u.CountersUnreliable).Select(u => u.Unit + Den(u.Denomination)))}. The counters are ignored; usage is loaded minus what the cassette holds over the time since the replenishment, with lowered confidence.";
            warnings.Insert(0, countersNote);
        }
        if (units.Any(u => u.Check != null))
            warnings.Add($"Loaded minus dispensed does not match what the cassette holds for: {string.Join(", ", units.Where(u => u.Check != null).Select(u => u.Unit + Den(u.Denomination)))} (see the cassette table).");
        if (units.Any(u => u.Status == StatusNotLoaded))
            warnings.Add($"Cassette(s) {string.Join(", ", units.Where(u => u.Status == StatusNotLoaded).Select(u => u.Unit + Den(u.Denomination)))} hold no notes and KTC's replenishment record does not list their note value, so they are treated as not loaded.");
        if (units.Count > 0 && units.All(u => u.NotesPerDay == null && u.Status != StatusNotLoaded))
            warnings.Add("No usage known yet (no snapshots, counters or withdrawals), so no run-out date can be estimated.");
        if (units.Any(u => u.RateSource == SourceAmounts))
            warnings.Add("Some cassettes use the ATM's withdrawal amounts split by the cash each holds: a rough guess until notes per denomination or daily snapshots are available.");

        if (units.Any(u => u.RateSource == SourceWorkbook))
            warnings.Add("Some cassettes use the usage rates imported from the cash workbook, because the portal has not measured their usage yet.");

        var known = units.Where(u => u.DaysLeft.HasValue).ToList();
        var first = known.OrderBy(u => u.DaysLeft).FirstOrDefault();
        var status = units.Count == 0 ? StatusUnknown : units.OrderBy(u => Rank(u.Status)).First().Status;
        var rated = units.Where(u => u.NotesPerDay.HasValue).ToList();
        var confidence = rated.Count == 0 ? "None" : rated.OrderByDescending(u => ConfidenceRank(u.Confidence)).First().Confidence;
        return new AtmCashForecast(i.AtmId, i.AtmName, i.Client, i.NowUtc, i.LastReplenishmentUtc,
            disp.Sum(u => u.Amount ?? 0), disp.Sum(u => u.Count), units, first?.RunOutUtc, first?.DaysLeft, status, confidence, factors != null,
            Suggest(units, i.NowUtc, o), warnings, factors, ByDenomination(units, o, factors, i.NowLocal, i.NowUtc), StatusReason(units, o), countersNote, stale, foreignCash);
    }

    /// <summary>
    /// The same forecast with another low-cash threshold (o.LowNotes): days left, run-out date and status of each cassette, the ATM's
    /// status and earliest run-out, and the suggested replenishment are recalculated from the stored usage per day, as of when the
    /// forecast was made (<paramref name="generatedLocal"/> = its GeneratedUtc in portal time). Counts, usage and sources do not change.
    /// </summary>
    public static AtmCashForecast Rethreshold(AtmCashForecast f, CashForecastOptions o, DateTime generatedLocal)
    {
        var units = f.Units.Select(u =>
        {
            if (u.Status == StatusNotLoaded) return u;
            var low = LowFor(o, u.Loaded);
            var left = DaysLeft(u.Notes, low, u.NotesPerDay, f.WeekdayFactors, generatedLocal);
            return u with { DaysLeft = left is { } l0 ? Math.Round(l0, 1) : null, RunOutUtc = left is { } l1 ? f.GeneratedUtc.AddDays(l1) : null, Status = StatusFor(u.Notes, low, left), LowNotes = low, LowRule = LowRule(o, u.Loaded) };
        }).ToList();
        var first = units.Where(u => u.DaysLeft.HasValue).OrderBy(u => u.DaysLeft).FirstOrDefault();
        return f with
        {
            Units = units, EarliestRunOutUtc = first?.RunOutUtc, DaysLeft = first?.DaysLeft,
            Status = units.Count == 0 ? StatusUnknown : units.OrderBy(u => Rank(u.Status)).First().Status,
            Suggestion = Suggest(units, f.GeneratedUtc, o),
            Denominations = ByDenomination(units, o, f.WeekdayFactors, generatedLocal, f.GeneratedUtc), StatusReason = StatusReason(units, o)
        };
    }

    /// <summary>
    /// Suggested replenishment when a cassette runs out within HorizonDays: visit BufferDays before the earliest run-out (not before now),
    /// and load each cassette for CoverDays of use plus SafetyStockPct, rounded up to 100 notes and capped at CassetteCapacity.
    /// Cassettes without a usage estimate are loaded as they were last time (the loaded count) or, when that is unknown, filled to capacity.
    /// </summary>
    public static CashReplenishmentSuggestion? Suggest(IReadOnlyList<CashUnitForecast> units, DateTime nowUtc, CashForecastOptions o)
    {
        var first = units.Where(u => u.DaysLeft.HasValue && u.Status != StatusNotLoaded).OrderBy(u => u.DaysLeft).FirstOrDefault();
        if (first == null || first.DaysLeft > o.HorizonDays) return null;
        var visit = Math.Max(0, first.DaysLeft!.Value - o.BufferDays);
        var loads = units.Where(u => u.Status != StatusNotLoaded).Select(u =>
        {
            var known = u.NotesPerDay.HasValue;
            var cap = u.MaxNotes ?? Math.Max(o.CassetteCapacity, u.Loaded ?? 0);   // the ATM's own limit, else the default (or more if it was loaded with more)
            var expected = known ? Math.Max(0, (long)Math.Round(u.Notes - u.NotesPerDay!.Value * visit)) : u.Notes;
            var need = known ? (long)Math.Ceiling(u.NotesPerDay!.Value * o.CoverDays * (1 + o.SafetyStockPct / 100)) : u.Loaded is { } ld ? Math.Min(cap, ld) : cap;
            var target = Math.Min(cap, Math.Max(LowFor(o, u.Loaded) * 2, (long)Math.Ceiling(need / 100.0) * 100));
            return new CashLoadLine(u.Unit, u.Denomination, u.Notes, expected, target, Math.Max(0, target - expected), known);
        }).ToList();
        var reason = first.Notes <= LowFor(o, first.Loaded)
            ? $"Cassette {first.Unit}{Den(first.Denomination)} is at or below its low level of {LowFor(o, first.Loaded):N0} notes now."
            : $"Cassette {first.Unit}{Den(first.Denomination)} is estimated to run out in about {first.DaysLeft:0.#} day(s).";
        return new CashReplenishmentSuggestion(nowUtc.AddDays(visit), reason, loads,
            loads.Sum(l => l.TargetNotes * (l.Denomination ?? 0)), loads.Sum(l => l.AddNotes * (l.Denomination ?? 0)));
    }

    /// <summary>
    /// The cassettes of each note value added up: loaded vs remaining, usage per day and the run-out of the note value (its cassettes together
    /// reach the low-cash level of all of them). Recalculated from the cassette rows, so a new threshold needs no new read.
    /// </summary>
    public static IReadOnlyList<CashDenominationForecast> ByDenomination(IReadOnlyList<CashUnitForecast> units, CashForecastOptions o, double[]? factors, DateTime nowLocal, DateTime nowUtc) =>
        units.Where(u => u.Denomination is > 0 && u.Status != StatusNotLoaded).GroupBy(u => u.Denomination!.Value).OrderBy(g => g.Key).Select(g =>
        {
            var us = g.ToList(); var notes = us.Sum(u => u.Notes); var low = us.Sum(u => LowFor(o, u.Loaded));
            long? loaded = us.All(u => u.Loaded.HasValue) ? us.Sum(u => u.Loaded!.Value) : null;
            double? rate = us.All(u => u.NotesPerDay.HasValue) ? Math.Round(us.Sum(u => u.NotesPerDay!.Value), 1) : null;
            var left = DaysLeft(notes, low, rate, factors, nowLocal);
            var src = string.Join(", ", us.Select(u => u.LoadedSource).Where(s => s != null).Distinct());
            return new CashDenominationForecast(g.Key, us.Count, notes, g.Key * notes, loaded, loaded is { } l ? g.Key * l : null, src.Length > 0 ? src : null,
                loaded is > 0 ? Math.Round(Math.Min(100.0, notes * 100.0 / loaded.Value), 1) : null, rate,
                left is { } l0 ? Math.Round(l0, 1) : null, left is { } l1 ? nowUtc.AddDays(l1) : null, StatusFor(notes, low, left));
        }).ToList();

    /// <summary>One warning when several ATMs share a name (they are separate KTC client records with different ids, so each has its own row).</summary>
    public static string? DuplicateNameWarning(IEnumerable<(string Id, string Name)> atms)
    {
        var dup = atms.Where(a => a.Name.Length > 0).GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).OrderBy(g => g.Key).ToList();
        return dup.Count == 0 ? null
            : $"{dup.Count} ATM name(s) appear more than once: {string.Join("; ", dup.Select(g => $"{g.Key} (ids {string.Join(", ", g.Select(a => a.Id).OrderBy(x => x))})"))}. They are separate KTC client records, each with its own row.";
    }

    private static string Den(decimal? d) => d is { } v ? $" ({v:0.##})" : "";

    /// <summary>
    /// Compares, per note value: notes in the cash units now (XFS) with the notes in the cassettes on the latest EJ counter report,
    /// when the report is within <paramref name="tolerance"/> of the cash unit time; and notes dispensed since the reset by the
    /// transactions (application counters) with the EJ report's dispensed notes, when the reset and the report's LAST CLEARED are
    /// within the tolerance. Anything else is "Not comparable" with the reason.
    /// </summary>
    public static CashReconciliation Reconcile(IReadOnlyList<CashUnitLevel> units, IReadOnlyList<NotesByDenomination>? app, DateTime? appResetUtc,
        EjCounterReport? ej, DateTime? ejReportUtc, DateTime? ejLastClearedUtc, long? xfsDispensedTotal, TimeSpan tolerance)
    {
        var disp = OncePerCassette(units.Where(IsDispensing).ToList()).Units;
        var xfsTime = disp.Select(u => u.UpdatedUtc).Where(t => t.HasValue).DefaultIfEmpty().Max();
        var appVals = app?.Where(a => a.Value is > 0).ToList() ?? new();
        var ejTypes = ej?.Types.Where(t => t.Denomination is > 0).ToList() ?? new();
        static bool Close(DateTime? a, DateTime? b, TimeSpan tol) => a.HasValue && b.HasValue && (a.Value - b.Value).Duration() <= tol;
        var notesComparable = ej != null && Close(ejReportUtc, xfsTime, tolerance);
        var dispComparable = ej != null && app != null && Close(appResetUtc, ejLastClearedUtc, tolerance);

        var notes = new List<string>();
        if (ej == null) notes.Add("No EJ counter report in the EJ read (the ATM prints one when it restarts), so only the XFS and application figures are shown.");
        else
        {
            if (!notesComparable) notes.Add(ejReportUtc == null || xfsTime == null
                ? "Notes in cassettes: the EJ report or the cash unit time is missing, so they are not compared."
                : $"Notes in cassettes: the EJ report ({ejReportUtc:yyyy-MM-dd HH:mm} UTC) and the cash units ({xfsTime:yyyy-MM-dd HH:mm} UTC) are more than {tolerance.TotalMinutes:0} minutes apart, so they are not compared.");
            if (app == null) notes.Add("Notes dispensed: the application counters (notes per transaction) were not read, so they are not compared.");
            else if (!dispComparable) notes.Add(appResetUtc == null || ejLastClearedUtc == null
                ? "Notes dispensed: the reset time or the EJ LAST CLEARED time is missing, so they are not compared."
                : $"Notes dispensed: the application counters count from {appResetUtc:yyyy-MM-dd HH:mm} UTC and the EJ report from {ejLastClearedUtc:yyyy-MM-dd HH:mm} UTC (LAST CLEARED), more than {tolerance.TotalMinutes:0} minutes apart, so they are not compared.");
        }

        var denoms = disp.Select(u => u.Value!.Value).Concat(appVals.Select(a => a.Value!.Value)).Concat(ejTypes.Select(t => t.Denomination!.Value)).Distinct().OrderBy(d => d).ToList();
        var rows = new List<CashReconRow>();
        foreach (var d in denoms)
        {
            var xu = disp.Where(u => u.Value == d).ToList(); var et = ejTypes.Where(t => t.Denomination == d).ToList(); var ap = appVals.Where(a => a.Value == d).ToList();
            long? xfs = xu.Count > 0 ? xu.Sum(u => u.Count) : null;
            long? ejN = et.Count > 0 && et.Any(t => t.Cassette.HasValue) ? et.Sum(t => t.Cassette ?? 0) : null;
            long? apD = ap.Count > 0 ? ap.Sum(a => a.NotesDispensed) : null;
            long? ejD = et.Count > 0 && et.Any(t => t.Dispensed.HasValue) ? et.Sum(t => t.Dispensed ?? 0) : null;
            var checks = new List<(bool Same, string Text)>();
            if (notesComparable && xfs.HasValue && ejN.HasValue) checks.Add((xfs == ejN, xfs == ejN ? $"notes in cassette {xfs:N0} on both" : $"notes in cassette XFS {xfs:N0} vs EJ {ejN:N0} ({Math.Abs(xfs.Value - ejN.Value):N0} apart)"));
            if (dispComparable && apD.HasValue && ejD.HasValue) checks.Add((apD == ejD, apD == ejD ? $"dispensed {apD:N0} on both" : $"dispensed application {apD:N0} vs EJ {ejD:N0} ({Math.Abs(apD.Value - ejD.Value):N0} apart)"));
            var status = checks.Count == 0 ? NotComparable : checks.All(c => c.Same) ? Match : Differs;
            var detail = checks.Count == 0
                ? (xfs.HasValue ? "" : "no XFS cash unit with this value; ") + (ejN.HasValue || ejD.HasValue ? "" : "not on the EJ report; ") + (apD.HasValue ? "" : "no application count; ") + "nothing to compare at the same time"
                : string.Join("; ", checks.Select(c => c.Text));
            rows.Add(new CashReconRow(d, xfs, ejN, apD, ejD, status, detail.TrimEnd(' ', ';')));
        }
        var overall = rows.Any(r => r.Status == Differs) ? Differs : rows.Any(r => r.Status == Match) ? Match : NotComparable;
        return new CashReconciliation(appResetUtc, ejReportUtc, ejLastClearedUtc, xfsTime, xfsDispensedTotal,
            app?.Sum(a => a.NotesDispensed), ej?.NotesDispensed, rows, overall, notes);
    }

    /// <summary>
    /// Actual cash per portal-local day from successful customer transactions (CounterRules decides what counts): cash withdrawals,
    /// cash deposits and cheque deposits, with their amounts.
    /// </summary>
    public static List<CashDailyPoint> Daily(IEnumerable<TransactionDto> tx, Func<DateTime, DateTime> toLocal, DateTime todayLocal, string currency = "AED")
    {
        const string W = "Cash withdrawals", D = "Cash deposits", C = "Cheque deposits";
        return CleanCash(tx, currency).Where(t => t.Success && !CounterRules.IsSupervisorType(t.Type))
            .Select(t => (Day: toLocal(t.TimeUtc).Date, Names: CounterRules.CountersFor(t).ToList(), t.Amount))
            .Where(x => x.Names.Contains(W) || x.Names.Contains(D) || x.Names.Contains(C))
            .GroupBy(x => x.Day).OrderBy(g => g.Key)
            .Select(g => new CashDailyPoint(g.Key,
                g.Count(x => x.Names.Contains(W)), g.Where(x => x.Names.Contains(W)).Sum(x => x.Amount ?? 0),
                g.Count(x => x.Names.Contains(D)), g.Where(x => x.Names.Contains(D)).Sum(x => x.Amount ?? 0),
                g.Key >= todayLocal,
                g.Count(x => x.Names.Contains(C)), g.Where(x => x.Names.Contains(C)).Sum(x => x.Amount ?? 0))).ToList();
    }

    /// <summary>Cash withdrawals per local day and hour of one ATM's transactions.</summary>
    public static List<(DateTime Day, int Hour, int Withdrawals, decimal Amount)> Hourly(IEnumerable<TransactionDto> tx, Func<DateTime, DateTime> toLocal, string currency = "AED") =>
        CleanCash(tx, currency).Where(t => t.Success && !CounterRules.IsSupervisorType(t.Type) && CounterRules.CountersFor(t).Contains("Cash withdrawals"))
            .Select(t => (L: toLocal(t.TimeUtc), t.Amount)).GroupBy(x => (x.L.Date, x.L.Hour))
            .Select(g => (g.Key.Date, g.Key.Hour, g.Count(), g.Sum(x => x.Amount ?? 0))).OrderBy(x => x.Date).ThenBy(x => x.Hour).ToList();

    /// <summary>
    /// Share of daily demand per local hour (sums to 1) from observed hourly withdrawal counts, shrunk towards <paramref name="prior"/>:
    /// with few observations the prior dominates; <paramref name="priorWeight"/> is the number of withdrawals the prior is worth.
    /// </summary>
    public static double[] HourShape(IReadOnlyList<double> observed, double[] prior, double priorWeight = 200)
    {
        var total = observed.Sum(); var psum = prior.Sum();
        var r = new double[24];
        for (int h = 0; h < 24; h++) r[h] = observed[h] + priorWeight * prior[h] / psum;
        var s = r.Sum(); return r.Select(x => x / s).ToArray();
    }
}
