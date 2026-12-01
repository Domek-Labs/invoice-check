using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Per tax line: net × rate / 100 = tax (the rate is a percentage, ADR 0003). One result for all
/// tax lines; a tax line missing an input is skipped. <c>Field</c> of a Fail is
/// <c>TaxBreakdown[&lt;i&gt;].Tax</c> with a 1-based index.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class TaxPerRateRule : IValidationRule
{
    /// <inheritdoc />
    public string Id => RuleIds.TaxPerRate;

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var check = new PerLineCheck(Id, "tax line", i => FieldPath.TaxLine(i, "Tax"));
        for (var i = 0; i < invoice.TaxBreakdown.Count; i++)
        {
            var line = invoice.TaxBreakdown[i];
            if (check.SkipIfMissing(i, ("net", line.Net.Value), ("rate", line.Rate.Value), ("tax", line.Tax.Value)))
            {
                continue;
            }

            check.Check(i, line.Net.Value!.Value * line.Rate.Value!.Value / 100m, line.Tax.Value!.Value);
        }

        return check.Result(invoice.TaxBreakdown.Count);
    }
}
