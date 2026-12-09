namespace Ktc.Application.CashPlan;

public enum RiskLevel { Low = 0, Medium = 1, High = 2, Critical = 3 }
/// <summary>P1 cashout within 12 h, P2 24 h, P3 48 h, P4 72 h or rule-triggered without near cashout (hours are settings).</summary>
public enum Priority { P1 = 1, P2 = 2, P3 = 3, P4 = 4 }
public enum CalendarEventType { Salary, PublicHoliday, Eid, Ramadan, SchoolHoliday, LongWeekend, Special }
public enum OverrideType { ForceInclude, Exclude, SetLoad, SetVisitTime, SetPriority }
public enum AlertType { CashBelow45, ForecastBelow20, CashoutRisk, AbnormalWithdrawals, SuddenCashSurge, CassetteImbalance, DenominationDepletion, ForecastFailure, LoadingMismatch }

/// <summary>A dated period that changes demand (holiday, Eid, school break, salary distribution). Entered by an admin.</summary>
public class CalendarEvent
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public CalendarEventType Type { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public double? ImpactMultiplier { get; set; }
    public string? Region { get; set; }
    public bool IsActive { get; set; } = true;
}
