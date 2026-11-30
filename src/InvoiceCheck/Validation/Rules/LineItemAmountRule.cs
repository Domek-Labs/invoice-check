using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Per line item: quantity × unit price = net amount. One result for all lines; a line missing
/// an input is skipped. <c>Field</c> of a Fail is <c>LineItems[&lt;i&gt;].NetAmount</c> with a
/// 1-based index.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class LineItemAmountRule : IValidationRule
{
    /// <inheritdoc />
    public string Id => RuleIds.LineItemAmount;

    /// <inheritdoc />
    public string Description => "Each line's net amount equals quantity times unit price.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var check = new PerLineCheck(Id, "line", i => $"LineItems[{i}].NetAmount");
        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var missing = new List<string>();
            if (line.Quantity.Value is null)
            {
                missing.Add("quantity");
            }

            if (line.UnitPrice.Value is null)
            {
                missing.Add("unit price");
            }

            if (line.NetAmount.Value is null)
            {
                missing.Add("net amount");
            }

            if (missing.Count > 0)
            {
                check.Skip(i, missing);
                continue;
            }

            check.Check(i, line.Quantity.Value!.Value * line.UnitPrice.Value!.Value, line.NetAmount.Value!.Value);
        }

        return check.Result(invoice.LineItems.Count);
    }
}
