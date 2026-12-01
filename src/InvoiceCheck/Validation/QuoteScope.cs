using System.Globalization;

namespace InvoiceCheck.Validation;

/// <summary>
/// The quote limits of ADR 0014 and the reason text of an unplaced value, in one neutral place:
/// the source-quote rule checks the limits, the extraction prompt asks the model for them, and
/// the check report gives the unplaced reason, so none of them reads a rule class.
/// Decision: docs/adr/0014-quote-scope.md, docs/adr/0019-typed-field-path.md (dependency direction)
/// </summary>
public static class QuoteScope
{
    /// <summary>
    /// Longest accepted quote, in characters after normalisation (rule 1, ADR 0014). The
    /// extraction prompt asks the model for this limit (<c>ExtractionPrompts</c>).
    /// </summary>
    public const int MaxQuoteLength = 160;

    /// <summary>
    /// Most raw source lines an accepted occurrence may span, blank lines included (rule 2,
    /// ADR 0014). The extraction prompt asks the model for this limit (<c>ExtractionPrompts</c>).
    /// </summary>
    public const int MaxQuoteLines = 3;

    /// <summary>Reason for a line-item value quoted off the line of item <paramref name="item"/> (rule 4, 1-based).</summary>
    public static string QuoteNotOnItemLine(int item) =>
        string.Create(CultureInfo.InvariantCulture, $"quote not on the line of item {item}");

    /// <summary>
    /// The reason for an unplaced path: <see cref="QuoteNotOnItemLine"/> with the item number of a
    /// <c>LineItems[i].Field</c> path. Rule 4 reports only such paths; any other path, and a
    /// string that is no field path, gets <c>quote not on the line of its item</c>.
    /// </summary>
    public static string UnplacedReason(string path) =>
        FieldPath.TryParse(path, out var parsed) && parsed.IsLineItem
            ? QuoteNotOnItemLine(parsed.Index!.Value)
            : "quote not on the line of its item";
}
