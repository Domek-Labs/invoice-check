using System.Globalization;
using System.Text;
using InvoiceCheck.Pages;
using InvoiceCheck.Web;

namespace InvoiceCheck.Application;

/// <summary>
/// The two downloads of a <see cref="CheckReport"/>.
/// <list type="bullet">
/// <item><b>JSON</b>: exactly <see cref="CheckReportJson.Serialize"/>, UTF-8 without BOM. No
/// second serializer and no re-shaping.</item>
/// <item><b>CSV</b>: header <c>section,field,value,source quote,status,reason</c> and one row per
/// <see cref="CheckReport.Values"/> entry in report order; RFC 4180 (separator <c>,</c>, CRLF after
/// every record, a field containing <c>,</c>, <c>"</c>, CR or LF quoted with <c>"</c> doubled),
/// UTF-8 with BOM. <c>section</c> is <see cref="ResultModel.SectionTitle"/>, <c>status</c> the label
/// from <see cref="StatusPresentation"/> (e.g. <c>Line not confirmed</c> for an
/// <c>Unplaced</c> value), <c>reason</c> the reasons joined with <c> | </c>; a
/// <c>null</c> value or quote is an empty cell. Values are written as the report formats them
/// (invariant culture); the current culture is never used. A cell starting with <c>=</c>,
/// <c>+</c>, <c>-</c>, <c>@</c>, tab or CR gets a leading <c>'</c> so spreadsheet tools do not run
/// it as a formula — unless the whole cell is a plain decimal (<see cref="IsPlainDecimal"/>), so
/// <c>-12.50</c> stays a number. An unreadable report has the header only.</item>
/// </list>
/// The API key is not part of a report, so it can never appear in a download.
/// Decision: docs/adr/0013-session-settings-and-export.md (amendment of 2026-12-01: unplaced values)
/// </summary>
public static class ReportExporter
{
    /// <summary>Content type of the JSON download.</summary>
    public const string JsonContentType = "application/json";

    /// <summary>Content type of the CSV download.</summary>
    public const string CsvContentType = "text/csv; charset=utf-8";

    /// <summary>The CSV header row, without the line end.</summary>
    public const string CsvHeader = "section,field,value,source quote,status,reason";

    /// <summary>Separator of several reasons in one CSV cell.</summary>
    public const string ReasonSeparator = " | ";

    private const string LineEnd = "\r\n";

    /// <summary>
    /// The number style a cell must match completely to be exempt from the formula guard: an
    /// optional leading sign, digits and an optional decimal point. No whitespace, no thousands
    /// separator, no exponent, no currency symbol.
    /// </summary>
    public const NumberStyles PlainDecimalStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The download file name, <c>invoice-check-{id}.{extension}</c>.</summary>
    public static string FileName(Guid id, string extension) =>
        string.Create(CultureInfo.InvariantCulture, $"invoice-check-{id:D}.{extension}");

    /// <summary>The JSON download: <see cref="CheckReportJson.Serialize"/> as UTF-8 without BOM.</summary>
    public static byte[] JsonBytes(CheckReport report) => Utf8NoBom.GetBytes(CheckReportJson.Serialize(report));

    /// <summary>The CSV download: <see cref="Csv"/> as UTF-8 with the BOM written first.</summary>
    public static byte[] CsvBytes(CheckReport report)
    {
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Utf8NoBom.GetBytes(Csv(report));
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    /// <summary>The CSV text, header first, every record ended by CRLF.</summary>
    public static string Csv(CheckReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var csv = new StringBuilder();
        csv.Append(CsvHeader).Append(LineEnd);
        foreach (var value in report.Values)
        {
            string?[] cells =
            [
                ResultModel.SectionTitle(value.Path),
                value.Path,
                value.Value,
                value.SourceQuote,
                StatusPresentation.For(value.Status).Label,
                string.Join(ReasonSeparator, value.Reasons),
            ];
            csv.AppendJoin(',', cells.Select(Cell)).Append(LineEnd);
        }

        return csv.ToString();
    }

    /// <summary>One CSV field: empty for <c>null</c>, formula-guarded, then quoted when needed.</summary>
    public static string Cell(string? text)
    {
        var guarded = Guard(text ?? "");
        return guarded.AsSpan().IndexOfAny(",\"\r\n") >= 0
            ? "\"" + guarded.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : guarded;
    }

    /// <summary>
    /// Prefixes <c>'</c> to text that a spreadsheet tool would read as a formula: text starting
    /// with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, tab or CR, unless it is a plain decimal.
    /// </summary>
    public static string Guard(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' && !IsPlainDecimal(text)
            ? "'" + text
            : text;
    }

    /// <summary>True when the whole text parses as an invariant-culture decimal in <see cref="PlainDecimalStyle"/>.</summary>
    public static bool IsPlainDecimal(string text) =>
        decimal.TryParse(text, PlainDecimalStyle, CultureInfo.InvariantCulture, out _);
}
