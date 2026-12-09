using FluentAssertions;
using Ktc.Application.CashPlan;
using Xunit;

namespace Ktc.Tests.CashPlan;

public class CalendarTests
{
    [Theory]
    [InlineData("2026-03-25", true)] [InlineData("2026-04-10", true)] [InlineData("2026-04-11", false)] [InlineData("2026-03-24", false)] [InlineData("2026-01-02", true)]
    public void Salary_window_wraps_month_end(string date, bool expected) =>
        new CalendarModel(new PeakSettings()).Flags(DateOnly.Parse(date)).Salary.Should().Be(expected);

    [Fact]
    public void Eid_and_ramadan_are_detected_from_islamic_calendar()
    {
        var cal = new CalendarModel(new PeakSettings());
        // Eid al-Fitr 1446 AH = 30 March 2025 (Umm al-Qura), Ramadan 1446 began 1 March 2025
        cal.Flags(new DateOnly(2025, 3, 30)).Eid.Should().BeTrue();
        cal.Flags(new DateOnly(2025, 3, 10)).Ramadan.Should().BeTrue();
        cal.Flags(new DateOnly(2025, 5, 20)).Ramadan.Should().BeFalse();
    }

    [Fact]
    public void National_day_and_weekend_adjacent_holiday_make_a_long_weekend()
    {
        var cal = new CalendarModel(new PeakSettings());
        cal.Flags(new DateOnly(2026, 12, 2)).Holiday.Should().BeTrue();   // Wednesday
        cal.Flags(new DateOnly(2026, 12, 5)).Weekend.Should().BeTrue();   // Saturday
        // a manually entered event is honoured
        var withEvent = new CalendarModel(new PeakSettings(), new[] { new CalendarEvent { Type = CalendarEventType.SchoolHoliday, StartDate = new(2026, 7, 1), EndDate = new(2026, 8, 31) } });
        withEvent.Flags(new DateOnly(2026, 7, 15)).School.Should().BeTrue();
    }
}

public class SettingsTests
{
    [Fact]
    public void Region_and_atm_overrides_merge_over_global_without_losing_other_keys()
    {
        var s = SettingsMerge.Resolve("{\"currentFillTriggerPct\":50}", "{\"peak\":{\"salaryMultiplier\":1.4}}", "{\"coverageDays\":3}");
        s.CurrentFillTriggerPct.Should().Be(50);
        s.Peak.SalaryMultiplier.Should().Be(1.4);
        s.Peak.EidMultiplier.Should().Be(1.5);          // untouched default inside the same object
        s.CoverageDays.Should().Be(3);
        s.ProjectedRemainingTriggerPct.Should().Be(20);
    }
    [Fact] public void Safety_factor_matches_normal_quantiles() { Stats.NormInv(0.975).Should().BeApproximately(1.96, 0.01); Stats.NormInv(0.5).Should().BeApproximately(0, 1e-6); }
}

public class LoadingDetectorTests
{
    [Fact]
    public void Detects_load_from_remaining_and_dispensed_counters()
    {
        var prev = new[] { new DenomReading(100, 400, 10_000), new DenomReading(500, 900, 5_000) };
        var cur = new[] { new DenomReading(100, 2300, 10_100), new DenomReading(500, 880, 5_020) };   // 100: +1900 remaining, 100 dispensed => 2000 loaded; 500 only dispensed
        var loads = LoadingDetector.Detect(prev, cur, 100);
        loads.Should().ContainSingle(l => l.Denomination == 100 && l.NotesLoaded == 2000);
    }
    [Fact]
    public void Counter_reset_is_handled()
    {
        var loads = LoadingDetector.Detect(new[] { new DenomReading(100, 300, 50_000) }, new[] { new DenomReading(100, 2700, 20) }, 100);
        loads.Single().NotesLoaded.Should().Be(2420);   // counter reset: 20 notes dispensed since reset
    }
    [Fact] public void Reconciliation_flags_variance_over_tolerance() =>
        LoadingDetector.Reconcile(100, 2000, 600, 1300, 3).OutOfTolerance.Should().BeTrue();   // expected 1400, actual 1300 => 5%
}

