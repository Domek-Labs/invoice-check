using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Sum of the tax-line taxes = tax total. Not applicable when the tax total is missing, the tax
/// breakdown is empty, or any tax line misses its tax (a missing tax is not zero).
/// <c>Field</c> is <c>TaxTotal</c>.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class TaxTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.TaxTotal);

    /// <inheritdoc />
    public string Id => RuleIds.TaxTotal;

    /// <inheritdoc />
    public string Description => "The tax total equals the sum of the taxes in the tax breakdown.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var missing = new List<string>();
        if (invoice.TaxTotal.Value is null)
        {
            missing.Add("tax total");
        }

        if (invoice.TaxBreakdown.Count == 0)
        {
            missing.Add("tax breakdown");
        }

        var linesWithoutTax = invoice.TaxBreakdown
            .Select((line, i) => (line, number: i + 1))
            .Where(x => x.line.Tax.Value is null)
            .Select(x => x.number)
            .ToList();
        if (linesWithoutTax.Count > 0)
        {
            missing.Add($"tax of {(linesWithoutTax.Count == 1 ? "tax line" : "tax lines")} {string.Join(", ", linesWithoutTax)}");
        }

        if (missing.Count > 0)
        {
            return new RuleResult(Id, RuleStatus.NotApplicable, $"Missing: {Amounts.JoinNames(missing)}.", FieldName);
        }

        var computed = invoice.TaxBreakdown.Sum(line => line.Tax.Value!.Value);
        var found = invoice.TaxTotal.Value!.Value;
        var basis = $"sum of {Amounts.Count(invoice.TaxBreakdown.Count, "tax line")}";
        return Amounts.Matches(computed, found)
            ? new RuleResult(Id, RuleStatus.Pass, $"Tax total matches the {basis}.", FieldName)
            : new RuleResult(Id, RuleStatus.Fail, $"Tax total: {Amounts.ExpectedFound(computed, found)} ({basis}).", FieldName);
    }
}
