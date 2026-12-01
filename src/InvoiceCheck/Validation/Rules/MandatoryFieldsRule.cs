using System.Globalization;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Mandatory invoice fields under § 11 of the Austrian VAT Act (UStG): presence only, never
/// correctness. A gross total above <see cref="SmallInvoiceLimit"/> (or a missing gross total)
/// is checked against the full-invoice list, otherwise against the small-invoice list; above
/// <see cref="RecipientVatIdLimit"/> the recipient's VAT ID is required as well. A currency other
/// than EUR is not applicable; EUR is the code <c>EUR</c> (any case), the symbol <c>€</c>, or one
/// of the EUR currency names of <see cref="CurrencyNames"/> (<c>Euro</c>, <c>Euros</c>, any
/// case; amendment of 2026-12-01 in docs/adr/0007-model-proposes-code-decides.md). One result: <c>Fail</c> lists every missing field path in a fixed
/// order, in the reason and in <c>Fields</c>, and names the first one in <c>Field</c>;
/// <c>Field</c> is null and <c>Fields</c> empty on Pass and NotApplicable. A line item without a
/// quantity is accepted when it has a description and a net amount, and the reason names every
/// such line (amendment of 2026-12-01 in docs/adr/0006-mandatory-fields-austrian-vat.md). A
/// present tax exemption note with an empty tax breakdown stands in for the tax breakdown on the
/// full list and for the tax rate on the small list, and the reason says so (amendment of
/// 2026-12-01, tax exemption note, in docs/adr/0006-mandatory-fields-austrian-vat.md).
/// Decision: docs/adr/0006-mandatory-fields-austrian-vat.md,
/// docs/adr/0007-model-proposes-code-decides.md (<c>Fields</c>)
/// </summary>
public sealed class MandatoryFieldsRule : IValidationRule
{
    /// <summary>
    /// Largest gross total (EUR, inclusive) of a small invoice, § 11 (6) UStG. Above it the
    /// full-invoice list of § 11 (1) applies.
    /// </summary>
    public const decimal SmallInvoiceLimit = 400.00m;

    /// <summary>
    /// Gross total (EUR, exclusive) above which the recipient's VAT ID is mandatory,
    /// § 11 (1) no. 3 lit. b UStG.
    /// </summary>
    public const decimal RecipientVatIdLimit = 10_000.00m;

    /// <summary>
    /// Path used for the small-invoice "tax rate" requirement, which is met by any tax-line rate
    /// or line-item tax rate: <see cref="FieldPath.TaxRate"/> in string form.
    /// </summary>
    public const string TaxRateField = FieldPath.TaxRateName;

    /// <summary>The note in the reason when a tax exemption note stands in for the tax breakdown.</summary>
    public const string ExemptionNoteText = "tax exemption note instead of tax breakdown";

    /// <inheritdoc />
    public string Id => RuleIds.MandatoryFields;

    /// <inheritdoc />
    public string Description =>
        "The invoice contains the mandatory fields of the Austrian VAT Act: the full list above EUR 400 gross, the small-invoice list up to EUR 400.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        // Currency first: without EUR the thresholds say nothing, so no list applies.
        var currency = invoice.Currency.Value?.Trim();
        var currencyMissing = string.IsNullOrEmpty(currency);
        if (!currencyMissing && !IsEuro(currency!))
        {
            return new RuleResult(Id, RuleStatus.NotApplicable, $"Thresholds are in EUR; currency {currency} not checked.");
        }

        var notes = new List<string>();
        var gross = invoice.GrossTotal.Value;
        bool small;
        bool recipientVatIdRequired;
        if (gross is null)
        {
            // The stricter list; the 10,000 threshold cannot be shown to be exceeded.
            small = false;
            recipientVatIdRequired = false;
            notes.Add("gross total missing, checked as full invoice");
        }
        else
        {
            small = gross.Value <= SmallInvoiceLimit;
            recipientVatIdRequired = gross.Value > RecipientVatIdLimit;
            notes.Add($"gross total {gross.Value.ToString("0.00", CultureInfo.InvariantCulture)}");
            if (recipientVatIdRequired)
            {
                notes.Add("recipient VAT ID required");
            }
        }

        if (currencyMissing)
        {
            notes.Add("currency missing, treated as EUR");
        }

        // Lines accepted without a quantity are known only after the line walk; their notes
        // follow the gross-total and currency notes, in line order.
        var acceptedWithoutQuantity = new List<int>();
        var exemptionNote = HasExemptionNoteInsteadOfBreakdown(invoice);
        var missing = small
            ? MissingSmall(invoice, exemptionNote, acceptedWithoutQuantity)
            : MissingFull(invoice, recipientVatIdRequired, exemptionNote, acceptedWithoutQuantity);
        foreach (var lineNumber in acceptedWithoutQuantity)
        {
            notes.Add($"quantity not printed on line {lineNumber.ToString(CultureInfo.InvariantCulture)}, accepted as a service with description and amount");
        }

        if (exemptionNote)
        {
            notes.Add(ExemptionNoteText);
        }

        var prefix = $"{(small ? "small invoice" : "full invoice")} ({string.Join("; ", notes)})";

