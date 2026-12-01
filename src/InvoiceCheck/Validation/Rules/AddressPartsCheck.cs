using System.Globalization;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The part check of an address value (<c>Supplier.Address</c>, <c>Recipient.Address</c>):
/// the raw value is split into parts; the quote must contain the first part
/// (<see cref="QuoteMatchCheck"/>), and after rules 1 and 2 passed every further part must occur
/// within <see cref="QuoteScope.MaxQuoteLines"/> raw lines from the first line of at least one
/// admissible quote occurrence. Otherwise the reason names the first failing part of the first
/// admissible occurrence in text order, by position, never by its text.
/// Decision: docs/adr/0014-quote-scope.md (address parts)
/// </summary>
internal static class AddressPartsCheck
{
    /// <summary>Reason for an address whose part <paramref name="part"/> (1-based) has no occurrence near its quote.</summary>
    public static string AddressPartNotFound(int part) =>
        string.Create(CultureInfo.InvariantCulture, $"address part {part} not found near its quote");

    /// <summary>The parts of <paramref name="value"/> when it is an address value with text, else null.</summary>
    public static IReadOnlyList<string>? PartsOf(InvoiceValue value) =>
        value.Value is string address && FieldPath.TryParse(value.Path, out var parsed) && parsed.IsParty && parsed.Field == "Address"
            ? AddressParts(address)
            : null;

    /// <summary>
    /// The parts of an address value: the raw value split at <c>\r\n</c>, <c>\n</c>, <c>\r</c>
    /// and <c>,</c>, each normalised with <see cref="TextNormalizer"/> (which trims), empty parts
    /// dropped. Split before normalising, because normalising turns line breaks into spaces. A
    /// value with no non-empty part yields its whole normalised form as its one part.
    /// </summary>
    public static IReadOnlyList<string> AddressParts(string value)
    {
        var parts = value
            .Split(["\r\n", "\n", "\r", ","], StringSplitOptions.None)
            .Select(TextNormalizer.Normalize)
            .Where(p => p.Length > 0)
            .ToList();
        return parts.Count > 0 ? parts : [TextNormalizer.Normalize(value)];
    }

    /// <summary>
    /// The reason for an address with more than one part none of whose admissible quote
    /// occurrences (<paramref name="anchors"/>) has every further part nearby, else null.
    /// </summary>
    public static string? Reason(SourceLines lines, IReadOnlyList<string> parts, IReadOnlyList<SourceOccurrence> anchors) =>
        parts.Count > 1 && MissingPart(lines, parts, anchors) is { } missing ? AddressPartNotFound(missing) : null;

    // Each anchor's window is the raw lines f .. f + MaxQuoteLines - 1, f being the anchor's
    // first line. An anchor works when every part after the first has an occurrence whose first
    // and last raw line lie inside the window. Returns null when at least one anchor works,
    // otherwise the 1-based position of the first failing part of the first anchor in text order.
    private static int? MissingPart(SourceLines lines, IReadOnlyList<string> parts, IReadOnlyList<SourceOccurrence> anchors)
    {
        var partOccurrences = parts.Skip(1).Select(lines.Find).ToList();
        int? firstAnchorMissing = null;
        foreach (var anchor in anchors)
        {
            var first = anchor.FirstLine;
            var last = anchor.FirstLine + QuoteScope.MaxQuoteLines - 1;
            var failing = partOccurrences.FindIndex(found => !found.Any(o => o.FirstLine >= first && o.LastLine <= last));
            if (failing < 0)
            {
                return null;
            }

            // Index 0 of partOccurrences is the value's second part.
            firstAnchorMissing ??= failing + 2;
        }

        return firstAnchorMissing;
    }
}
