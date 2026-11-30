using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Sum of the line net amounts = net total. Not applicable when the net total is missing, the
/// invoice has no line items, or any line misses its net amount (a missing amount is not zero).
/// <c>Field</c> is <c>NetTotal</c>.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class NetTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.NetTotal);

    /// <inheritdoc />
    public string Id => RuleIds.NetTotal;

    /// <inheritdoc />
    public string Description => "The net total equals the sum of the line net amounts.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var missing = new List<string>();
        if (invoice.NetTotal.Value is null)
        {
            missing.Add("net total");
        }

        if (invoice.LineItems.Count == 0)
        {
            missing.Add("line items");
        }

        var linesWithoutAmount = invoice.LineItems
            .Select((line, i) => (line, number: i + 1))
            .Where(x => x.line.NetAmount.Value is null)
            .Select(x => x.number)
            .ToList();
        if (linesWithoutAmount.Count > 0)
        {
            missing.Add($"net amount of {(linesWithoutAmount.Count == 1 ? "line" : "lines")} {string.Join(", ", linesWithoutAmount)}");
        }

        if (missing.Count > 0)
        {
            return new RuleResult(Id, RuleStatus.NotApplicable, $"Missing: {Amounts.JoinNames(missing)}.", FieldName);
        }

        var computed = invoice.LineItems.Sum(line => line.NetAmount.Value!.Value);
        var found = invoice.NetTotal.Value!.Value;
        var basis = $"sum of {Amounts.Count(invoice.LineItems.Count, "line")}";
        return Amounts.Matches(computed, found)
            ? new RuleResult(Id, RuleStatus.Pass, $"Net total matches the {basis}.", FieldName)
            : new RuleResult(Id, RuleStatus.Fail, $"Net total: {Amounts.ExpectedFound(computed, found)} ({basis}).", FieldName);
    }
}
