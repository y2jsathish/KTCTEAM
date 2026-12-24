using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ktc.Application.CashPlan;

/// <summary>
/// Every business parameter lives here and is stored as JSON in ConfigSettings, editable from the Admin Portal
/// (API: /api/admin/settings). Scopes resolve ATM > Region > Global by JSON merge, so a region or an ATM only stores the keys it changes.
/// Defaults below are the rules supplied by the business; values marked ASSUMPTION were not in the brief and must be confirmed.
/// </summary>
public class ForecastingSettings
{
    // --- Which rule decides orders (set globally, per client or per ATM) ---
    public string OrderRule { get; set; } = OrderRules.Planner;       // "Planner" or "Workbook"
    public string? FillBasis { get; set; }                           // "Capacity" or "LastLoad"; empty = Capacity for the planner, LastLoad for the workbook rule
    public WorkbookRuleSettings Workbook { get; set; } = new();
    /// <summary>Settings that differ for one client (by client name) or one ATM (by ATM id): only the keys that change.</summary>
    public Dictionary<string, JsonObject> Clients { get; set; } = new();
    public Dictionary<string, JsonObject> Atms { get; set; } = new();
    // --- Rule 1: coverage ---
    public int CoverageDays { get; set; } = 2;
    public int MinVisitsPerWeek { get; set; } = 4;
    public int MaxVisitsPerWeek { get; set; } = 7;
    // --- Rules 2-5 ---
    public double ProjectedRemainingTriggerPct { get; set; } = 20;   // Rule 2
    public double CurrentFillTriggerPct { get; set; } = 45;          // Rule 3
    public double TargetUtilizationPct { get; set; } = 75;           // Rule 4: fill level targeted after a load (soft cap)
    public int LoadCoverageDays { get; set; } = 3;                   // ASSUMPTION: days of demand a load should cover (visit gap is <= 2 days)
    public double SameSiteTriggerPct { get; set; } = 50;             // Rule 5
    public bool SameSiteOptimizationEnabled { get; set; } = true;
    // --- Rule 6/7: denominations ---
    public List<DenominationRule> Denominations { get; set; } = new()
    {
        new() { Value = 100, MinLoadNotes = 1500, MaxLoadNotes = 3000 },
        new() { Value = 500, MinLoadNotes = 500, MaxLoadNotes = 2000 },   // ASSUMPTION
        new() { Value = 1000, MinLoadNotes = 500, MaxLoadNotes = 2000 },  // ASSUMPTION
    };
    public int BundleSizeNotes { get; set; } = 100;                  // ASSUMPTION: loads rounded to bundles
    // --- Planning and visits ---
    public string TimeZoneId { get; set; } = "Asia/Dubai";
    public List<string> PlanningSlotsLocal { get; set; } = new() { "08:00", "12:00", "16:00", "20:00" };
    public List<double> PriorityHours { get; set; } = new() { 12, 24, 48, 72 };
    public double ServiceLevel { get; set; } = 0.975;                // drives safety stock via z-score; raise to cut cashouts
    public double MinLeadTimeHours { get; set; } = 3;                // ASSUMPTION: order-to-visit time
    public double CashoutSafetyBufferHours { get; set; } = 4;        // visit is planned this long before predicted cashout
    public int OperatingStartHour { get; set; } = 7;                 // ASSUMPTION
    public int OperatingEndHour { get; set; } = 21;                  // ASSUMPTION
    public double VisitWindowHours { get; set; } = 2;
    public double MaxFillPct { get; set; } = 95;                     // never load above this share of cassette capacity
    // --- Peak periods (Rule 8): priors, refined by learned effect ---
    public PeakSettings Peak { get; set; } = new();
    // --- Models ---
    public ModelSettings Models { get; set; } = new();
    // --- Monitoring ---
    public MonitoringSettings Monitoring { get; set; } = new();
    // --- CIT ---
    public TripSettings Trips { get; set; } = new();
    public HealthWeights Health { get; set; } = new();
    public ExternalMlSettings ExternalMl { get; set; } = new();
    public OrderSettings Orders { get; set; } = new();
}

public static class OrderRules { public const string Planner = "Planner", Workbook = "Workbook"; }

