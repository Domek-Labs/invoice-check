using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation;

/// <summary>
/// One deterministic check of an invoice. A rule holds no state and receives no configuration
/// or I/O: everything it needs is the invoice and the text the invoice was extracted from.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md
/// </summary>
public interface IValidationRule
{
    /// <summary>Stable, unique identifier of the rule; results are ordered by it (ordinal).</summary>
    string Id { get; }

    /// <summary>What the rule checks, in English.</summary>
    string Description { get; }

    /// <summary>Checks the invoice and returns a result carrying this rule's <see cref="Id"/>.</summary>
    RuleResult Check(Invoice invoice, string sourceText);
}
