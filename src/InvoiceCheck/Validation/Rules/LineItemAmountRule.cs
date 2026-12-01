using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Per line item: quantity × unit price = net amount. A line whose unit, trimmed, is <c>%</c> is
/// a percentage line: quantity / 100 × unit price = net amount, and a failing percentage line is
/// named <c>line &lt;i&gt; (percent)</c> in the reason. Every other unit, and a missing unit,
/// keeps quantity × unit price. One result for all lines; a line missing an input is skipped.
/// <c>Field</c> of a Fail is <c>LineItems[&lt;i&gt;].NetAmount</c> with a 1-based index.
/// Decision: docs/adr/0004-arithmetic-rules.md (percentage lines, unit)
/// </summary>
public sealed class LineItemAmountRule : IValidationRule
{
    /// <inheritdoc />
    public string Id => RuleIds.LineItemAmount;

    /// <summary>The unit that makes a line a percentage line, compared after trimming.</summary>
    public const string PercentUnit = "%";

    /// <summary>The label a percentage line carries in the reason: <c>line 2 (percent)</c>.</summary>
    public const string PercentLabel = "percent";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var check = new PerLineCheck(Id, "line", i => FieldPath.LineItem(i, "NetAmount"));
        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            if (check.SkipIfMissing(i, ("quantity", line.Quantity.Value), ("unit price", line.UnitPrice.Value), ("net amount", line.NetAmount.Value)))
            {
                continue;
            }

            var quantity = line.Quantity.Value!.Value;
            var unitPrice = line.UnitPrice.Value!.Value;
            if (IsPercent(line))
            {
                check.Check(i, quantity / 100m * unitPrice, line.NetAmount.Value!.Value, PercentLabel);
            }
            else
            {
                check.Check(i, quantity * unitPrice, line.NetAmount.Value!.Value);
            }
        }

        return check.Result(invoice.LineItems.Count);
    }

    /// <summary><c>true</c> when the line's unit, trimmed, is <see cref="PercentUnit"/>.</summary>
    private static bool IsPercent(LineItem line) =>
        string.Equals(line.Unit.Value?.Trim(), PercentUnit, StringComparison.Ordinal);
}
