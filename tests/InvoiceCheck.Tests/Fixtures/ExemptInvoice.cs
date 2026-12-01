using System.Text.Json.Nodes;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace InvoiceCheck.Tests.Fixtures;

/// <summary>
/// One invented VAT-exempt invoice: its PDF (built in code) and the model answer that extracts it
/// correctly. No tax lines, no tax total, net total = gross total = 500.00, and a note that states
/// the exemption in place of the tax breakdown. Above EUR 400 gross, so it exercises the
/// full-invoice list of § 11 (1) UStG, and it carries the supplier VAT ID that list still
/// requires. Names and addresses are placeholders; the VAT ID uses the user-assigned country
/// code QZ, which no country has.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md, docs/adr/0006-mandatory-fields-austrian-vat.md
/// (amendments of 2026-12-01, tax exemption note)
/// </summary>
public static class ExemptInvoice
{
    /// <summary>The printed exemption sentence.</summary>
    public const string Note = "This supply is exempt from VAT under § 6 UStG.";

    /// <summary>The lines of the invoice, top to bottom.</summary>
    public static readonly IReadOnlyList<string> Lines =
    [
        "Invoice EX-2026-0031",
        "Date 03.03.2026",
        "Sample Exempt Practice",
        "3 Sample Lane, 1030 Sampletown",
        "VAT ID QZ 111 222 333",
        "Bill to Placeholder Client Ltd",
        "4 Example Square, 1040 Exampleville",
        "Currency EUR",
        "Advisory session 5 x 100,00 = 500,00",
        "Net total 500,00",
        Note,
        "Gross total EUR 500,00",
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
        ["number"] = Value("EX-2026-0031", "Invoice EX-2026-0031"),
        ["issueDate"] = Value("2026-03-03", "Date 03.03.2026"),
        ["supplier"] = new JsonObject
        {
            ["name"] = Value("Sample Exempt Practice", "Sample Exempt Practice"),
            ["address"] = Value("3 Sample Lane, 1030 Sampletown", "3 Sample Lane, 1030 Sampletown"),
            ["vatId"] = Value("QZ111222333", "VAT ID QZ 111 222 333"),
            ["iban"] = null,
        },
        ["recipient"] = new JsonObject
        {
            ["name"] = Value("Placeholder Client Ltd", "Bill to Placeholder Client Ltd"),
            ["address"] = Value("4 Example Square, 1040 Exampleville", "4 Example Square, 1040 Exampleville"),
            ["vatId"] = null,
            ["iban"] = null,
        },
        ["currency"] = Value("EUR", "Currency EUR"),
        ["taxExemptionNote"] = Value(Note, Note),
        ["lineItems"] = new JsonArray
        {
            new JsonObject
            {
                ["description"] = Value("Advisory session", "Advisory session 5 x 100,00 = 500,00"),
                ["quantity"] = Value(5m, "Advisory session 5 x 100,00 = 500,00"),
                ["unit"] = null,
                ["unitPrice"] = Value(100.00m, "Advisory session 5 x 100,00 = 500,00"),
                ["netAmount"] = Value(500.00m, "Advisory session 5 x 100,00 = 500,00"),
                ["taxRate"] = null,
            },
        },
        ["taxBreakdown"] = new JsonArray(),
        ["netTotal"] = Value(500.00m, "Net total 500,00"),
        ["taxTotal"] = null,
        ["grossTotal"] = Value(500.00m, "Gross total EUR 500,00"),
    };

    private static JsonObject Value(string value, string quote) => new() { ["value"] = value, ["sourceQuote"] = quote };

    private static JsonObject Value(decimal value, string quote) => new() { ["value"] = value, ["sourceQuote"] = quote };
}
