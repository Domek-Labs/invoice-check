namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// A value that passed the checks of ADR 0007 (quote present, found, value derivable), with its
/// occurrences within the line span of ADR 0014 rule 2. Input to the sharing and locality checks.
/// Decision: docs/adr/0014-quote-scope.md
/// </summary>
internal sealed record QuoteCandidate(InvoiceValue Value, IReadOnlyList<SourceOccurrence> Admissible);
