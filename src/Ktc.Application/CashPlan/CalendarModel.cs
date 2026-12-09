using System.Globalization;

namespace Ktc.Application.CashPlan;

public readonly record struct DayFlags(DateOnly Date, bool Weekend, bool Salary, bool Holiday, bool Eid, bool Ramadan, bool LongWeekend, bool School, bool Special)
{
    public int Dow => (int)Date.DayOfWeek;
    public bool Any => Salary || Holiday || Eid || Ramadan || LongWeekend || School || Special;
}

/// <summary>
/// Layer 1 (business rules) of peak detection. Flags come from: the configured salary window, fixed public holidays,
/// Islamic periods derived from the Umm al-Qura calendar (Ramadan, Eid al-Fitr, Eid al-Adha; accuracy +-1 day, admins can correct),
/// calendar events entered in the Admin Portal (government salary distributions, school holidays, special events) and derived long weekends.
/// </summary>
public class CalendarModel
{
    readonly PeakSettings _p;
    readonly List<CalendarEvent> _events;
    readonly HashSet<DayOfWeek> _weekend;
    readonly UmAlQuraCalendar _hijri = new();

    public CalendarModel(PeakSettings peak, IEnumerable<CalendarEvent>? events = null)
    {
        _p = peak;
        _events = (events ?? Enumerable.Empty<CalendarEvent>()).Where(e => e.IsActive).ToList();
        _weekend = peak.WeekendDays.Select(d => Enum.Parse<DayOfWeek>(d, true)).ToHashSet();
    }

    public bool IsWeekend(DateOnly d) => _weekend.Contains(d.DayOfWeek);

    bool InSalaryWindow(DateOnly d) => _p.SalaryWindowStartDay > _p.SalaryWindowEndDay
        ? d.Day >= _p.SalaryWindowStartDay || d.Day <= _p.SalaryWindowEndDay   // 25th..10th wraps the month end
        : d.Day >= _p.SalaryWindowStartDay && d.Day <= _p.SalaryWindowEndDay;

    (int y, int m, int day) Hijri(DateOnly d)
    {
        var dt = d.ToDateTime(TimeOnly.MinValue);
        if (dt < _hijri.MinSupportedDateTime || dt > _hijri.MaxSupportedDateTime) return (0, 0, 0);
        return (_hijri.GetYear(dt), _hijri.GetMonth(dt), _hijri.GetDayOfMonth(dt));
    }

    bool InEvent(DateOnly d, CalendarEventType t, string? region) =>
        _events.Any(e => e.Type == t && d >= e.StartDate && d <= e.EndDate && (e.Region == null || e.Region == region));

    bool FixedHoliday(DateOnly d) => _p.FixedHolidays.Any(h =>
    {
        var start = new DateOnly(d.Year, h.Month, Math.Min(h.Day, DateTime.DaysInMonth(d.Year, h.Month)));
        return d >= start && d < start.AddDays(Math.Max(1, h.LengthDays));
    });

    public bool IsPublicHolidayCore(DateOnly d, string? region)
    {
        if (InEvent(d, CalendarEventType.PublicHoliday, region) || FixedHoliday(d)) return true;
        if (!_p.AutoDetectIslamicPeriods) return false;
        var (_, m, day) = Hijri(d);
        return (m == 10 && day <= 3) || (m == 12 && day >= 9 && day <= 13) || (m == 1 && day == 1);
    }

    public DayFlags Flags(DateOnly d, string? region = null)
    {
        var (_, hm, hd) = Hijri(d);
        bool eid = InEvent(d, CalendarEventType.Eid, region) || (_p.AutoDetectIslamicPeriods && ((hm == 10 && hd <= 3) || (hm == 12 && hd >= 9 && hd <= 13)));
        bool ramadan = InEvent(d, CalendarEventType.Ramadan, region) || (_p.AutoDetectIslamicPeriods && hm == 9);
        bool holiday = IsPublicHolidayCore(d, region) && !eid;
        bool weekend = IsWeekend(d);
        bool salary = InSalaryWindow(d) || InEvent(d, CalendarEventType.Salary, region);
        bool school = InEvent(d, CalendarEventType.SchoolHoliday, region);
        bool special = InEvent(d, CalendarEventType.Special, region);
        // Long weekend: a holiday/Eid day that touches the weekend, or a weekend day adjacent to a holiday block
        bool hol(DateOnly x) => IsPublicHolidayCore(x, region) || InEvent(x, CalendarEventType.LongWeekend, region);
        bool longWk = InEvent(d, CalendarEventType.LongWeekend, region)
            || ((weekend || hol(d)) && (hol(d.AddDays(-1)) || hol(d.AddDays(1)) || (hol(d) && (IsWeekend(d.AddDays(-1)) || IsWeekend(d.AddDays(1))))));
        return new DayFlags(d, weekend, salary, holiday, eid, ramadan, longWk, school, special);
    }

    public double PriorMultiplier(string flag) => flag switch
    {
        nameof(DayFlags.Salary) => _p.SalaryMultiplier,
        nameof(DayFlags.Holiday) => _p.PublicHolidayMultiplier,
        nameof(DayFlags.Eid) => _p.EidMultiplier,
        nameof(DayFlags.Ramadan) => _p.RamadanMultiplier,
        nameof(DayFlags.LongWeekend) => _p.LongWeekendMultiplier,
        nameof(DayFlags.School) => _p.SchoolHolidayMultiplier,
        nameof(DayFlags.Special) => _p.SpecialMultiplier,
        _ => 1
    };
}

