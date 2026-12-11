using System.Globalization;
using System.Text.RegularExpressions;

namespace oTelIntel.CollectorProbe.Core;

public record PrometheusMetricSample(string MetricName, IReadOnlyDictionary<string, string> Labels, double Value);

/// <summary>
/// Minimal Prometheus text-exposition parser. Deliberately a copy of the main app's
/// <c>oTelIntel.Services.PrometheusTextParser</c> so this utility has no dependency on the web project.
/// </summary>
public class PrometheusTextParser
{
    private static readonly Regex SampleRegex = new(
        @"^(?<name>[a-zA-Z_:][a-zA-Z0-9_:]*)(?:\{(?<labels>[^}]*)\})?\s+(?<value>[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?|NaN|\+Inf|-Inf)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex LabelPairRegex = new(
        @"(?<key>[a-zA-Z_][a-zA-Z0-9_]*)=""(?<value>[^""\\]*(?:\\.[^""\\]*)*)""",
        RegexOptions.Compiled);

    public IReadOnlyList<PrometheusMetricSample> Parse(string text)
    {
        var samples = new List<PrometheusMetricSample>();
        foreach (Match match in SampleRegex.Matches(text))
        {
            var name = match.Groups["name"].Value;
            var valueStr = match.Groups["value"].Value;
            if (!double.TryParse(valueStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                continue;

            samples.Add(new PrometheusMetricSample(name, ParseLabels(match.Groups["labels"].Value), value));
        }
        return samples;
    }

    private static IReadOnlyDictionary<string, string> ParseLabels(string labelsStr)
    {
        var labels = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(labelsStr)) return labels;
        foreach (Match m in LabelPairRegex.Matches(labelsStr))
            labels[m.Groups["key"].Value] = m.Groups["value"].Value;
        return labels;
    }
}
