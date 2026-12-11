using System.Globalization;

namespace oTelIntel.ViewModels;

/// <summary>
/// Tooltip text for a stored Count Connector value. Worded as the largest batch seen because the
/// value is a batch size held by the Prometheus exporter, not a total or a rate.
/// </summary>
public static class BatchCountText
{
    /// <summary>Appends "largest batch seen: N unit" to <paramref name="tooltip"/> when a count is known.</summary>
    public static string Append(string tooltip, long? count, string unit) =>
        count is null
            ? tooltip
            : $"{tooltip} — largest batch seen: {count.Value.ToString("N0", CultureInfo.InvariantCulture)} {unit}";
}
