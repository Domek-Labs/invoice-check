using System.Globalization;
using System.Text;
using System.Text.Json;
using InvoiceCheck.Application;
using InvoiceCheck.Web;

namespace InvoiceCheck.Tests.Live;

/// <summary>The outcome of comparing several serialised reports with the first one.</summary>
/// <param name="Identical">True when every run is byte-identical to run 1.</param>
/// <param name="FirstDifferingRun">The first run (1-based) that differs from run 1, or <c>null</c>.</param>
/// <param name="FirstDifferingPath">The first JSON path at which that run differs, or <c>null</c>.</param>
public sealed record ComparisonResult(bool Identical, int? FirstDifferingRun, string? FirstDifferingPath)
{
    /// <summary>A one-line message naming the run and the path, never the model answer or a value.</summary>
    public string Message => Identical
        ? "All runs are byte-identical."
        : string.Create(CultureInfo.InvariantCulture, $"Run {FirstDifferingRun} differs from run 1 at {FirstDifferingPath}.");
}

/// <summary>
/// Compares the <see cref="CheckReportJson.Serialize"/> outputs of repeated runs. Equality is byte
/// equality of the serialised report, the equality the pipeline defines (ADR 0011); the JSON path
/// only explains where a difference lies. Used by the live repeatability test and tested without
/// network.
/// Decision: docs/adr/0018-live-repeatability-test.md
/// </summary>
public static class ReportComparison
{
    /// <summary>Compares every run with run 1; at least one run is required.</summary>
    public static ComparisonResult Compare(IReadOnlyList<string> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        if (runs.Count == 0)
        {
            throw new ArgumentException("At least one run is required.", nameof(runs));
        }

        var first = Encoding.UTF8.GetBytes(runs[0]);
        for (var i = 1; i < runs.Count; i++)
        {
            if (!first.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(runs[i])))
            {
                return new ComparisonResult(false, i + 1, FirstDifferingPath(runs[0], runs[i]));
            }
        }

        return new ComparisonResult(true, null, null);
    }

    /// <summary>
    /// The first JSON path, in document order, at which <paramref name="actual"/> differs from
    /// <paramref name="expected"/>: <c>$.values[2].value</c>. Array indices are 0-based. A property
    /// name or count that differs gives the path of the object, an array of another length the
    /// first index only one side has. <c>$</c> when either text is not JSON, or when the two parse
    /// to equal trees but differ in their bytes.
    /// </summary>
    public static string FirstDifferingPath(string expected, string actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        try
        {
            using var left = JsonDocument.Parse(expected);
            using var right = JsonDocument.Parse(actual);
            return Find(left.RootElement, right.RootElement, "$") ?? "$";
        }
        catch (JsonException)
        {
            return "$";
        }
    }

    /// <summary>
    /// One line per run: the report status and the number of values per value status. The enum
    /// name is printed, with the UI label where it differs: <c>Unchecked (Not checked)</c>,
    /// <c>Unplaced (Line not confirmed)</c>; statuses in enum order, so <c>Unplaced</c> comes last.
    /// </summary>
    public static string Summary(int run, CheckReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var counts = Enum.GetValues<ValueStatus>()
            .Select(status =>
            {
                var label = StatusPresentation.For(status).Label;
                var name = label == status.ToString() ? label : $"{status} ({label})";
                return string.Create(CultureInfo.InvariantCulture, $"{name} {report.Values.Count(v => v.Status == status)}");
            });

        return string.Create(CultureInfo.InvariantCulture, $"Run {run}: status {report.Status}; values: {string.Join(", ", counts)}");
    }

    private static string? Find(JsonElement left, JsonElement right, string path)
    {
        if (left.ValueKind != right.ValueKind)
        {
            return path;
        }

        switch (left.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    var leftProperties = left.EnumerateObject().ToList();
                    var rightProperties = right.EnumerateObject().ToList();
                    for (var i = 0; i < Math.Min(leftProperties.Count, rightProperties.Count); i++)
                    {
                        if (leftProperties[i].Name != rightProperties[i].Name)
                        {
                            return path;
                        }

                        if (Find(leftProperties[i].Value, rightProperties[i].Value, path + "." + leftProperties[i].Name) is { } inner)
                        {
                            return inner;
                        }
                    }

                    return leftProperties.Count == rightProperties.Count ? null : path;
                }

            case JsonValueKind.Array:
                {
                    var leftItems = left.EnumerateArray().ToList();
                    var rightItems = right.EnumerateArray().ToList();
                    for (var i = 0; i < Math.Min(leftItems.Count, rightItems.Count); i++)
                    {
                        if (Find(leftItems[i], rightItems[i], string.Create(CultureInfo.InvariantCulture, $"{path}[{i}]")) is { } inner)
                        {
                            return inner;
                        }
                    }

                    return leftItems.Count == rightItems.Count
                        ? null
                        : string.Create(CultureInfo.InvariantCulture, $"{path}[{Math.Min(leftItems.Count, rightItems.Count)}]");
                }

            default:
                return left.GetRawText() == right.GetRawText() ? null : path;
        }
    }
}
