namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Rule 4 of ADR 0014: <c>Quantity</c>, <c>UnitPrice</c> and <c>NetAmount</c> of an item need an
/// admissible occurrence sharing a raw line with an admissible occurrence of the item's
/// <c>Description</c>, or lying on the raw line directly after the last line of such a
/// description occurrence when that line holds no admissible occurrence of another item's
/// description (description above its numbers). One line only: two lines down is unplaced, not
/// confirmed. Applies only when the description passed ADR 0007 and rules 1 and 2. Every
/// description that passed ADR 0007 counts as another item's description, whatever its own later
/// reason, so a doubtful description still blocks the line below it. Rule 4 never fails: its
/// paths are reported as unplaced.
/// Decision: docs/adr/0014-quote-scope.md (description above its numbers, unplaced values)
/// </summary>
internal static class LineItemLocalityCheck
{
    /// <summary>
    /// The paths of every candidate without a reason (<paramref name="hasReason"/>) that is
    /// unplaced, in candidate order.
    /// </summary>
    public static IReadOnlyList<string> Unplaced(IReadOnlyList<QuoteCandidate> candidates, Func<string, bool> hasReason)
    {
        var descriptions = new Dictionary<int, QuoteCandidate>();
        var allDescriptions = new List<(int Item, SourceOccurrence Occurrence)>();
        foreach (var candidate in candidates)
        {
            var (item, field) = LineItemField(candidate.Value.Path);
            if (field != "Description")
            {
                continue;
            }

            allDescriptions.AddRange(candidate.Admissible.Select(o => (item!.Value, o)));
            if (!hasReason(candidate.Value.Path))
            {
                descriptions[item!.Value] = candidate;
            }
        }

        var unplaced = new List<string>();
        foreach (var candidate in candidates)
        {
            var (item, field) = LineItemField(candidate.Value.Path);
            if (field is not ("Quantity" or "UnitPrice" or "NetAmount")
                || hasReason(candidate.Value.Path)
                || !descriptions.TryGetValue(item!.Value, out var description))
            {
                continue;
            }

            var onItsLine = candidate.Admissible.Any(o => description.Admissible.Any(o.SharesALineWith));
            var onTheLineBelow = !onItsLine && candidate.Admissible.Any(o =>
                description.Admissible.Any(d => IsOnTheFreeLineBelow(o, d, item!.Value, allDescriptions)));
            if (!onItsLine && !onTheLineBelow)
            {
                unplaced.Add(candidate.Value.Path);
            }
        }

        return unplaced;
    }

    /// <summary>The 1-based item index and field name of a <c>LineItems[i].Field</c> path, or nulls.</summary>
    private static (int? Item, string? Field) LineItemField(string path) =>
        FieldPath.TryParse(path, out var parsed) && parsed.IsLineItem ? (parsed.Index, parsed.Field) : (null, null);

    // True when occurrence lies wholly on the raw line directly after the last line of the
    // description occurrence, and no admissible occurrence of another item's description
    // touches that line.
    private static bool IsOnTheFreeLineBelow(
        SourceOccurrence occurrence,
        SourceOccurrence description,
        int item,
        IReadOnlyList<(int Item, SourceOccurrence Occurrence)> allDescriptions)
    {
        var below = description.LastLine + 1;
        if (occurrence.FirstLine != below || occurrence.LastLine != below)
        {
            return false;
        }

        return !allDescriptions.Any(d =>
            d.Item != item
            && d.Occurrence.FirstLine <= below
            && below <= d.Occurrence.LastLine);
    }
}