        return missing.Count > 0
            ? RuleResult.ForFields(Id, RuleStatus.Fail, $"{prefix}: missing: {string.Join(", ", missing)}.", missing)
            : new RuleResult(Id, RuleStatus.Pass, $"{prefix}: all mandatory fields present.");
    }

    private static bool IsEuro(string currency) =>
        string.Equals(currency, "EUR", StringComparison.OrdinalIgnoreCase)
        || currency == "€"
        || CurrencyNames.IsoOf(currency) == "EUR";

    /// <summary>Full invoice, § 11 (1) UStG, in the order of the mapping table in ADR 0006.</summary>
    private static List<string> MissingFull(Invoice invoice, bool recipientVatIdRequired, bool exemptionNote, List<int> acceptedWithoutQuantity)
    {
        var missing = new List<string>();
        Require(missing, invoice.Supplier.Name, FieldPath.Supplier("Name"));
        Require(missing, invoice.Supplier.Address, FieldPath.Supplier("Address"));
        Require(missing, invoice.Recipient.Name, FieldPath.Recipient("Name"));
        Require(missing, invoice.Recipient.Address, FieldPath.Recipient("Address"));
        Require(missing, invoice.Supplier.VatId, FieldPath.Supplier("VatId"));
        if (recipientVatIdRequired)
        {
            Require(missing, invoice.Recipient.VatId, FieldPath.Recipient("VatId"));
        }

        Require(missing, invoice.IssueDate, FieldPath.Value("IssueDate"));
        Require(missing, invoice.Number, FieldPath.Value("Number"));
        RequireLineItems(missing, invoice, acceptedWithoutQuantity);

        if (invoice.TaxBreakdown.Count == 0 && !exemptionNote)
        {
            missing.Add(FieldPath.TaxBreakdown.ToString());
        }

        for (var i = 0; i < invoice.TaxBreakdown.Count; i++)
        {
            var line = invoice.TaxBreakdown[i];
            Require(missing, line.Net, FieldPath.TaxLine(i + 1, "Net"));
            Require(missing, line.Rate, FieldPath.TaxLine(i + 1, "Rate"));
            Require(missing, line.Tax, FieldPath.TaxLine(i + 1, "Tax"));
        }

        return missing;
    }

    /// <summary>Small invoice, § 11 (6) UStG, in the order of the mapping table in ADR 0006.</summary>
    private static List<string> MissingSmall(Invoice invoice, bool exemptionNote, List<int> acceptedWithoutQuantity)
    {
        var missing = new List<string>();
        Require(missing, invoice.Supplier.Name, FieldPath.Supplier("Name"));
        Require(missing, invoice.Supplier.Address, FieldPath.Supplier("Address"));
        Require(missing, invoice.IssueDate, FieldPath.Value("IssueDate"));
        RequireLineItems(missing, invoice, acceptedWithoutQuantity);

        var anyRate = invoice.TaxBreakdown.Any(t => t.Rate.HasValue) || invoice.LineItems.Any(l => l.TaxRate.HasValue);
        if (!anyRate && !exemptionNote)
        {
            missing.Add(FieldPath.TaxRate.ToString());
        }

        Require(missing, invoice.GrossTotal, FieldPath.Value("GrossTotal"));
        return missing;
    }

    /// <summary>
    /// <c>true</c> when a tax exemption note is present and the tax breakdown is empty: the note
    /// then stands in for the breakdown (full list) and the tax rate (small list). A note beside
    /// a non-empty breakdown changes nothing. Presence only; whether the exemption applies is not
    /// judged. Decision: docs/adr/0006-mandatory-fields-austrian-vat.md (amendment of 2026-12-01,
    /// tax exemption note).
    /// </summary>
    private static bool HasExemptionNoteInsteadOfBreakdown(Invoice invoice) =>
        invoice.TaxBreakdown.Count == 0 && !string.IsNullOrWhiteSpace(invoice.TaxExemptionNote.Value);

    /// <summary>
    /// Every line needs a description. A line without a quantity is accepted when it has a
    /// description and a net amount (kind and scope of a service, § 11 (1) no. 4 UStG); its
    /// 1-based number is added to <paramref name="acceptedWithoutQuantity"/>. Code cannot tell
    /// goods from services, so the acceptance is always named in the reason. Decision:
    /// docs/adr/0006-mandatory-fields-austrian-vat.md (amendment of 2026-12-01).
    /// </summary>
    private static void RequireLineItems(List<string> missing, Invoice invoice, List<int> acceptedWithoutQuantity)
    {
        if (invoice.LineItems.Count == 0)
        {
            missing.Add(FieldPath.LineItems.ToString());
        }

        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var hasDescription = !string.IsNullOrWhiteSpace(line.Description.Value);
            if (!line.Quantity.HasValue && hasDescription && line.NetAmount.HasValue)
            {
                acceptedWithoutQuantity.Add(i + 1);
            }
            else
            {
                Require(missing, line.Quantity, FieldPath.LineItem(i + 1, "Quantity"));
            }

            Require(missing, line.Description, FieldPath.LineItem(i + 1, "Description"));
        }
    }

    private static void Require(List<string> missing, Extracted<string?> value, FieldPath path)
    {
        if (string.IsNullOrWhiteSpace(value.Value))
        {
            missing.Add(path.ToString());
        }
    }

    private static void Require<T>(List<string> missing, Extracted<T?> value, FieldPath path)
        where T : struct
    {
        if (!value.HasValue)
        {
            missing.Add(path.ToString());
        }
    }
}