/// <summary>Settings of the cash workbook's order rule. Its thresholds are the shared ones above (45%, 20%, 2 days, 75%, bundle size).</summary>
public class WorkbookRuleSettings
{
    /// <summary>"Portal" (default) forecasts from KTC data only. "Workbook" also lets the imported usage rates and note mix feed forecasts, under either order rule.</summary>
    public string Usage { get; set; } = "Portal";
    public string LoadModel { get; set; } = "FullSwap";              // "FullSwap" or "TopUp"
    public int OrderDateOffsetDays { get; set; } = 1;                // order date = today + this (the workbook orders for tomorrow)
    public List<DenominationClamp> Clamps { get; set; } = new() { new() { Denomination = 100, MinNotes = 1500, MaxNotes = 3000 } };
    public bool RepeatLastLoadWhenNoUsage { get; set; } = true;
    /// <summary>Delivery slot by fill %: the last band whose FromPct is at or below the rounded fill %.</summary>
    public List<SlotBand> DeliverySlots { get; set; } = new()
    {
        new() { FromPct = 0, Name = "Early Morning Replenishment", Hour = 6 }, new() { FromPct = 16, Name = "7 o'clock Replenishment", Hour = 7 },
        new() { FromPct = 18, Name = "8 o'clock Replenishment", Hour = 8 }, new() { FromPct = 20, Name = "9 o'clock Replenishment", Hour = 9 },
        new() { FromPct = 21, Name = "10 o'clock Replenishment", Hour = 10 }, new() { FromPct = 24, Name = "11 o'clock Replenishment", Hour = 11 },
        new() { FromPct = 28, Name = "12 o'clock Replenishment", Hour = 12 }, new() { FromPct = 31, Name = "13 o'clock Replenishment", Hour = 13 },
        new() { FromPct = 33, Name = "14 o'clock Replenishment", Hour = 14 }, new() { FromPct = 36, Name = "15 o'clock Replenishment", Hour = 15 },
        new() { FromPct = 38, Name = "16 o'clock Replenishment", Hour = 16 }, new() { FromPct = 41, Name = "Evening Replenishment", Hour = 18 },
    };
}
public class DenominationClamp { public int Denomination { get; set; } public int MinNotes { get; set; } public int MaxNotes { get; set; } }
public class SlotBand { public int FromPct { get; set; } public string Name { get; set; } = ""; public int Hour { get; set; } }

public class DenominationRule
{
    public int Value { get; set; }
    public int MinLoadNotes { get; set; }
    public int MaxLoadNotes { get; set; }
    public bool Enabled { get; set; } = true;
}

public class PeakSettings
{
    public int SalaryWindowStartDay { get; set; } = 25;              // current manual logic: 25th to 10th
    public int SalaryWindowEndDay { get; set; } = 10;
    public double SalaryMultiplier { get; set; } = 1.25;             // PRIOR only; shrunk toward learned value
    public double PublicHolidayMultiplier { get; set; } = 1.15;
    public double EidMultiplier { get; set; } = 1.5;
    public double RamadanMultiplier { get; set; } = 1.1;
    public double LongWeekendMultiplier { get; set; } = 1.1;
    public double SchoolHolidayMultiplier { get; set; } = 1.05;
    public double SpecialMultiplier { get; set; } = 1.0;
    public double PriorStrengthDays { get; set; } = 8;               // pseudo-observations behind the prior
    public double MinMultiplier { get; set; } = 0.5;
    public double MaxMultiplier { get; set; } = 3.0;
    public List<string> WeekendDays { get; set; } = new() { "Saturday", "Sunday" };   // UAE since 2022
    public bool AutoDetectIslamicPeriods { get; set; } = true;       // Umm al-Qura calendar, +-1 day: confirm against moon sighting
    /// <summary>Whether a date falls in the salary window (which may wrap the month end, e.g. 25th to 10th).</summary>
    public bool InSalaryWindow(DateOnly d) => SalaryWindowStartDay <= SalaryWindowEndDay
        ? d.Day >= SalaryWindowStartDay && d.Day <= SalaryWindowEndDay
        : d.Day >= SalaryWindowStartDay || d.Day <= SalaryWindowEndDay;
    public List<FixedHoliday> FixedHolidays { get; set; } = new()
    {
        new() { Name = "New Year", Month = 1, Day = 1 },
        new() { Name = "Commemoration Day", Month = 12, Day = 1 },
        new() { Name = "National Day", Month = 12, Day = 2, LengthDays = 2 },
    };
}
public class FixedHoliday { public string Name { get; set; } = ""; public int Month { get; set; } public int Day { get; set; } public int LengthDays { get; set; } = 1; }

public class ModelSettings
{
    public List<string> Enabled { get; set; } = new() { "WeekdayProfile", "HoltWinters", "CalendarRidge" };
    public int BacktestDays { get; set; } = 28;
    public int MinHistoryDays { get; set; } = 28;
    public int MaxHistoryDays { get; set; } = 365;
    public List<int> Horizons { get; set; } = new() { 1, 2, 3, 7, 14, 30 };
    public double RidgeLambda { get; set; } = 2.0;
    public double AccuracyTargetPct { get; set; } = 95;              // target, only measurable on real history
    public double CashoutRateTargetPct { get; set; } = 1;
    public double UtilizationTargetPct { get; set; } = 75;
    public int MinHistoryForHighConfidenceDays { get; set; } = 180;
}

