namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// A value that passed the checks of ADR 0007 (quote present, found, value derivable), with its
/// occurrences within the line span of ADR 0014 rule 2. Input to the sharing and locality checks.
/// <see cref="Placements"/> is set only for an address value that passed every earlier check
/// (rules 1 and 2 and the part check); rule 3 then compares the found parts instead of the quote.
/// It is null for every other value, and for an address with a reason, which rule 3 compares
/// through <see cref="Admissible"/>.
/// Decision: docs/adr/0014-quote-scope.md
/// </summary>
internal sealed record QuoteCandidate(InvoiceValue Value, IReadOnlyList<SourceOccurrence> Admissible, IReadOnlyList<AddressPlacement>? Placements = null);
