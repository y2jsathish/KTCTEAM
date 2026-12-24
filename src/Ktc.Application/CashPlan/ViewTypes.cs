namespace Ktc.Application.CashPlan;

/// <summary>Where a forecast comes from.</summary>
public static class ForecastSources
{
    public const string Model = "Forecast models", ShortHistory = "Short history average", Workbook = "Workbook rates", None = "No basis";
}

public record ForecastNotes(int Denomination, string Source, double[]? DailyNotes);
public record ForecastAtm(string AtmId, string AtmName, string Client, string Emirate, string Location, string Status, string? Priority,
    DateTime? CashoutUtc, double? HoursToCashout, decimal CashNow, IReadOnlyList<ForecastNotes> Notes);
public record ForecastView(DateTime GeneratedUtc, DateTime FirstDay, int Days, IReadOnlyList<ForecastAtm> Atms);

/// <summary>Error of one forecast against what happened: Wape = sum of absolute errors / actual, Bias = (forecast - actual) / actual.</summary>
public record ErrorScore(double? Wape, double? Bias, int Days);
public record AccuracyRow(string AtmId, string AtmName, string Client, ErrorScore? Workbook, double? ModelWape, int ModelHistoryDays, ErrorScore? Recorded = null);
public record AccuracyView(DateTime GeneratedUtc, int Window, IReadOnlyList<AccuracyRow> Rows);

public record CashException(string Severity, string Type, string AtmId, string AtmName, string Detail);
public record ExceptionView(DateTime GeneratedUtc, IReadOnlyList<CashException> Items);

public interface ICashViewsService
{
    Task<ForecastView> GetForecastAsync(CancellationToken ct = default);
    /// <summary>Keeps today's forecast for the coming days, once per day. Returns the rows written.</summary>
    Task<int> RecordForecastAsync(CancellationToken ct = default);
    Task<AccuracyView> GetAccuracyAsync(CancellationToken ct = default);
    Task<ExceptionView> GetExceptionsAsync(CancellationToken ct = default);
}
