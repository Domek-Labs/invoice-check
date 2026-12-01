namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Stable ids of the arithmetic rules. They are the public sort key of results (ADR 0003), so
/// renaming one changes the result order.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
public static class RuleIds
{
    /// <summary>Per line: quantity × unit price = net amount.</summary>
    public const string LineItemAmount = "line-item-amount";

    /// <summary>Per tax line: net × rate / 100 = tax.</summary>
    public const string TaxPerRate = "tax-per-rate";

    /// <summary>Sum of line net amounts = net total.</summary>
    public const string NetTotal = "net-total";

    /// <summary>Sum of tax-line taxes = tax total.</summary>
    public const string TaxTotal = "tax-total";

    /// <summary>Net total + tax total = gross total.</summary>
    public const string GrossTotal = "gross-total";
}
