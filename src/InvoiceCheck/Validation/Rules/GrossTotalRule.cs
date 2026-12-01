using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Net total + tax total = gross total. Not applicable when any of the three is missing.
/// Exception: when the tax total is missing, the tax breakdown is empty and a tax exemption note
/// is present, the tax counts as 0 and the rule checks net total = gross total (ADR 0004, tax
/// exemption). <c>Field</c> is <c>GrossTotal</c>.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public sealed class GrossTotalRule : IValidationRule
{
    private const string FieldName = nameof(Invoice.GrossTotal);

    /// <inheritdoc />
    public string Id => RuleIds.GrossTotal;

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        // One path for both cases: an exempt invoice has no tax input and adds zero tax.
        var exempt = IsTaxExempt(invoice);
        (string Name, decimal? Value)[] inputs = exempt
            ? [("net total", invoice.NetTotal.Value), ("gross total", invoice.GrossTotal.Value)]
            : [("net total", invoice.NetTotal.Value), ("tax total", invoice.TaxTotal.Value), ("gross total", invoice.GrossTotal.Value)];
        var missing = inputs.Where(input => input.Value is null).Select(input => input.Name).ToList();
        if (missing.Count > 0)
        {
            return new RuleResult(Id, RuleStatus.NotApplicable, $"Missing: {Amounts.JoinNames(missing)}.", FieldName);
        }

        var computed = invoice.NetTotal.Value!.Value + (exempt ? 0m : invoice.TaxTotal.Value!.Value);
        var found = invoice.GrossTotal.Value!.Value;
        var (matched, basis) = exempt
            ? ("net total; no tax (tax exemption note)", "no tax: tax exemption note")
            : ("net total plus tax total", "net total plus tax total");
        return Amounts.Matches(computed, found)
            ? new RuleResult(Id, RuleStatus.Pass, $"Gross total matches {matched}.", FieldName)
            : new RuleResult(Id, RuleStatus.Fail, $"Gross total: {Amounts.ExpectedFound(computed, found)} ({basis}).", FieldName);
    }

    /// <summary>
    /// No tax total, no tax breakdown, and a note that states the exemption: the note is what
    /// says the tax is zero. Without the note a missing tax total stays unknown, not zero.
    /// </summary>
    private static bool IsTaxExempt(Invoice invoice) =>
        invoice.TaxTotal.Value is null
        && invoice.TaxBreakdown.Count == 0
        && !string.IsNullOrWhiteSpace(invoice.TaxExemptionNote.Value);
}
