using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Validation;

/// <summary>
/// The rule set the application checks every invoice with: every rule in
/// <see cref="RuleIds"/>, once. Built once and registered as a singleton (rules hold no state).
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public static class DefaultRules
{
    /// <summary>A new rule set with every rule of the arithmetic, identifier, mandatory-fields and source-quote families.</summary>
    public static RuleSet Create() => new(
    [
        new LineItemAmountRule(),
        new TaxPerRateRule(),
        new NetTotalRule(),
        new TaxTotalRule(),
        new GrossTotalRule(),
        new VatIdRule(),
        new IbanRule(),
        new MandatoryFieldsRule(),
        new SourceQuoteRule(),
    ]);
}
