using InvoiceCheck.Application;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvoiceCheck.Pages;

/// <summary>One group of value verdicts on the result page, in report order.</summary>
/// <param name="Title">Heading of the table.</param>
/// <param name="Values">The verdicts of this group.</param>
public sealed record ValueSection(string Title, IReadOnlyList<ValueVerdict> Values);

/// <summary>
/// <c>GET /Result/{id}</c>: the report stored under <c>id</c> in <see cref="ReportStore"/> —
/// status badge, one table per section of values and the rule results. An unknown or dropped id
/// gives HTTP 404 with a message to upload the file again. <c>?handler=Json</c> and
/// <c>?handler=Csv</c> download the report (<see cref="ReportExporter"/>); an unknown or malformed
/// id gives a plain 404.
/// Decision: docs/adr/0012-upload-and-result-view.md, docs/adr/0013-session-settings-and-export.md
/// </summary>
public sealed class ResultModel(ReportStore store) : PageModel
{
    /// <summary>Message for an unknown or dropped result id.</summary>
    public const string NotAvailableMessage = "This result is no longer available. Please upload the file again.";

    /// <summary>The report, or <c>null</c> when the id is unknown.</summary>
    public CheckReport? Report { get; private set; }

    /// <summary>The id the report is stored under; empty when there is no report.</summary>
    public Guid Id { get; private set; }

    /// <summary>The report's values grouped into sections; empty when there is no report.</summary>
    public IReadOnlyList<ValueSection> Sections { get; private set; } = [];

    public void OnGet(string? id)
    {
        Report = Find(id, out var guid);
        if (Report is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Id = guid;
        Sections = Group(Report.Values);
    }

    /// <summary><c>GET /Result/{id}?handler=Json</c>: the report as <c>invoice-check-{id}.json</c>.</summary>
    public IActionResult OnGetJson(string? id) =>
        Find(id, out var guid) is { } report
            ? File(ReportExporter.JsonBytes(report), ReportExporter.JsonContentType, ReportExporter.FileName(guid, "json"))
            : NotFound();

    /// <summary><c>GET /Result/{id}?handler=Csv</c>: the values as <c>invoice-check-{id}.csv</c>.</summary>
    public IActionResult OnGetCsv(string? id) =>
        Find(id, out var guid) is { } report
            ? File(ReportExporter.CsvBytes(report), ReportExporter.CsvContentType, ReportExporter.FileName(guid, "csv"))
            : NotFound();

    private CheckReport? Find(string? id, out Guid guid) =>
        Guid.TryParse(id, out guid) ? store.Get(guid) : null;

    /// <summary>
    /// Groups verdicts into the sections of <see cref="ValueSections"/> (parties, header, line
    /// items, totals, other values), keeping report order within a section. A path that fits none
    /// goes to "Other values", so no value is ever dropped. Sections without values are left out.
    /// The classification is <see cref="ValueSections.IndexOf"/>, which the CSV export uses as well.
    /// </summary>
    public static IReadOnlyList<ValueSection> Group(IReadOnlyList<ValueVerdict> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var groups = ValueSections.Titles.Select(_ => new List<ValueVerdict>()).ToArray();
        foreach (var value in values)
        {
            groups[ValueSections.IndexOf(value.Path)].Add(value);
        }

        return [.. ValueSections.Titles.Zip(groups, (title, list) => new ValueSection(title, list)).Where(s => s.Values.Count > 0)];
    }
}
