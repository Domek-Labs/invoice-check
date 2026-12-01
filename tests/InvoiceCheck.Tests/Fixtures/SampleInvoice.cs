using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace InvoiceCheck.Tests.Fixtures;

/// <summary>
/// One invented invoice: its PDF (built in code) and the model answer that extracts it correctly.
/// Every value is present, quoted verbatim from the text and arithmetically consistent
/// (2 h × 50.00 + 1 pcs × 20.00 = 120.00 net, 20 % = 24.00 tax, 144.00 gross, a small invoice under
/// § 11 (6) UStG). Names and addresses are placeholders. VAT IDs and IBANs use the user-assigned
/// country code QZ, which no country has; the IBANs carry check digits computed with mod-97, so
/// the IBAN rule passes, and the VAT ID rule has no check for QZ (not applicable).
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public static class SampleInvoice
{
    /// <summary>Supplier IBAN, printed in groups of four.</summary>
    public static readonly string SupplierIban = Grouped(Iban("12345678901234567890"));

    /// <summary>Recipient IBAN, printed in groups of four.</summary>
    public static readonly string RecipientIban = Grouped(Iban("98765432109876543210"));

    /// <summary>The lines of the invoice, top to bottom.</summary>
    public static readonly IReadOnlyList<string> Lines =
    [
        "Invoice INV-2026-0107",
        "Date 15.11.2026",
        "Sample Supplier Ltd",
        "1 Sample Street, 1010 Sampletown",
        "VAT ID QZ 123 456 789",
        $"IBAN {SupplierIban}",
        "Bill to Placeholder Customer Ltd",
        "2 Example Road, 1020 Exampleville",
        "VAT ID QZ 987 654 321",
        $"IBAN {RecipientIban}",
        "Currency EUR",
        "Consulting hours 2 h x 50,00 = 100,00 20 %",
        "Travel flat fee 1 pcs x 20,00 = 20,00 20 %",
        "VAT 20 % on 120,00 = 24,00",
        "Net total 120,00",
        "VAT total 24,00",
        "Gross total EUR 144,00",
    ];

    /// <summary>The invoice as a one-page PDF, one text run per line.</summary>
    public static byte[] Pdf()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        for (var i = 0; i < Lines.Count; i++)
        {
            page.AddText(Lines[i], 10, new PdfPoint(50, 800 - (i * 18)), font);
        }

        return builder.Build();
    }

    /// <summary>A correct model answer for <see cref="Pdf"/>, as a mutable JSON tree.</summary>
    public static JsonObject Answer() => new()
    {
        ["number"] = Value("INV-2026-0107", "Invoice INV-2026-0107"),
        ["issueDate"] = Value("2026-11-15", "Date 15.11.2026"),
        ["supplier"] = new JsonObject
        {
            ["name"] = Value("Sample Supplier Ltd", "Sample Supplier Ltd"),
            ["address"] = Value("1 Sample Street, 1010 Sampletown", "1 Sample Street, 1010 Sampletown"),
            ["vatId"] = Value("QZ123456789", "VAT ID QZ 123 456 789"),
            ["iban"] = Value(SupplierIban.Replace(" ", string.Empty, StringComparison.Ordinal), $"IBAN {SupplierIban}"),
        },
        ["recipient"] = new JsonObject
        {
            ["name"] = Value("Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd"),
            ["address"] = Value("2 Example Road, 1020 Exampleville", "2 Example Road, 1020 Exampleville"),
            ["vatId"] = Value("QZ987654321", "VAT ID QZ 987 654 321"),
            ["iban"] = Value(RecipientIban.Replace(" ", string.Empty, StringComparison.Ordinal), $"IBAN {RecipientIban}"),
        },
        ["currency"] = Value("EUR", "Currency EUR"),
        ["taxExemptionNote"] = null,
        ["lineItems"] = new JsonArray
        {
            Line("Consulting hours", 2m, "h", 50.00m, 100.00m, "Consulting hours 2 h x 50,00 = 100,00 20 %"),
            Line("Travel flat fee", 1m, "pcs", 20.00m, 20.00m, "Travel flat fee 1 pcs x 20,00 = 20,00 20 %"),
        },
        ["taxBreakdown"] = new JsonArray
        {
            new JsonObject
            {
                ["rate"] = Value(20m, "VAT 20 % on 120,00 = 24,00"),
                ["net"] = Value(120.00m, "VAT 20 % on 120,00 = 24,00"),
                ["tax"] = Value(24.00m, "VAT 20 % on 120,00 = 24,00"),
            },
        },
        ["netTotal"] = Value(120.00m, "Net total 120,00"),
        ["taxTotal"] = Value(24.00m, "VAT total 24,00"),
        ["grossTotal"] = Value(144.00m, "Gross total EUR 144,00"),
    };

    /// <summary>The one value path the sample leaves missing: it states no VAT exemption.</summary>
    public const string NotStatedPath = "TaxExemptionNote";

    /// <summary>
    /// Every value path of the sample, in walk order (ADR 0007), 1-based. The walk includes
    /// missing values, so <c>TaxExemptionNote</c> is listed although the sample states no
    /// exemption (its value is missing).
    /// </summary>
    public static readonly IReadOnlyList<string> Paths =
    [
        "Number", "IssueDate",
        "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
        "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
        "Currency", "TaxExemptionNote",
        "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].Unit", "LineItems[1].UnitPrice", "LineItems[1].NetAmount", "LineItems[1].TaxRate",
        "LineItems[2].Description", "LineItems[2].Quantity", "LineItems[2].Unit", "LineItems[2].UnitPrice", "LineItems[2].NetAmount", "LineItems[2].TaxRate",
        "TaxBreakdown[1].Rate", "TaxBreakdown[1].Net", "TaxBreakdown[1].Tax",
        "NetTotal", "TaxTotal", "GrossTotal",
    ];

    private static JsonObject Value(string value, string quote) => new() { ["value"] = value, ["sourceQuote"] = quote };

    private static JsonObject Value(decimal value, string quote) => new() { ["value"] = value, ["sourceQuote"] = quote };

    private static JsonObject Line(string description, decimal quantity, string unit, decimal unitPrice, decimal net, string quote) => new()
    {
        ["description"] = Value(description, quote),
        ["quantity"] = Value(quantity, quote),
        ["unit"] = Value(unit, quote),
        ["unitPrice"] = Value(unitPrice, quote),
        ["netAmount"] = Value(net, quote),
        ["taxRate"] = Value(20m, quote),
    };

    /// <summary>"QZ" + check digits computed with ISO 13616 mod-97 + the BBAN.</summary>
    private static string Iban(string bban)
    {
        var rearranged = bban + "QZ00";
        var remainder = 0;
        foreach (var c in rearranged)
        {
            remainder = char.IsAsciiDigit(c)
                ? ((remainder * 10) + (c - '0')) % 97
                : ((remainder * 100) + (c - 'A' + 10)) % 97;
        }

        return "QZ" + (98 - remainder).ToString("D2", CultureInfo.InvariantCulture) + bban;
    }

    private static string Grouped(string iban)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < iban.Length; i += 4)
        {
            if (i > 0)
            {
                builder.Append(' ');
            }

            builder.Append(iban.AsSpan(i, Math.Min(4, iban.Length - i)));
        }

        return builder.ToString();
    }
}
