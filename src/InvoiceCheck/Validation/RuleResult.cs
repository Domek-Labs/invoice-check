namespace InvoiceCheck.Validation;

/// <summary>Outcome of one rule.</summary>
public enum RuleStatus
{
    /// <summary>The check held.</summary>
    Pass,

    /// <summary>The check did not hold, or the rule could not complete.</summary>
    Fail,

    /// <summary>The check does not apply to this invoice, e.g. because a field it needs is missing.</summary>
    NotApplicable,
}

/// <summary>
/// Result of running one rule against an invoice.
/// Invariant: <see cref="Fields"/> is empty, or its first entry equals <see cref="Field"/>.
/// A consumer that needs every field a result concerns reads <see cref="Fields"/> and falls back
/// to <see cref="Field"/> when it is empty (single-field rules set only <see cref="Field"/>).
/// <see cref="Unplaced"/> lists paths the rule reports as unplaced; they never fail and never
/// share a path with <see cref="Fields"/>.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md (amendment of 2026-12-01:
/// <see cref="Unplaced"/>), docs/adr/0007-model-proposes-code-decides.md (<see cref="Fields"/>)
/// </summary>
/// <param name="RuleId">Id of the rule that produced the result.</param>
/// <param name="Status">Pass, fail or not applicable.</param>
/// <param name="Reason">Human-readable explanation in English.</param>
/// <param name="Field">The invoice field the result is about, if any (e.g. "GrossTotal").</param>
public sealed record RuleResult(string RuleId, RuleStatus Status, string Reason, string? Field = null)
{
    private static readonly IReadOnlyList<string> NoFields = Array.Empty<string>();

    /// <summary>
    /// Every field path the result concerns, in the rule's order; empty by default. When not
    /// empty, the first entry equals <see cref="Field"/>. The default is one shared empty
    /// instance, so results that leave it unset still compare equal as records.
    /// </summary>
    public IReadOnlyList<string> Fields { get; init; } = NoFields;

    /// <summary>
    /// Field paths whose value the rule found and matched but could not place (the quote is not
    /// on the line of its item, ADR 0014 rule 4), in the rule's order; empty by default. These
    /// paths do not fail: <see cref="Fields"/> and <see cref="Field"/> name only failing paths, so
    /// <see cref="Unplaced"/> and <see cref="Fields"/> never share a path. Like
    /// <see cref="Fields"/>, the default is one shared empty instance, so results that leave it
    /// unset still compare equal as records. <see cref="ForFields"/> does not set it; a rule sets
    /// it with <c>init</c> on the result.
    /// </summary>
    public IReadOnlyList<string> Unplaced { get; init; } = NoFields;

    /// <summary>
    /// A result about several fields: <see cref="Field"/> is the first of
    /// <paramref name="fields"/> (null when there are none) and <see cref="Fields"/> a copy of
    /// them, so the invariant holds by construction.
    /// </summary>
    public static RuleResult ForFields(string ruleId, RuleStatus status, string reason, IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        return fields.Count == 0
            ? new RuleResult(ruleId, status, reason)
            : new RuleResult(ruleId, status, reason, fields[0]) { Fields = [.. fields] };
    }
}
