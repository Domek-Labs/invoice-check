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

    /// <summary>
    /// The placements of an address that passed every earlier check, one per admissible quote
    /// occurrence (<paramref name="anchors"/>) that finds every part: per part, the occurrences
    /// that part may take there. A placement of rule 3 picks one occurrence per part. With one
    /// part, the only choice is the anchor itself: the whole quote occurrence is the one range.
    /// That equals the previous quote comparison only when both addresses of the pair have one
    /// part; beside an address with several parts, the range is compared against that address's
    /// found parts. With more, the first part may take any of its occurrences that lie inside
    /// the anchor, every further part any occurrence inside the anchor's window (as in
    /// <see cref="Reason"/>).
    /// </summary>
    public static IReadOnlyList<AddressPlacement> Placements(SourceLines lines, IReadOnlyList<string> parts, IReadOnlyList<SourceOccurrence> anchors)
    {
        if (parts.Count == 1)
        {
            return [.. anchors.Select(anchor => new AddressPlacement(anchor, [[anchor]]))];
        }

        var occurrences = parts.Select(lines.Find).ToList();
        var placements = new List<AddressPlacement>();
        foreach (var anchor in anchors)
        {
            var choices = new List<IReadOnlyList<SourceOccurrence>> { InsideAnchor(occurrences[0], anchor) };
            choices.AddRange(occurrences.Skip(1).Select(found => InWindow(found, anchor)));
            if (choices.All(choice => choice.Count > 0))
            {
                placements.Add(new AddressPlacement(anchor, choices));
            }
        }

        return placements;
    }

    private static IReadOnlyList<SourceOccurrence> InsideAnchor(IReadOnlyList<SourceOccurrence> found, SourceOccurrence anchor) =>
        [.. found.Where(o => o.Start >= anchor.Start && o.Start + o.Length <= anchor.Start + anchor.Length)];

    private static IReadOnlyList<SourceOccurrence> InWindow(IReadOnlyList<SourceOccurrence> found, SourceOccurrence anchor) =>
        [.. found.Where(o => o.FirstLine >= anchor.FirstLine && o.LastLine <= anchor.FirstLine + QuoteScope.MaxQuoteLines - 1)];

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
            var failing = partOccurrences.FindIndex(found => InWindow(found, anchor).Count == 0);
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

/// <summary>
/// One anchor of an address value (an admissible quote occurrence) and, per part in value order,
/// the occurrences that part may take there. Input to rule 3 for addresses.
/// Decision: docs/adr/0014-quote-scope.md (address parts in rule 3)
/// </summary>
internal sealed record AddressPlacement(SourceOccurrence Anchor, IReadOnlyList<IReadOnlyList<SourceOccurrence>> Parts);