public class PlannerTests
{
    static readonly DateTime Now = new(2026, 12, 9, 6, 0, 0, DateTimeKind.Utc);    // 10:00 Dubai, Wednesday
    static PlanInput Make(double fill100, double fill500, double fill1000, double daily100 = 400, double daily500 = 150, double daily1000 = 40, ForecastingSettings? s = null, string id = "A1", string site = "S1")
    {
        double[] Daily(double v) => Enumerable.Repeat(v, 14).ToArray();
        return new PlanInput
        {
            AtmId = id, SiteId = site, Region = "Dubai", Settings = s ?? new ForecastingSettings(), AsOfUtc = Now, Latitude = 25.2, Longitude = 55.3, Confidence = 80,
            Denominations = new[]
            {
                new DenomInput { Denomination = 100, CapacityNotes = 3000, CurrentNotes = (int)(3000 * fill100), DailyMean = Daily(daily100), Sigma = daily100 * 0.1 },
                new DenomInput { Denomination = 500, CapacityNotes = 2500, CurrentNotes = (int)(2500 * fill500), DailyMean = Daily(daily500), Sigma = daily500 * 0.1 },
                new DenomInput { Denomination = 1000, CapacityNotes = 2500, CurrentNotes = (int)(2500 * fill1000), DailyMean = Daily(daily1000), Sigma = daily1000 * 0.1 },
            }
        };
    }

    [Fact]
    public void Healthy_atm_needs_no_visit()
    {
        var p = ReplenishmentPlanner.PlanAtm(Make(0.9, 0.9, 0.9));
        p.NeedsVisit.Should().BeFalse(); p.LoadAmount.Should().Be(0); p.CurrentPct.Should().BeGreaterThan(80);
    }

    [Fact]
    public void Rule3_current_fill_at_or_below_45_triggers()
    {
        var p = ReplenishmentPlanner.PlanAtm(Make(0.4, 0.4, 0.4, 20, 8, 2));
        p.TriggerFill45.Should().BeTrue(); p.NeedsVisit.Should().BeTrue();
    }

    [Fact]
    public void Rule2_projected_remaining_at_or_below_20_triggers_even_if_current_is_above_45()
    {
        // 55% now, demand burns ~25% of capacity per day => ~5% left at end of next day
        var s = new ForecastingSettings();
        var p = ReplenishmentPlanner.PlanAtm(Make(0.55, 0.55, 0.55, 750, 625, 625, s));
        p.TriggerFill45.Should().BeFalse(); p.TriggerProjected20.Should().BeTrue(); p.NeedsVisit.Should().BeTrue();
    }

    [Fact]
    public void Aed100_load_respects_min_and_max_and_bundles()
    {
        var p = ReplenishmentPlanner.PlanAtm(Make(0.10, 0.2, 0.2, 800, 100, 30));
        var d100 = p.Denoms.Single(d => d.Denomination == 100);
        d100.LoadNotes.Should().BeInRange(1500, 3000); (d100.LoadNotes % 100).Should().Be(0);
    }

    [Fact]
    public void Load_never_exceeds_configured_max_fill()
    {
        var s = new ForecastingSettings();
        var p = ReplenishmentPlanner.PlanAtm(Make(0.05, 0.05, 0.05, 1500, 1200, 1200, s));
        foreach (var (d, cap) in p.Denoms.Zip(new[] { 3000, 2500, 2500 })) d.LoadNotes.Should().BeLessThanOrEqualTo((int)(cap * s.MaxFillPct / 100));   // load is sized against what will be left at the visit, never above max fill
    }

    [Fact]
    public void Priority_follows_hours_to_cashout()
    {
        // AED100 cassette nearly empty and burning fast => cashout inside 12h
        var p = ReplenishmentPlanner.PlanAtm(Make(0.03, 0.9, 0.9, 1200, 10, 5));
        p.HoursToCashout.Should().BeLessThan(12); p.Priority.Should().Be(Priority.P1); p.Risk.Should().Be(RiskLevel.Critical);
        var slow = ReplenishmentPlanner.PlanAtm(Make(0.35, 0.9, 0.9, 150, 10, 5));
        slow.Priority.Should().NotBe(Priority.P1);
    }

    [Fact]
    public void Visit_is_inside_operating_hours_and_after_minimum_lead_time()
    {
        var p = ReplenishmentPlanner.PlanAtm(Make(0.1, 0.3, 0.3, 500, 100, 20));
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai");
        var local = TimeZoneInfo.ConvertTimeFromUtc(p.VisitStartUtc!.Value, tz);
        local.Hour.Should().BeInRange(7, 19);
        p.VisitStartUtc.Should().BeOnOrAfter(Now.AddHours(3));
    }

