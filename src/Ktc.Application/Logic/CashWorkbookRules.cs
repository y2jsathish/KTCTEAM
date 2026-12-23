using System.Globalization;
using Ktc.Application.Models;

namespace Ktc.Application.Logic;

/// <summary>One data row of the workbook's Machines sheet: cell values keyed by column header.</summary>
public record CashWorkbookRow(int Number, IReadOnlyDictionary<string, object?> Cells);
public record CashWorkbookAtm(string AtmId, string AtmName, CashAtmData Data);

/// <summary>Checks the workbook rows and matches each to exactly one portal ATM by name. Pure; a row that cannot be read safely is rejected with a reason.</summary>
public static class CashWorkbookRules
{
    public const string LocationCol = "Location", EmirateCol = "Emirate";
    public const string NeverCol = "Never order (Y)", AlwaysCol = "Always add (Y)", SlotCol = "Default remark";
    public const string Name = "ATM ID", Normal = "Trend: usage/day normal (AED)", Peak = "Trend: usage/day peak (AED)";
    public static readonly (int Value, string Mix, string Max)[] Notes =
    {
        (100, "Trend: mix 100", "Max 100 notes"), (500, "Trend: mix 500", "Max 500 notes"), (1000, "Trend: mix 1000", "Max 1000 notes"),
    };
    /// <summary>How ATM names are compared.</summary>
    public static string Clean(string s) => s.Replace('\u00a0', ' ').Trim().ToUpperInvariant();
    public static IEnumerable<string> Headers => new[] { Name, LocationCol, EmirateCol, SlotCol, NeverCol, AlwaysCol, Normal, Peak }.Concat(Notes.SelectMany(n => new[] { n.Mix, n.Max }));

    public static (List<CashWorkbookAtm> Atms, CashWorkbookImportResult Result) Read(IReadOnlyList<CashWorkbookRow> rows, IReadOnlyList<(string Id, string Name)> portal, IReadOnlyList<string>? tgNames = null)
    {
        var byName = portal.GroupBy(p => Clean(p.Name)).ToDictionary(g => g.Key, g => g.Select(p => p.Id).Distinct().ToList());
        var tg = (tgNames ?? Array.Empty<string>()).Select(Clean).ToHashSet();
        var atms = new List<CashWorkbookAtm>(); var issues = new List<CashWorkbookIssue>(); var seen = new HashSet<string>();
        int read = 0, rejected = 0;
        foreach (var row in rows)
        {
            var name = Convert.ToString(row.Cells.GetValueOrDefault(Name), CultureInfo.InvariantCulture)?.Trim() ?? "";
            if (name.Length == 0) continue;
            read++;
            var errors = new List<string>(); var key = Clean(name);
            var ids = byName.GetValueOrDefault(key);
            if (!seen.Add(key)) errors.Add("Listed more than once in the workbook; only the first row is used.");
            else if (ids == null) errors.Add("No portal ATM has this name.");
            else if (ids.Count > 1) errors.Add($"The portal has {ids.Count} ATMs with this name (ids {string.Join(", ", ids.Order())}), so the row cannot be matched.");

            double? Number(string col)
            {
                var v = row.Cells.GetValueOrDefault(col);
                if (v == null || v is string e && e.Trim().Length == 0) return null;
                if (v is double d && double.IsFinite(d) && d >= 0) return d;
                if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var p) && double.IsFinite(p) && p >= 0) return p;
                errors.Add($"'{col}' must be a number of 0 or more, not '{v}'.");
                return null;
            }
            var normal = Number(Normal); var peak = Number(Peak);
            var mix = new Dictionary<int, double>(); var max = new Dictionary<int, int>();
            foreach (var (value, mixCol, maxCol) in Notes)
            {
                if (Number(mixCol) is { } share) { if (share > 1) errors.Add($"'{mixCol}' must be between 0 and 1."); else mix[value] = share; }
                if (Number(maxCol) is { } n) { if (n != Math.Floor(n) || n > 100_000) errors.Add($"'{maxCol}' must be a whole number of notes."); else max[value] = (int)n; }
            }
            if (normal > 1_000_000_000 || peak > 1_000_000_000) errors.Add("Usage per day is implausibly large.");
            if ((normal > 0 || peak > 0) && Math.Abs(mix.Values.Sum() - 1) > 0.02) errors.Add($"The note mix adds up to {mix.Values.Sum():0.###}, not 1.");
            bool Flag(string col)
            {
                var t = Convert.ToString(row.Cells.GetValueOrDefault(col), CultureInfo.InvariantCulture)?.Trim().ToUpperInvariant() ?? "";
                if (t is not ("" or "Y" or "N")) errors.Add($"'{col}' must be Y or empty.");
                return t == "Y";
            }
            var never = Flag(NeverCol); var always = Flag(AlwaysCol);
            if (never && always) errors.Add("An ATM cannot be both 'never order' and 'always add'.");
            var slot = Convert.ToString(row.Cells.GetValueOrDefault(SlotCol), CultureInfo.InvariantCulture)?.Trim();
            if (slot?.Length > 100) slot = slot[..100];
            string? Text(string col, int max)
            {
                var t = Convert.ToString(row.Cells.GetValueOrDefault(col), CultureInfo.InvariantCulture)?.Replace('\u00a0', ' ').Trim();
                return string.IsNullOrEmpty(t) ? null : t.Length > max ? t[..max] : t;
            }
            if (errors.Count > 0) { rejected++; issues.AddRange(errors.Select(e => new CashWorkbookIssue(row.Number, name, true, e))); continue; }
            if (normal == null) { peak = null; issues.Add(new(row.Number, name, false, "No usage rate; only the note limits are imported.")); }
            atms.Add(new CashWorkbookAtm(ids![0], name, new CashAtmData((decimal?)normal, (decimal?)peak, mix, max)
                { NeverOrder = never, AlwaysAdd = always, IsTg = tg.Contains(key), Location = Text(LocationCol, 200), Emirate = Text(EmirateCol, 100), DeliverySlot = string.IsNullOrEmpty(slot) ? null : slot }));
        }
        var matched = atms.Select(a => a.AtmId).ToHashSet();
        return (atms, new CashWorkbookImportResult(false, read, atms.Count, rejected, atms.Count(a => a.Data.NormalDailyAed > 0),
            portal.Select(p => p.Id).Distinct().Count(id => !matched.Contains(id)), issues));
    }
}
