using ClosedXML.Excel;
using Ktc.Application.CashPlan;
using Ktc.Application.Models;

namespace Ktc.Tests;

public class CashOrderRuleTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);   // order date 16 Dec, not a peak day
    private static readonly CashAtmData Data = new(200_000m, 300_000m, new Dictionary<int, double> { [100] = 0.2, [500] = 0.8 }, new Dictionary<int, int> { [100] = 3000, [500] = 2000 });

    // these cases follow the workbook's own arithmetic, so they opt in to its rates
    private static ForecastingSettings Workbook() => new() { OrderRule = OrderRules.Workbook, Workbook = new() { Usage = "Workbook" } };

    private static AtmPlan Plan(ForecastingSettings s, CashAtmData? wb, int notes100, int notes500, long? loaded100 = 3000, long? loaded500 = 2000)
    {
        var states = new[]
        {
            new AtmDenomState(100, notes100, 5000, loaded100, new double[14], false),
            new AtmDenomState(500, notes500, 5000, loaded500, new double[14], false),
        };
        var rule = AtmRules.For(s, wb, states, Now.AddDays(-2), Now, Now);
        return ReplenishmentPlanner.PlanAtm(new PlanInput
        {
            AtmId = "1", Settings = s, AsOfUtc = Now, Rule = rule.Apply, FillBaseValue = rule.FillBaseValue, ForceTrigger = rule.Forced,
            Denominations = states.Select(d => new DenomInput { Denomination = d.Denomination, CurrentNotes = d.Current, CapacityNotes = d.Capacity, DailyMean = d.DailyNotes }).ToList(),
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Under_the_workbook_rule_a_low_neighbour_is_a_hint_and_not_an_order(bool neverOrder)
    {
        var s = Workbook();
        PlanInput Atm(string id, int notes100, bool never)
        {
            var states = new[] { new AtmDenomState(100, notes100, 5000, 3000, new double[14], false), new AtmDenomState(500, id == "1" ? 800 : 940, 5000, 2000, new double[14], false) };
            var rule = AtmRules.For(s, Data with { NeverOrder = never }, states, Now.AddDays(-2), Now, Now);
            return new PlanInput
            {
                AtmId = id, AtmName = "ATM-" + id, SiteId = "site", Settings = s, AsOfUtc = Now, Rule = rule.Apply, FillBaseValue = rule.FillBaseValue, NoSameSiteAddOn = rule.NoSameSite, NeverOrder = never,
                Denominations = states.Select(d => new DenomInput { Denomination = d.Denomination, CurrentNotes = d.Current, CapacityNotes = d.Capacity, DailyMean = d.DailyNotes }).ToList(),
            };
        }
        // ATM-1 is at 42% and ordered; ATM-2 is at 48%: above the order threshold, within the same-site one
        var fleet = ReplenishmentPlanner.PlanFleet(new[] { Atm("1", 1500, false), Atm("2", 1540, neverOrder) });
        var visit = Assert.Single(fleet.Visits);
        Assert.Equal("1", visit.AtmId);
        Assert.Equal(!neverOrder, visit.Comments.Any(c => c.StartsWith("Same-site hint: ATM-2")));
    }

    [Fact]
    public void By_default_imported_rates_and_mix_do_not_feed_forecasts_but_limits_and_marks_stay()
    {
        Assert.Equal("Portal", new ForecastingSettings().Workbook.Usage);
        var kept = (Data with { NeverOrder = true }).ForUsage(new ForecastingSettings().Workbook.Usage);
        Assert.Null(kept.NotesPerDay(100, false));
        Assert.Null(kept.NormalDailyAed);
        Assert.Equal((3000, true), (kept.MaxFor(100)!.Value, kept.NeverOrder));
        Assert.Same(Data, Data.ForUsage("workbook"));
    }

    [Fact]
    public void Workbook_rule_orders_at_45_percent_of_the_last_load()
    {
        var p = Plan(Workbook(), Data, 1500, 800);          // AED 550,000 of 1,300,000 = 42%
        Assert.True(p.NeedsVisit);
        Assert.Equal(42.3m, p.CurrentPct);
        // 2 normal days x 200,000 / 75% = 533,333 AED: 20% as AED100 (clamped to the minimum 1,500), 80% as AED500
        Assert.Equal((1500, 900), (p.Denoms[0].LoadNotes, p.Denoms[1].LoadNotes));
        Assert.Contains(p.Comments, c => c.StartsWith("Workbook rule: At 42.3% now. Evening Replenishment"));
        Assert.Equal(new DateTime(2026, 12, 16, 14, 0, 0), p.VisitStartUtc);   // 18:00 in Dubai
    }

    [Fact]
    public void Workbook_rule_leaves_a_well_filled_atm_alone_and_asks_for_a_check_without_a_last_load()
    {
        Assert.False(Plan(Workbook(), Data, 3000, 1900).NeedsVisit);
        var rule = AtmRules.For(Workbook(), Data, new[] { new AtmDenomState(100, 10, 5000, null, new double[14], false) }, null, Now, Now);
        Assert.Contains("No confirmed load", rule.Check);
        Assert.False(Plan(Workbook(), Data, 10, 10, null, null).NeedsVisit);
    }

    [Theory]
    [InlineData(OrderRules.Planner)] [InlineData(OrderRules.Workbook)]
    public void Never_order_wins_under_both_rules(string orderRule)
    {
        var p = Plan(new ForecastingSettings { OrderRule = orderRule }, Data with { NeverOrder = true, IsTg = true }, 10, 10);
        Assert.False(p.NeedsVisit);
        Assert.Contains("TG machine.", p.Comments);
    }

    [Theory]
    [InlineData(OrderRules.Planner)] [InlineData(OrderRules.Workbook)]
    public void Always_add_orders_an_atm_that_would_otherwise_wait(string orderRule)
    {
        var s = new ForecastingSettings { OrderRule = orderRule };
        Assert.True(Plan(s, Data with { AlwaysAdd = true }, 2400, 1500).NeedsVisit == (orderRule == OrderRules.Workbook) || orderRule == OrderRules.Planner);
    }

    [Fact]
    public void Settings_resolve_global_then_client_then_atm()
    {
        var s = SettingsMerge.Resolve("""{"clients":{"Bank A":{"orderRule":"Workbook","currentFillTriggerPct":40}},"atms":{"7":{"currentFillTriggerPct":30}}}""");
        Assert.Same(s, SettingsMerge.ForAtm(s, "Bank B", "1"));
        Assert.Equal((OrderRules.Workbook, 40d), (SettingsMerge.ForAtm(s, "bank a", "1").OrderRule, SettingsMerge.ForAtm(s, "bank a", "1").CurrentFillTriggerPct));
        Assert.Equal((OrderRules.Workbook, 30d), (SettingsMerge.ForAtm(s, "Bank A", "7").OrderRule, SettingsMerge.ForAtm(s, "Bank A", "7").CurrentFillTriggerPct));
    }

    /// <summary>
    /// Feeds the rule the workbook's own inputs and compares with the workbook's own results, row by row. The workbook holds real ATM data,
    /// so it is not in the repository: set CASH_WORKBOOK to its path to run this.
    /// </summary>
    [Fact]
    public void Rule_reproduces_the_workbook_when_it_is_available()
    {
        var path = Environment.GetEnvironmentVariable("CASH_WORKBOOK");
        if (string.IsNullOrEmpty(path)) return;
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Machines"); var load = wb.Worksheet("Current Load");
        var orderDate = DateOnly.FromDateTime(wb.Worksheet("Logics").Cell("B3").CachedValue.GetDateTime());
        var s = Workbook(); var rows = 0; var orders = 0; var bad = new List<string>();
        for (var r = 2; r <= ws.LastRowUsed()!.RowNumber(); r++)
        {
            XLCellValue V(string c) { var x = ws.Cell(c + r); return x.HasFormula ? x.CachedValue : x.Value; }
            double? N(string c) => V(c).IsNumber ? V(c).GetNumber() : V(c).IsDateTime ? V(c).GetDateTime().ToOADate() : null;
            string T(string c) => V(c).IsBlank ? "" : V(c).ToString().Trim();
            DateTime? D(string c) => V(c).IsDateTime ? V(c).GetDateTime() : N(c) is { } d ? DateTime.FromOADate(d) : null;
            if (T("A") == "") continue;
            rows++;
            var max = new Dictionary<int, int>();
            foreach (var (c, den) in new[] { ("N", 1000), ("O", 500), ("P", 100) }) if (N(c) is { } m) max[den] = (int)m;
            var mix = new Dictionary<int, double> { [1000] = N("K") ?? 0, [500] = N("L") ?? 0, [100] = N("M") ?? 0 };
            var (w, cover, peakDays, coverAed) = WorkbookOrderRule.UsageFromPrior((decimal?)N("I"), (decimal?)N("J"), mix, orderDate, s.CoverageDays, s.Peak.InSalaryWindow);
            Dictionary<int, int>? baseNotes = null;
            if (N("AM") is > 0 and { } row)
                baseNotes = new[] { ("C", 100), ("D", 500), ("E", 1000) }.ToDictionary(x => x.Item2, x => load.Cell(x.Item1 + (int)row).Value is var v && v.IsNumber ? (int)v.GetNumber() : 0);
            var d = WorkbookOrderRule.Evaluate(new WorkbookRuleInput
            {
                AtmId = T("A"), NeverOrder = T("G").ToUpperInvariant() == "Y", AlwaysAdd = T("H").ToUpperInvariant() == "Y",
                PositionAtUtc = D("R"), RemainingAed = (decimal?)N("S"), BaselineLoadedAtUtc = D("T"), BaselineAed = (decimal?)N("U"), BaselineNotes = baseNotes,
                MaxNotes = max, UsageOrderDayAed = w, UsageToOrderDayEndAed = w, CoverDemandNotes = cover, CoverDemandAed = coverAed, PeakDaysInCover = peakDays,
                DefaultDeliverySlot = T("E"),
            }, s);
            if (d.Status != T("Z")) { bad.Add($"row {r}: status {d.Status} vs {T("Z")}"); continue; }
            if (!d.IsOrder) continue;
            orders++;
            foreach (var (c, den) in new[] { ("AF", 1000), ("AG", 500), ("AH", 100) })
            {
                int? got = d.LoadNotes.TryGetValue(den, out var g) ? g : null;
                if ((int?)N(c) != got) bad.Add($"row {r}: {c} {got} vs {N(c)}");
            }
            if (T("AJ") != (d.DeliverySlot ?? "")) bad.Add($"row {r}: slot {d.DeliverySlot} vs {T("AJ")}");
        }
        Console.WriteLine($"workbook rows {rows}, orders {orders}, mismatches {bad.Count}");
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "cash-workbook-parity.txt"), $"rows {rows}, orders {orders}, mismatches {bad.Count}\n{string.Join('\n', bad.Take(30))}");
        Assert.Empty(bad);
        Assert.True(orders > 0);
    }
}
