namespace InvoiceCheck.Domain;

// The invoice model shared by extraction and validation.
// Decision: docs/adr/0003-invoice-model-and-rule-contract.md
//
// Conventions (see the ADR):
// - Every optional field is a non-null Extracted<T> that defaults to Extracted<T>.Missing;
//   a field is never null itself, only its Value can be.
// - Money, quantities and rates are decimal; the issue date is DateOnly; currency, VAT ID and
//   IBAN are strings.
// - A tax rate is a percentage: 19 means 19 %, not 0.19.

/// <summary>An invoice as extracted from its text. Only the line-item list is required; it may be empty.</summary>
public sealed record Invoice(IReadOnlyList<LineItem> LineItems)
{
    /// <summary>Invoice number.</summary>
    public Extracted<string?> Number { get; init; } = Extracted<string?>.Missing;

    /// <summary>Issue date.</summary>
    public Extracted<DateOnly?> IssueDate { get; init; } = Extracted<DateOnly?>.Missing;

    /// <summary>The party issuing the invoice.</summary>
    public Party Supplier { get; init; } = Party.Empty;

    /// <summary>The party the invoice is addressed to.</summary>
    public Party Recipient { get; init; } = Party.Empty;

    /// <summary>Currency as printed or as an ISO 4217 code, e.g. "EUR".</summary>
    public Extracted<string?> Currency { get; init; } = Extracted<string?>.Missing;

    /// <summary>
    /// The sentence stating that the supply is exempt from VAT, as printed (e.g. with its legal
    /// reference). Presence only: code never judges whether the exemption applies. With an empty
    /// <see cref="TaxBreakdown"/> it stands in for the tax breakdown (mandatory fields) and lets
    /// the gross total be checked against the net total with no tax.
    /// Decision: docs/adr/0003-invoice-model-and-rule-contract.md (amendment of 2026-12-01)
    /// </summary>
    public Extracted<string?> TaxExemptionNote { get; init; } = Extracted<string?>.Missing;

    /// <summary>Tax breakdown, one line per rate. Empty when none was extracted.</summary>
    public IReadOnlyList<TaxLine> TaxBreakdown { get; init; } = [];

    /// <summary>Sum of all net amounts.</summary>
    public Extracted<decimal?> NetTotal { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Sum of all tax amounts.</summary>
    public Extracted<decimal?> TaxTotal { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Amount due including tax.</summary>
    public Extracted<decimal?> GrossTotal { get; init; } = Extracted<decimal?>.Missing;
}

/// <summary>Supplier or recipient of an invoice.</summary>
public sealed record Party
{
    /// <summary>A party of which nothing was extracted.</summary>
    public static Party Empty { get; } = new();

    /// <summary>Name of the person or business.</summary>
    public Extracted<string?> Name { get; init; } = Extracted<string?>.Missing;

    /// <summary>Postal address as printed.</summary>
    public Extracted<string?> Address { get; init; } = Extracted<string?>.Missing;

    /// <summary>VAT identification number.</summary>
    public Extracted<string?> VatId { get; init; } = Extracted<string?>.Missing;

    /// <summary>Bank account number (IBAN).</summary>
    public Extracted<string?> Iban { get; init; } = Extracted<string?>.Missing;
}

/// <summary>One position of the invoice.</summary>
public sealed record LineItem
{
    /// <summary>Description of the goods or service.</summary>
    public Extracted<string?> Description { get; init; } = Extracted<string?>.Missing;

    /// <summary>Quantity.</summary>
    public Extracted<decimal?> Quantity { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>
    /// The unit printed for the quantity, as printed (e.g. <c>h</c>, <c>pcs</c>, <c>month</c>,
    /// <c>%</c>). A unit of <c>%</c> makes the quantity a percentage of the unit price in
    /// <c>line-item-amount</c>.
    /// Decision: docs/adr/0003-invoice-model-and-rule-contract.md, docs/adr/0004-arithmetic-rules.md
    /// (amendments of 2026-12-01, unit)
    /// </summary>
    public Extracted<string?> Unit { get; init; } = Extracted<string?>.Missing;

    /// <summary>Net price per unit.</summary>
    public Extracted<decimal?> UnitPrice { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Net amount of the line.</summary>
    public Extracted<decimal?> NetAmount { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Tax rate in percent (19 means 19 %).</summary>
    public Extracted<decimal?> TaxRate { get; init; } = Extracted<decimal?>.Missing;
}

/// <summary>Net and tax amount for one tax rate.</summary>
public sealed record TaxLine
{
    /// <summary>Tax rate in percent (19 means 19 %).</summary>
    public Extracted<decimal?> Rate { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Net amount taxed at this rate.</summary>
    public Extracted<decimal?> Net { get; init; } = Extracted<decimal?>.Missing;

    /// <summary>Tax amount at this rate.</summary>
    public Extracted<decimal?> Tax { get; init; } = Extracted<decimal?>.Missing;
}
