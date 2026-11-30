using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Net total + tax total = gross total. Not applicable when any of the three is missing.
/// <c>Field</c> is <c>GrossTotal</c>.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class GrossTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.GrossTotal);

    /// <inheritdoc />
    public string Id => RuleIds.GrossTotal;

    /// <inheritdoc />
    public string Description => "The gross total equals the net total plus the tax total.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var missing = new List<string>();
        if (invoice.NetTotal.Value is null)
        {
            missing.Add("net total");
        }

        if (invoice.TaxTotal.Value is null)
        {
            missing.Add("tax total");
        }

        if (invoice.GrossTotal.Value is null)
        {
            missing.Add("gross total");
        }

        if (missing.Count > 0)
        {
            return new RuleResult(Id, RuleStatus.NotApplicable, $"Missing: {Amounts.JoinNames(missing)}.", FieldName);
        }

        var computed = invoice.NetTotal.Value!.Value + invoice.TaxTotal.Value!.Value;
        var found = invoice.GrossTotal.Value!.Value;
        return Amounts.Matches(computed, found)
            ? new RuleResult(Id, RuleStatus.Pass, "Gross total matches net total plus tax total.", FieldName)
            : new RuleResult(Id, RuleStatus.Fail, $"Gross total: {Amounts.ExpectedFound(computed, found)} (net total plus tax total).", FieldName);
    }
}
