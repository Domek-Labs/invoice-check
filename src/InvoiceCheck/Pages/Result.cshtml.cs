using InvoiceCheck.Application;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvoiceCheck.Pages;

/// <summary>One group of value verdicts on the result page, in report order.</summary>
/// <param name="Title">Heading of the table.</param>
/// <param name="Values">The verdicts of this group.</param>
public sealed record ValueSection(string Title, IReadOnlyList<ValueVerdict> Values);

/// <summary>
/// <c>GET /Result/{id}</c>: the report stored under <c>id</c> in <see cref="ReportStore"/> —
/// status badge, one table per section of values and the rule results. An unknown or dropped id
/// gives HTTP 404 with a message to upload the file again.
/// Decision: docs/adr/0012-upload-and-result-view.md
/// </summary>
public sealed class ResultModel(ReportStore store) : PageModel
{
    /// <summary>Message for an unknown or dropped result id.</summary>
    public const string NotAvailableMessage = "This result is no longer available. Please upload the file again.";

    /// <summary>The report, or <c>null</c> when the id is unknown.</summary>
    public CheckReport? Report { get; private set; }

    /// <summary>The report's values grouped into sections; empty when there is no report.</summary>
    public IReadOnlyList<ValueSection> Sections { get; private set; } = [];

    public void OnGet(string? id)
    {
        Report = Guid.TryParse(id, out var guid) ? store.Get(guid) : null;
        if (Report is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Sections = Group(Report.Values);
    }

    /// <summary>
    /// Groups verdicts by path into parties (<c>Supplier.*</c>, <c>Recipient.*</c>), header
    /// (<c>Number</c>, <c>IssueDate</c>, <c>Currency</c>), line items (<c>LineItems[*]</c>) and
    /// totals (<c>TaxBreakdown[*]</c>, <c>NetTotal</c>, <c>TaxTotal</c>, <c>GrossTotal</c>), keeping
    /// report order within a section. A path that fits none goes to "Other values", so no value is
    /// ever dropped. Sections without values are left out.
    /// </summary>
    public static IReadOnlyList<ValueSection> Group(IReadOnlyList<ValueVerdict> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        string[] titles = ["Parties", "Header", "Line items", "Totals", "Other values"];
        var groups = titles.Select(_ => new List<ValueVerdict>()).ToArray();
        foreach (var value in values)
        {
            groups[SectionIndex(value.Path)].Add(value);
        }

        return [.. titles.Zip(groups, (title, list) => new ValueSection(title, list)).Where(s => s.Values.Count > 0)];
    }

    private static int SectionIndex(string path)
    {
        if (path.StartsWith("Supplier.", StringComparison.Ordinal) || path.StartsWith("Recipient.", StringComparison.Ordinal))
        {
            return 0;
        }

        if (path is "Number" or "IssueDate" or "Currency")
        {
            return 1;
        }

        if (path.StartsWith("LineItems[", StringComparison.Ordinal))
        {
            return 2;
        }

        if (path.StartsWith("TaxBreakdown[", StringComparison.Ordinal) || path is "NetTotal" or "TaxTotal" or "GrossTotal")
        {
            return 3;
        }

        return 4;
    }
}
