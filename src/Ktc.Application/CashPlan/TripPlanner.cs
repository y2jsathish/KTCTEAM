
namespace Ktc.Application.CashPlan;

public class TripPlan
{
    public string Region { get; init; } = "";
    public DateOnly Date { get; init; }
    public List<AtmPlan> Stops { get; init; } = new();
    public decimal TotalCash => Stops.Sum(s => s.LoadAmount);
    public double Km { get; set; }
    public decimal Cost { get; set; }
    public int DistinctSites => Stops.Select(s => string.IsNullOrEmpty(s.SiteId) ? s.AtmId : s.SiteId).Distinct().Count();
}

/// <summary>
/// CIT optimisation. Visits are grouped by region and local visit date; ATMs of one site form a single stop (Rule 5 saving).
/// Trips are built greedily (seed = most urgent unassigned stop, then nearest unassigned stop) until the stop or cash-per-vehicle limit is hit.
/// This is a heuristic, not an optimal VRP solution; a solver (OR-Tools) is on the roadmap.
/// </summary>
public static class TripPlanner
{
    public static List<TripPlan> Build(IReadOnlyList<AtmPlan> visits, ForecastingSettings s)
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById(s.TimeZoneId);
        var trips = new List<TripPlan>();
        foreach (var g in visits.Where(v => v.VisitStartUtc != null).GroupBy(v => (v.Region, Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(v.VisitStartUtc!.Value, tz)))))
        {
            var depot = s.Trips.Depots.TryGetValue(g.Key.Region, out var d) ? d : s.Trips.Depots.Values.First();
            // stops = sites; ATMs without site are their own stop
            var stops = g.GroupBy(v => string.IsNullOrEmpty(v.SiteId) ? "ATM:" + v.AtmId : v.SiteId).Select(x => x.ToList()).ToList();
            var open = stops.OrderBy(x => x.Min(a => a.Priority)).ThenBy(x => x.Min(a => a.VisitStartUtc)).ToList();
            while (open.Count > 0)
            {
                var trip = new TripPlan { Region = g.Key.Region, Date = g.Key.Date };
                var seed = open[0]; open.RemoveAt(0);
                trip.Stops.AddRange(seed);
                var cur = (seed[0].Latitude, seed[0].Longitude); int stopCount = 1;
                while (open.Count > 0 && stopCount < s.Trips.MaxStopsPerTrip)
                {
                    var next = open.Select(x => (x, dist: Haversine(cur.Item1, cur.Item2, x[0].Latitude, x[0].Longitude)))
                                   .Where(t => trip.TotalCash + t.x.Sum(a => a.LoadAmount) <= s.Trips.MaxCashPerTripAed)
                                   .OrderBy(t => t.dist).FirstOrDefault();
                    if (next.x == null) break;
                    open.Remove(next.x); trip.Stops.AddRange(next.x); stopCount++; cur = (next.x[0].Latitude, next.x[0].Longitude);
                }
                OrderAndCost(trip, depot, s);
                trips.Add(trip);
            }
        }
        return trips;
    }

    static void OrderAndCost(TripPlan trip, DepotLocation depot, ForecastingSettings s)
    {
        // nearest neighbour sequence from the depot, then return
        var remaining = trip.Stops.ToList(); var seq = new List<AtmPlan>(); double km = 0; (double la, double lo) cur = (depot.Latitude, depot.Longitude);
        while (remaining.Count > 0)
        {
            var n = remaining.OrderBy(a => Haversine(cur.la, cur.lo, a.Latitude, a.Longitude)).First();
            km += Haversine(cur.la, cur.lo, n.Latitude, n.Longitude); cur = (n.Latitude, n.Longitude); seq.Add(n); remaining.Remove(n);
        }
        km += Haversine(cur.la, cur.lo, depot.Latitude, depot.Longitude);
        trip.Stops.Clear(); trip.Stops.AddRange(seq);
        trip.Km = Math.Round(km * s.Trips.RoadFactor, 1);
        trip.Cost = s.Trips.FixedCostPerTrip + (decimal)trip.Km * s.Trips.CostPerKm;
    }

    /// <summary>Cost if every ATM were served by its own trip, used for the "trips saved" KPI.</summary>
    public static decimal NaiveCost(IReadOnlyList<AtmPlan> visits, ForecastingSettings s) =>
        visits.Sum(v =>
        {
            var d = s.Trips.Depots.TryGetValue(v.Region, out var dd) ? dd : s.Trips.Depots.Values.First();
            return s.Trips.FixedCostPerTrip + (decimal)(2 * Haversine(d.Latitude, d.Longitude, v.Latitude, v.Longitude) * s.Trips.RoadFactor) * s.Trips.CostPerKm;
        });

    public static double Haversine(double la1, double lo1, double la2, double lo2)
    {
        const double R = 6371; double ToRad(double x) => x * Math.PI / 180;
        double dLa = ToRad(la2 - la1), dLo = ToRad(lo2 - lo1);
        double a = Math.Sin(dLa / 2) * Math.Sin(dLa / 2) + Math.Cos(ToRad(la1)) * Math.Cos(ToRad(la2)) * Math.Sin(dLo / 2) * Math.Sin(dLo / 2);
        return 2 * R * Math.Asin(Math.Sqrt(a));
    }
}
