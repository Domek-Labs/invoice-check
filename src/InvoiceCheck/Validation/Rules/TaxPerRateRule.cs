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
    public string Description => "Each tax line's tax equals its net amount times its rate in percent.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var check = new PerLineCheck(Id, "tax line", i => FieldPath.TaxLine(i, "Tax"));
        for (var i = 0; i < invoice.TaxBreakdown.Count; i++)
        {
            var line = invoice.TaxBreakdown[i];
            var missing = new List<string>();
            if (line.Net.Value is null)
            {
                missing.Add("net");
            }

            if (line.Rate.Value is null)
            {
                missing.Add("rate");
            }

            if (line.Tax.Value is null)
            {
                missing.Add("tax");
            }

            if (missing.Count > 0)
            {
                check.Skip(i, missing);
                continue;
            }

            check.Check(i, line.Net.Value!.Value * line.Rate.Value!.Value / 100m, line.Tax.Value!.Value);
        }

        return check.Result(invoice.TaxBreakdown.Count);
    }
}
