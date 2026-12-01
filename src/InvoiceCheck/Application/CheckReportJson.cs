using System.Text;
using System.Text.Json;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Application;

/// <summary>
/// Deterministic JSON form of a <see cref="CheckReport"/>: the definition of report equality
/// (two reports are equal when their serialisations are byte-identical) and the basis for export.
/// Compact (no indentation), UTF-8, fixed property order, enums as their names, invariant culture
/// throughout. Every property is always written, <c>null</c> included; an unreadable report has
/// empty <c>results</c> and <c>values</c> arrays, never <c>null</c>. The invoice itself is
/// represented by <c>values</c>, which lists every field path with its value and quote.
/// <code>
/// {"status","unreadableReason","sourceText",
///  "results":[{"ruleId","status","reason","field","fields":[],"unplaced":[]}],
///  "values":[{"path","value","sourceQuote","status","reasons":[]}]}
/// </code>
/// <c>unplaced</c> is written on every result, empty when the rule reports no unplaced path.
/// Decision: docs/adr/0011-extraction-pipeline.md,
/// docs/adr/0013-session-settings-and-export.md (amendment of 2026-12-01: <c>unplaced</c>)
/// </summary>
public static class CheckReportJson
{
    /// <summary>Serialises <paramref name="report"/>; the same report content always gives the same string.</summary>
    public static string Serialize(CheckReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("status", report.Status.ToString());
            writer.WriteString("unreadableReason", report.UnreadableReason);
            writer.WriteString("sourceText", report.SourceText);

            writer.WriteStartArray("results");
            foreach (var result in report.Results)
            {
                WriteResult(writer, result);
            }

            writer.WriteEndArray();

            writer.WriteStartArray("values");
            foreach (var value in report.Values)
            {
                WriteValue(writer, value);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteResult(Utf8JsonWriter writer, RuleResult result)
    {
        writer.WriteStartObject();
        writer.WriteString("ruleId", result.RuleId);
        writer.WriteString("status", result.Status.ToString());
        writer.WriteString("reason", result.Reason);
        writer.WriteString("field", result.Field);
        WriteStrings(writer, "fields", result.Fields);
        WriteStrings(writer, "unplaced", result.Unplaced);
        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, ValueVerdict value)
    {
        writer.WriteStartObject();
        writer.WriteString("path", value.Path);
        writer.WriteString("value", value.Value);
        writer.WriteString("sourceQuote", value.SourceQuote);
        writer.WriteString("status", value.Status.ToString());
        WriteStrings(writer, "reasons", value.Reasons);
        writer.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    {
        writer.WriteStartArray(name);
        foreach (var item in items)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }
}
