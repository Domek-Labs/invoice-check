using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Sum of the line net amounts = net total. Not applicable when the net total is missing, the
/// invoice has no line items, or any line misses its net amount (a missing amount is not zero).
/// <c>Field</c> is <c>NetTotal</c>.
/// The check itself is <see cref="SumOfParts"/>, shared with the sibling total rule.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class NetTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.NetTotal);

    private static readonly SumOfParts Sum = new("net total", "line items", "line", "net amount");

    /// <inheritdoc />
    public string Id => RuleIds.NetTotal;

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        return Sum.Check(Id, FieldName, invoice.NetTotal.Value, invoice.LineItems.Select(line => line.NetAmount.Value).ToList());
    }
}
