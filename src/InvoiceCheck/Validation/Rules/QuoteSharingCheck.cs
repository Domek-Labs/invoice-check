namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Rule 3 of ADR 0014: two party values of the same kind (name, address, VAT ID, IBAN) need a
/// pair of non-overlapping admissible occurrences, one for each quote; otherwise the value fails
/// with <c>quote shared with</c> the first such partner in walk order. A partner without
/// admissible occurrences (it failed rule 2) cannot share an occurrence and makes no value fail.
/// Decision: docs/adr/0014-quote-scope.md
/// </summary>
internal static class QuoteSharingCheck
{
    /// <summary>Reason for a party value whose quote shares every occurrence with <paramref name="otherPath"/>.</summary>
    public static string QuoteSharedWith(string otherPath) => $"quote shared with {otherPath}";

    /// <summary>
    /// Every candidate without a reason yet (<paramref name="hasReason"/>) that shares its quote,
    /// with its partner, in candidate order. Decided on the state before any of them is
    /// recorded, so the outcome does not depend on the order the pairs are visited in.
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
                && !HasSeparateOccurrences(value.Admissible, other.Admissible));
            if (partner is not null)
            {
                shared.Add((value.Value.Path, partner.Value.Path));
            }
        }

        return shared;
    }

    private static string? PartyKind(string path) =>
        FieldPath.TryParse(path, out var parsed) && parsed.IsParty ? parsed.Field : null;

    /// <summary><c>true</c> when one occurrence of each list exists such that the two do not overlap.</summary>
    private static bool HasSeparateOccurrences(IReadOnlyList<SourceOccurrence> first, IReadOnlyList<SourceOccurrence> second) =>
        first.Any(a => second.Any(b => !a.Overlaps(b)));
}
