namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Stable ids of the arithmetic and identifier rules. They are the public sort key of results
/// (ADR 0003), so renaming one changes the result order.
/// Decision: docs/adr/0004-arithmetic-rules.md (arithmetic rules),
/// docs/adr/0005-identifier-rules.md (identifier rules)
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

    /// <summary>VAT IDs of supplier and recipient: Austrian check digit, other EU formats.</summary>
    public const string VatId = "vat-id";

    /// <summary>IBANs of supplier and recipient: mod-97 checksum and EU/EEA country length.</summary>
    public const string Iban = "iban";
}