public class MonitoringSettings
{
    public double AnomalyZThreshold { get; set; } = 3.5;
    public double SurgeRatio { get; set; } = 2.0;                    // day demand vs expected
    public double CassetteImbalanceRatio { get; set; } = 3.0;        // days-of-cover ratio between denominations
    public double DenominationDepletionPct { get; set; } = 10;       // cassette fill below this
    public int LoadingDetectMinNotes { get; set; } = 100;
    public double ReconciliationTolerancePct { get; set; } = 3;
    public double ForecastFailureWape { get; set; } = 0.5;           // backtest WAPE above this = unreliable
    public int AlertCooldownHours { get; set; } = 6;
    public int StaleSnapshotHours { get; set; } = 3;
}

public class TripSettings
{
    public int MaxStopsPerTrip { get; set; } = 8;
    public decimal MaxCashPerTripAed { get; set; } = 6_000_000m;     // ASSUMPTION: insurance limit per vehicle
    public decimal FixedCostPerTrip { get; set; } = 350m;            // ASSUMPTION
    public decimal CostPerKm { get; set; } = 2.5m;                   // ASSUMPTION
    public double RoadFactor { get; set; } = 1.35;                   // straight-line to road distance
    public Dictionary<string, DepotLocation> Depots { get; set; } = new()
    {
        ["Default"] = new() { Latitude = 25.2048, Longitude = 55.2708 },
    };
}
public class DepotLocation { public double Latitude { get; set; } public double Longitude { get; set; } }

public class HealthWeights
{
    public double CashAvailability { get; set; } = 0.30;
    public double Cashouts { get; set; } = 0.25;
    public double RejectsAndReversals { get; set; } = 0.15;
    public double ForecastReliability { get; set; } = 0.15;
    public double Anomalies { get; set; } = 0.15;
}

public class OrderSettings
{
    /// <summary>Creates a Draft order at each planning slot (needs Portal:EnableBackgroundJobs).</summary>
    public bool EnableJob { get; set; } = true;
    /// <summary>A slot is run only within this many minutes after its time, so a restart does not backfill old slots.</summary>
    public int JobWindowMinutes { get; set; } = 30;
    /// <summary>E-mail recipients of a new order; empty = the portal's default notification recipients.</summary>
    public List<string> Recipients { get; set; } = new();
    public bool EmailOnCreate { get; set; } = true;
    /// <summary>An order made by a person must be approved by someone else.</summary>
    public bool RequireFourEyes { get; set; } = true;
    public int OverrideMaxDays { get; set; } = 14;
}

public class ExternalMlSettings
{
    public bool Enabled { get; set; } = false;
    public string BaseUrl { get; set; } = "http://ml-service:8000";
    public List<string> Models { get; set; } = new() { "Prophet", "XGBoost", "LightGBM", "SARIMA", "RandomForest" };
    public int TimeoutSeconds { get; set; } = 60;
}

public static class SettingsMerge
{
    static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web);

    public static ForecastingSettings Default() => new();

    /// <summary>Deep-merges override documents (in order) over the defaults. Arrays are replaced, objects merged.</summary>
    public static ForecastingSettings Resolve(params string?[] overrideJson)
    {
        var root = JsonSerializer.SerializeToNode(new ForecastingSettings(), Opts)!.AsObject();
        foreach (var j in overrideJson)
        {
            if (string.IsNullOrWhiteSpace(j)) continue;
            var o = JsonNode.Parse(j)?.AsObject();
            if (o != null) Merge(root, o);
        }
        return root.Deserialize<ForecastingSettings>(Opts)!;
    }

    static void Merge(JsonObject target, JsonObject src)
    {
        foreach (var (k, v) in src)
        {
            var key = target.Select(x => x.Key).FirstOrDefault(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase)) ?? k;   // property names are case-insensitive
            if (v is JsonObject so && target[key] is JsonObject to) Merge(to, so);
            else target[key] = v?.DeepClone();
        }
    }

    /// <summary>The settings of one ATM: global, then its client's changes, then its own.</summary>
    public static ForecastingSettings ForAtm(ForecastingSettings s, string client, string atmId)
    {
        static string? Find(Dictionary<string, JsonObject> d, string key) => d.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)).Value?.ToJsonString();
        var c = Find(s.Clients, client); var a = Find(s.Atms, atmId);
        return c == null && a == null ? s : Resolve(ToJson(s), c, a);
    }

    public static string ToJson(ForecastingSettings s) => JsonSerializer.Serialize(s, Opts);
}
