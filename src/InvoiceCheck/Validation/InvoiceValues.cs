using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation;

/// <summary>How an extracted value is compared with its quote and how it is shown.</summary>
public enum ValueKind
{
    /// <summary>Free text: contained in the quote.</summary>
    Text,

    /// <summary>VAT ID or IBAN: contained in the quote, whitespace ignored on both sides.</summary>
    Identifier,

    /// <summary>Currency: printed form or ISO code.</summary>
    Currency,

    /// <summary>A quantity or a tax rate: one of the numbers in the quote.</summary>
    Number,

    /// <summary>A money amount: one of the numbers in the quote, shown with at least two decimals.</summary>
    Money,

    /// <summary>A date: one of the dates in the quote.</summary>
    Date,
}

/// <summary>
/// One extracted value of an invoice with its field path.
/// <see cref="Value"/> is a <see cref="string"/>, <see cref="decimal"/> or <see cref="DateOnly"/>,
/// or <c>null</c>.
/// </summary>
/// <param name="Path">Field path, e.g. <c>Supplier.Name</c> or <c>LineItems[1].NetAmount</c> (1-based).</param>
/// <param name="Kind">How the value is compared and shown.</param>
/// <param name="Value">The extracted value, or <c>null</c>.</param>
/// <param name="SourceQuote">The quote the model gave for the value, or <c>null</c>.</param>
public sealed record InvoiceValue(string Path, ValueKind Kind, object? Value, string? SourceQuote)
{
    /// <summary>
    /// <c>true</c> when the value is <c>null</c>, or a text value that is empty or
    /// whitespace-only. This is the one notion of a missing value: the source-quote rule skips
    /// exactly these values (ADR 0007), and the report never shows them as checked (ADR 0011).
    /// </summary>
    public bool IsMissing => Value is null || (Value is string text && string.IsNullOrWhiteSpace(text));
}

/// <summary>
/// Walks every extracted value of an invoice in one fixed order: <c>Number</c>,
/// <c>IssueDate</c>, <c>Supplier.*</c>, <c>Recipient.*</c>, <c>Currency</c>,
/// <c>TaxExemptionNote</c>, <c>LineItems[i].*</c>, <c>TaxBreakdown[i].*</c>, <c>NetTotal</c>, <c>TaxTotal</c>,
/// <c>GrossTotal</c>; list indices are 1-based. Missing values are included, so every field
/// path appears once. The source-quote rule and the check report share this walk, so a path a
/// rule names is the path a verdict carries.
/// Decision: docs/adr/0007-model-proposes-code-decides.md (walk order and path notation;
/// <c>TaxExemptionNote</c> after <c>Currency</c>: amendment of 2026-12-01;
/// <c>LineItems[i].Unit</c> after <c>Quantity</c>: ADR 0003, amendment of 2026-12-01, unit),
/// docs/adr/0011-extraction-pipeline.md (shared with the report),
/// docs/adr/0019-typed-field-path.md (paths built through <see cref="FieldPath"/>)
/// </summary>
public static class InvoiceValues
{
    /// <summary>Every value of <paramref name="invoice"/> in walk order.</summary>
    public static IReadOnlyList<InvoiceValue> Walk(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var values = new List<InvoiceValue>();
        Add(values, FieldPath.Value("Number"), ValueKind.Text, invoice.Number);
        Add(values, FieldPath.Value("IssueDate"), invoice.IssueDate);
        AddParty(values, FieldPath.SupplierName, invoice.Supplier);
        AddParty(values, FieldPath.RecipientName, invoice.Recipient);
        Add(values, FieldPath.Value("Currency"), ValueKind.Currency, invoice.Currency);
        Add(values, FieldPath.Value("TaxExemptionNote"), ValueKind.Text, invoice.TaxExemptionNote);

        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var index = i + 1;
            Add(values, FieldPath.LineItem(index, "Description"), ValueKind.Text, line.Description);
            Add(values, FieldPath.LineItem(index, "Quantity"), ValueKind.Number, line.Quantity);
            Add(values, FieldPath.LineItem(index, "Unit"), ValueKind.Text, line.Unit);
            Add(values, FieldPath.LineItem(index, "UnitPrice"), ValueKind.Money, line.UnitPrice);
            Add(values, FieldPath.LineItem(index, "NetAmount"), ValueKind.Money, line.NetAmount);
            Add(values, FieldPath.LineItem(index, "TaxRate"), ValueKind.Number, line.TaxRate);
        }

        for (var i = 0; i < invoice.TaxBreakdown.Count; i++)
        {
            var line = invoice.TaxBreakdown[i];
            var index = i + 1;
            Add(values, FieldPath.TaxLine(index, "Rate"), ValueKind.Number, line.Rate);
            Add(values, FieldPath.TaxLine(index, "Net"), ValueKind.Money, line.Net);
            Add(values, FieldPath.TaxLine(index, "Tax"), ValueKind.Money, line.Tax);
        }

        Add(values, FieldPath.Value("NetTotal"), ValueKind.Money, invoice.NetTotal);
        Add(values, FieldPath.Value("TaxTotal"), ValueKind.Money, invoice.TaxTotal);
        Add(values, FieldPath.Value("GrossTotal"), ValueKind.Money, invoice.GrossTotal);
        return values;
    }

    private static void AddParty(List<InvoiceValue> values, string party, Party value)
    {
        Add(values, FieldPath.Party(party, "Name"), ValueKind.Text, value.Name);
        Add(values, FieldPath.Party(party, "Address"), ValueKind.Text, value.Address);
        Add(values, FieldPath.Party(party, "VatId"), ValueKind.Identifier, value.VatId);
        Add(values, FieldPath.Party(party, "Iban"), ValueKind.Identifier, value.Iban);
    }

    private static void Add(List<InvoiceValue> values, FieldPath path, ValueKind kind, Extracted<string?> value) =>
        values.Add(new InvoiceValue(path.ToString(), kind, value.Value, value.SourceQuote));

    private static void Add(List<InvoiceValue> values, FieldPath path, ValueKind kind, Extracted<decimal?> value) =>
        values.Add(new InvoiceValue(path.ToString(), kind, value.Value, value.SourceQuote));

    private static void Add(List<InvoiceValue> values, FieldPath path, Extracted<DateOnly?> value) =>
        values.Add(new InvoiceValue(path.ToString(), ValueKind.Date, value.Value, value.SourceQuote));
}
