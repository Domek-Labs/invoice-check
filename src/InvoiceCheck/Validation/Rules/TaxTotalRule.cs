using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Sum of the tax-line taxes = tax total. Not applicable when the tax total is missing, the tax
/// breakdown is empty, or any tax line misses its tax (a missing tax is not zero).
/// <c>Field</c> is <c>TaxTotal</c>.
/// The check itself is <see cref="SumOfParts"/>, shared with the sibling total rule.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class TaxTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.TaxTotal);

    private static readonly SumOfParts Sum = new("tax total", "tax breakdown", "tax line", "tax");

    /// <inheritdoc />
    public string Id => RuleIds.TaxTotal;

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        return Sum.Check(Id, FieldName, invoice.TaxTotal.Value, invoice.TaxBreakdown.Select(line => line.Tax.Value).ToList());
    }
}
