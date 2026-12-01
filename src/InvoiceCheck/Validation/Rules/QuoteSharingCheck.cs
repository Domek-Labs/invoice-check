namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Rule 3 of ADR 0014: two party values of the same kind (name, address, VAT ID, IBAN) need a
/// pair of non-overlapping admissible occurrences, one for each quote; otherwise the value fails
/// with <c>quote shared with</c> the first such partner in walk order. A partner without
/// admissible occurrences (it failed rule 2) cannot share an occurrence and makes no value fail.
/// Two addresses that both have placements (<see cref="QuoteCandidate.Placements"/>: no reason
/// yet, part check passed) are compared by their found parts instead: they are separate when one
/// placement of each exists such that no part occurrence of the one overlaps a part occurrence of
/// the other. When either address of the pair has no placements (it already has a reason, such as
/// a failed part check or a too-long quote), the pair is compared by quote occurrences.
/// Decision: docs/adr/0014-quote-scope.md (and its amendment "address parts in rule 3")
/// </summary>
internal static class QuoteSharingCheck
{
    /// <summary>Reason for a party value whose quote shares every occurrence with <paramref name="otherPath"/>.</summary>
    public static string QuoteSharedWith(string otherPath) => $"quote shared with {otherPath}";

    /// <summary>
    /// Every candidate without a reason yet (<paramref name="hasReason"/>) that shares its quote,
    /// with its partner, in candidate order. Decided on the state before any of them is
    /// recorded, so the outcome does not depend on the order the pairs are visited in; the pair
    /// test is symmetric, so both values of a pair that is not separate fail.
    /// </summary>
    public static IReadOnlyList<(string Path, string Partner)> Shared(IReadOnlyList<QuoteCandidate> candidates, Func<string, bool> hasReason)
    {
        var shared = new List<(string Path, string Partner)>();
        foreach (var value in candidates)
        {
            var kind = PartyKind(value.Value.Path);
            if (kind is null || hasReason(value.Value.Path))
            {
                continue;
            }

            var partner = candidates.FirstOrDefault(other =>
                !ReferenceEquals(other, value)
                && PartyKind(other.Value.Path) == kind
                && other.Admissible.Count > 0
                && !AreSeparate(value, other, hasReason));
            if (partner is not null)
            {
                shared.Add((value.Value.Path, partner.Value.Path));
            }
        }

        return shared;
    }

    private static string? PartyKind(string path) =>
        FieldPath.TryParse(path, out var parsed) && parsed.IsParty ? parsed.Field : null;

    private static bool AreSeparate(QuoteCandidate first, QuoteCandidate second, Func<string, bool> hasReason) =>
        PlacementsOf(first, hasReason) is { } firstPlacements && PlacementsOf(second, hasReason) is { } secondPlacements
            ? firstPlacements.Any(a => secondPlacements.Any(b => HasSeparateParts(a.Parts, b.Parts)))
            : HasSeparateOccurrences(first.Admissible, second.Admissible);

    // An address with a reason is compared by its quote, even if a caller passed placements.
    private static IReadOnlyList<AddressPlacement>? PlacementsOf(QuoteCandidate candidate, Func<string, bool> hasReason) =>
        candidate.Placements is { Count: > 0 } placements && !hasReason(candidate.Value.Path) ? placements : null;

    /// <summary><c>true</c> when one occurrence of each list exists such that the two do not overlap.</summary>
    private static bool HasSeparateOccurrences(IReadOnlyList<SourceOccurrence> first, IReadOnlyList<SourceOccurrence> second) =>
        first.Any(a => second.Any(b => !a.Overlaps(b)));

    /// <summary>
    /// <c>true</c> when one occurrence per part of <paramref name="first"/> and one per part of
    /// <paramref name="second"/> can be chosen such that no chosen occurrence of the one overlaps a
    /// chosen occurrence of the other. The parts of <paramref name="first"/> are chosen one by one
    /// (backtracking); after each choice, every part of <paramref name="second"/> must still have
    /// an occurrence that overlaps none chosen so far, else that branch is dropped. Once the parts
    /// of the first are chosen, the parts of the second are independent of each other, so that
    /// test is also the final one. The cross product of all choices is never built.
    /// </summary>
    private static bool HasSeparateParts(IReadOnlyList<IReadOnlyList<SourceOccurrence>> first, IReadOnlyList<IReadOnlyList<SourceOccurrence>> second)
    {
        var chosen = new List<SourceOccurrence>(first.Count);
        return Choose(0);

        bool Choose(int part)
        {
            if (!second.All(options => options.Any(o => !chosen.Any(o.Overlaps))))
            {
                return false;
            }

            if (part == first.Count)
            {
                return true;
            }

            foreach (var occurrence in first[part])
            {
                chosen.Add(occurrence);
                if (Choose(part + 1))
                {
                    return true;
                }

                chosen.RemoveAt(chosen.Count - 1);
            }

            return false;
        }
    }
}