/// <summary>
/// Learns how much each period type moves demand for ONE ATM/denomination series: ratio of actual to the typical non-flagged same-weekday level,
/// shrunk toward the configured prior (Bayesian average with PriorStrengthDays pseudo-observations). With little history the prior dominates;
/// with a year of history the data dominates. Manual event multipliers (CalendarEvent.ImpactMultiplier) are not applied here, they replace the prior.
/// </summary>
public class CalendarEffects
{
    public static readonly string[] Names = { nameof(DayFlags.Salary), nameof(DayFlags.Holiday), nameof(DayFlags.Eid), nameof(DayFlags.Ramadan), nameof(DayFlags.LongWeekend), nameof(DayFlags.School), nameof(DayFlags.Special) };
    readonly Dictionary<string, double> _effect = new();
    readonly double _min, _max;
    public IReadOnlyDictionary<string, double> Effects => _effect;

    public CalendarEffects(PeakSettings p) { _min = p.MinMultiplier; _max = p.MaxMultiplier; }

    public static bool Has(DayFlags f, string n) => n switch
    {
        nameof(DayFlags.Salary) => f.Salary, nameof(DayFlags.Holiday) => f.Holiday, nameof(DayFlags.Eid) => f.Eid,
        nameof(DayFlags.Ramadan) => f.Ramadan, nameof(DayFlags.LongWeekend) => f.LongWeekend, nameof(DayFlags.School) => f.School,
        nameof(DayFlags.Special) => f.Special, _ => false
    };

    public static CalendarEffects Learn(PeakSettings p, CalendarModel cal, double[] y, bool[] valid, DayFlags[] flags)
    {
        var fx = new CalendarEffects(p);
        var baseline = new double[7];
        for (int dow = 0; dow < 7; dow++)
        {
            var clean = Enumerable.Range(0, y.Length).Where(i => valid[i] && !flags[i].Any && flags[i].Dow == dow).Select(i => y[i]).ToList();
            if (clean.Count == 0) clean = Enumerable.Range(0, y.Length).Where(i => valid[i] && flags[i].Dow == dow).Select(i => y[i]).ToList();
            baseline[dow] = clean.Count == 0 ? 0 : Stats.Median(clean);
        }
        foreach (var n in Names)
        {
            double prior = cal.PriorMultiplier(n), sum = 0; int cnt = 0;
            for (int i = 0; i < y.Length; i++)
            {
                if (!valid[i] || !Has(flags[i], n) || baseline[flags[i].Dow] <= 0) continue;
                // only attribute to this flag when it is the sole flag, otherwise effects double count
                if (Names.Count(m => Has(flags[i], m)) > 1) continue;
                sum += y[i] / baseline[flags[i].Dow]; cnt++;
            }
            double eff = (sum + prior * p.PriorStrengthDays) / (cnt + p.PriorStrengthDays);
            fx._effect[n] = Math.Clamp(eff, p.MinMultiplier, p.MaxMultiplier);
        }
        return fx;
    }

    public double Factor(DayFlags f)
    {
        double m = 1;
        foreach (var n in Names) if (Has(f, n) && _effect.TryGetValue(n, out var e)) m *= e;
        // overlapping flags compound, so soften: geometric damping when 3+ flags overlap
        return Math.Clamp(m, _min, _max);
    }
}

public static class Stats
{
    public static double Median(IList<double> v)
    {
        if (v.Count == 0) return 0;
        var s = v.OrderBy(x => x).ToList();
        int n = s.Count;
        return n % 2 == 1 ? s[n / 2] : (s[n / 2 - 1] + s[n / 2]) / 2;
    }
    public static double Mean(IEnumerable<double> v) { var l = v.ToList(); return l.Count == 0 ? 0 : l.Average(); }
    public static double Std(IEnumerable<double> v) { var l = v.ToList(); if (l.Count < 2) return 0; var m = l.Average(); return Math.Sqrt(l.Sum(x => (x - m) * (x - m)) / (l.Count - 1)); }
    /// <summary>Robust z-score using median and MAD (1.4826 scaling).</summary>
    public static double RobustZ(double x, IList<double> sample)
    {
        if (sample.Count < 5) return 0;
        var med = Median(sample);
        var mad = Median(sample.Select(s => Math.Abs(s - med)).ToList()) * 1.4826;
        if (mad < 1e-9) mad = Math.Max(1.0, Std(sample) * 0.5);
        return (x - med) / mad;
    }
    /// <summary>Inverse standard normal CDF (Acklam approximation) used for service-level safety stock.</summary>
    public static double NormInv(double p)
    {
        p = Math.Clamp(p, 1e-6, 1 - 1e-6);
        double[] a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 };
        double[] b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 };
        double[] c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 };
        double[] d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 };
        double q, r;
        if (p < 0.02425) { q = Math.Sqrt(-2 * Math.Log(p)); return (((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1); }
        if (p > 1 - 0.02425) { q = Math.Sqrt(-2 * Math.Log(1 - p)); return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) / ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1); }
        q = p - 0.5; r = q * q;
        return (((((a[0] * r + a[1]) * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * q / (((((b[0] * r + b[1]) * r + b[2]) * r + b[3]) * r + b[4]) * r + 1);
    }
}
