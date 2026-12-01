namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Stable ids of the arithmetic, identifier, mandatory-fields and source-quote rules. They are the public sort
/// key of results (ADR 0003), so renaming one changes the result order.
/// Decision: docs/adr/0004-arithmetic-rules.md (arithmetic rules),
/// docs/adr/0005-identifier-rules.md (identifier rules),
/// docs/adr/0006-mandatory-fields-austrian-vat.md (mandatory-fields rule),
/// docs/adr/0007-model-proposes-code-decides.md (source-quote rule)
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

    /// <summary>Mandatory invoice fields under § 11 of the Austrian VAT Act, full or small invoice.</summary>
    public const string MandatoryFields = "mandatory-fields";

    /// <summary>Every extracted value carries a quote that occurs in the source text and matches the value.</summary>
    public const string SourceQuote = "source-quote";
}
