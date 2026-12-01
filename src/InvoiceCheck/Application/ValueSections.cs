using InvoiceCheck.Validation;

namespace InvoiceCheck.Application;

/// <summary>
/// The section a value path belongs to: parties (<c>Supplier.*</c>, <c>Recipient.*</c>), header
/// (<c>Number</c>, <c>IssueDate</c>, <c>Currency</c>), line items (<c>LineItems[i].*</c>) and
/// totals (<c>TaxExemptionNote</c>, <c>TaxBreakdown[i].*</c>, <c>NetTotal</c>, <c>TaxTotal</c>,
/// <c>GrossTotal</c>; the note stands in for the tax breakdown, ADR 0003 amendment of
/// 2026-12-01). Any other string, including a bare <c>LineItems</c> or <c>TaxBreakdown</c> and a
/// string that is no field path, goes to "Other values" and never throws, so no value is ever
/// dropped. The result page groups by it and the CSV download writes it, so both show the same
/// section.
/// Decision: docs/adr/0012-upload-and-result-view.md, docs/adr/0013-session-settings-and-export.md,
/// docs/adr/0019-typed-field-path.md (section outside the UI)
/// </summary>
public static class ValueSections
{
    /// <summary>The section titles in page order; the last one takes every path that fits no other.</summary>
    public static IReadOnlyList<string> Titles { get; } = ["Parties", "Header", "Line items", "Totals", "Other values"];

    /// <summary>The title of the section <paramref name="path"/> belongs to.</summary>
    public static string TitleOf(string path) => Titles[IndexOf(path)];

    /// <summary>The position in <see cref="Titles"/> of the section <paramref name="path"/> belongs to.</summary>
    public static int IndexOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!FieldPath.TryParse(path, out var parsed))
        {
            return 4;
        }

        if (parsed.IsParty)
        {
            return 0;
        }

        if (parsed.Section is "Number" or "IssueDate" or "Currency")
        {
            return 1;
        }

        if (parsed.IsLineItem)
        {
            return 2;
        }

        if (parsed.IsTaxLine || parsed.Section is "NetTotal" or "TaxTotal" or "GrossTotal" or "TaxExemptionNote")
        {
            return 3;
        }

        return 4;
    }
}