    [Fact]
    public void Same_site_atm_at_or_below_50_is_added_when_neighbour_is_visited()
    {
        var needy = Make(0.1, 0.1, 0.1, 400, 100, 30, id: "A1", site: "S1");
        var neighbour = Make(0.48, 0.48, 0.48, 100, 30, 10, id: "A2", site: "S1");          // above 45, below 50, fine for rules 2 and 3
        var far = Make(0.48, 0.48, 0.48, 100, 30, 10, id: "A3", site: "S2");
        var fleet = ReplenishmentPlanner.PlanFleet(new[] { needy, neighbour, far });
        fleet.All.Single(p => p.AtmId == "A2").NeedsVisit.Should().BeTrue();
        fleet.All.Single(p => p.AtmId == "A2").IsSameSiteAddOn.Should().BeTrue();
        fleet.All.Single(p => p.AtmId == "A3").NeedsVisit.Should().BeFalse();
        fleet.Trips.Should().ContainSingle();                                                   // the two same-site ATMs share a stop
        fleet.Trips[0].DistinctSites.Should().Be(1);
    }

    [Fact]
    public void Manual_overrides_exclude_force_and_set_loads()
    {
        var a = Make(0.1, 0.1, 0.1, 400, 100, 30, id: "A1");
        var b = Make(0.95, 0.95, 0.95, 50, 10, 5, id: "B1", site: "S9");
        var ov = new Dictionary<string, List<ReplenishmentPlanner.OverrideInfo>>
        {
            ["A1"] = new() { new(OverrideType.SetLoad, new Dictionary<int, int> { [100] = 1800, [500] = 0, [1000] = 0 }, null, null, "CIT truck capacity") },
            ["B1"] = new() { new(OverrideType.ForceInclude, null, null, null, "customer event") },
        };
        var fleet = ReplenishmentPlanner.PlanFleet(new[] { a, b }, ov);
        var pa = fleet.All.Single(p => p.AtmId == "A1");
        pa.Denoms.Single(d => d.Denomination == 100).LoadNotes.Should().Be(1800); pa.IsManualOverride.Should().BeTrue();
        fleet.All.Single(p => p.AtmId == "B1").IsManualOverride.Should().BeTrue();
        var excluded = ReplenishmentPlanner.PlanFleet(new[] { a }, new Dictionary<string, List<ReplenishmentPlanner.OverrideInfo>> { ["A1"] = new() { new(OverrideType.Exclude, null, null, null, "ATM under maintenance") } });
        excluded.Visits.Should().BeEmpty();
    }

    [Fact]
    public void Settings_changes_change_decisions_without_code_changes()
    {
        var input = Make(0.5, 0.5, 0.5, 20, 8, 2);
        ReplenishmentPlanner.PlanAtm(input).TriggerFill45.Should().BeFalse();
        ReplenishmentPlanner.PlanAtm(Make(0.5, 0.5, 0.5, 20, 8, 2, SettingsMerge.Resolve("{\"currentFillTriggerPct\":55}"))).TriggerFill45.Should().BeTrue();
    }

    [Fact]
    public void Trips_group_by_region_and_respect_stop_limit()
    {
        var s = SettingsMerge.Resolve("{\"trips\":{\"maxStopsPerTrip\":3}}");
        var inputs = Enumerable.Range(0, 7).Select(i => Make(0.1, 0.1, 0.1, 400, 100, 30, s, id: "X" + i, site: "SITE" + i)).ToList();
        var fleet = ReplenishmentPlanner.PlanFleet(inputs);
        fleet.Trips.Count.Should().Be(3); fleet.Trips.All(t => t.DistinctSites <= 3).Should().BeTrue();
        fleet.Trips.Sum(t => t.Stops.Count).Should().Be(7);
    }
}

public class AlertAndHealthTests
{
    [Fact]
    public void Health_score_is_bounded_and_drops_with_problems()
    {
        var w = new HealthWeights();
        var good = HealthScoreCalculator.Compute(new HealthInput(168, 80, 0, 5000, 5, 5, 0.1, 0), w).score;
        var bad = HealthScoreCalculator.Compute(new HealthInput(6, 8, 4, 5000, 400, 300, 0.7, 3), w).score;
        good.Should().BeInRange(85, 100); bad.Should().BeLessThan(40); good.Should().BeGreaterThan(bad);
    }

    [Fact]
    public void Robust_z_catches_a_surge_but_ignores_normal_variation()
    {
        var sample = new List<double> { 100, 104, 98, 101, 99, 103, 97, 102 };
        Stats.RobustZ(101, sample).Should().BeInRange(-1.5, 1.5);
        Stats.RobustZ(190, sample).Should().BeGreaterThan(3.5);
    }
}
