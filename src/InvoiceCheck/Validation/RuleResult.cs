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
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md
/// </summary>
/// <param name="RuleId">Id of the rule that produced the result.</param>
/// <param name="Status">Pass, fail or not applicable.</param>
/// <param name="Reason">Human-readable explanation in English.</param>
/// <param name="Field">The invoice field the result is about, if any (e.g. "GrossTotal").</param>
public sealed record RuleResult(string RuleId, RuleStatus Status, string Reason, string? Field = null);
