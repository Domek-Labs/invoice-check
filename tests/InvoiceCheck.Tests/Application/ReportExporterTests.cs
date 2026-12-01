using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InvoiceCheck.Application;
using InvoiceCheck.Domain;
using InvoiceCheck.Pages;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;
using InvoiceCheck.Web;

namespace InvoiceCheck.Tests.Application;

/// <summary>
/// The JSON and CSV downloads of a report. Every invoice here is invented; nothing calls a model.
/// Decision: docs/adr/0013-session-settings-and-export.md
/// </summary>
public class ReportExporterTests
{
    private const string Header = "section,field,value,source quote,status,reason";

    // ---- JSON ---------------------------------------------------------------------------------

    [Fact]
    public void JsonBytesAreTheSerializedReportWithoutBom()
    {
        foreach (var report in new[] { Report(), CheckReport.Unreadable("text", "$.number: expected an object") })
        {
            var bytes = ReportExporter.JsonBytes(report);

            Assert.Equal(Encoding.UTF8.GetBytes(CheckReportJson.Serialize(report)), bytes);
            Assert.Equal((byte)'{', bytes[0]);
            using var document = JsonDocument.Parse(bytes);
            Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        }
    }

    // ---- CSV structure ------------------------------------------------------------------------

    [Fact]
    public void CsvHasTheHeaderAndOneRowPerValueInReportOrder()
    {
        var report = Report();

        var lines = Lines(ReportExporter.Csv(report));

        Assert.Equal(Header, lines[0]);
        Assert.Equal(report.Values.Count + 1, lines.Count);
        Assert.Equal(report.Values.Select(v => v.Path), lines.Skip(1).Select(l => l.Split(',')[1]));
    }

    [Fact]
    public void CsvRowsCarrySectionStatusLabelAndJoinedReasons()
    {
        var report = Report();

        var lines = Lines(ReportExporter.Csv(report));

        // Number: header section, a failing value with two reasons joined by " | ".
        Assert.Equal("Header,Number,'=SUM(A1),'=SUM(A1),Fail,first reason | second reason", lines[1]);
        // Supplier.Name: parties section, a failing value with one reason.
        Assert.StartsWith("Parties,Supplier.Name,'-x,'-x,Fail,", Row(lines, "Supplier.Name"), StringComparison.Ordinal);
        foreach (var (value, line) in report.Values.Zip(lines.Skip(1)))
        {
            Assert.StartsWith(ResultModel.SectionTitle(value.Path) + "," + value.Path + ",", line, StringComparison.Ordinal);
            Assert.Contains("," + StatusPresentation.For(value.Status).Label + ",", line, StringComparison.Ordinal);
        }

        Assert.Contains(lines, l => l.Contains(",Pass,", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains(",Missing,", StringComparison.Ordinal));
    }

    [Fact]
    public void TheSectionColumnFollowsReportOrderNotPageOrder()
    {
        var sections = Lines(ReportExporter.Csv(Report())).Skip(1).Select(l => l.Split(',')[0]).ToList();

        // Walk order is Number, IssueDate, Supplier.*, ..., so Header comes before and after Parties.
        Assert.Equal(["Header", "Header", "Parties"], sections.Take(3));
        Assert.Contains("Header", sections.Skip(sections.LastIndexOf("Parties")));
    }

    [Fact]
    public void ANullValueOrQuoteIsAnEmptyCell()
    {
        var lines = Lines(ReportExporter.Csv(Report()));

        Assert.Contains("Header,IssueDate,,,Missing,", lines);
    }

    [Fact]
    public void CsvBytesStartWithTheUtf8BomAndUseCrlfLineEnds()
    {
        var bytes = ReportExporter.CsvBytes(Report());

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal(ReportExporter.Csv(Report()), text);
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.StartsWith(Header + "\r\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnreadableReportHasTheHeaderOnly()
    {
        var csv = ReportExporter.Csv(CheckReport.Unreadable("text", "$.number: expected an object"));

        Assert.Equal(Header + "\r\n", csv);
    }

    // ---- CSV values, quoting and the formula guard --------------------------------------------

    [Fact]
    public void ANegativeAmountStaysANumberWhileTextStartingWithMinusOrEqualsIsGuarded()
    {
        var lines = Lines(ReportExporter.Csv(Report()));

        var net = Assert.Single(lines, l => l.StartsWith("Line items,LineItems[1].NetAmount,", StringComparison.Ordinal));
        Assert.StartsWith("Line items,LineItems[1].NetAmount,-12.50,", net, StringComparison.Ordinal);
        Assert.StartsWith("Parties,Supplier.Name,'-x,", Row(lines, "Supplier.Name"), StringComparison.Ordinal);
        Assert.StartsWith("Header,Number,'=SUM(A1),", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void AFormulaInAQuoteIsGuarded()
    {
        var lines = Lines(ReportExporter.Csv(Report()));

        var row = Assert.Single(lines, l => l.StartsWith("Parties,Recipient.Name,", StringComparison.Ordinal));
        Assert.StartsWith("Parties,Recipient.Name,Placeholder Customer,'=SUM(A1),", row, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1+2", "'+1+2")]
    [InlineData("-x", "'-x")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\tTab", "'\tTab")]
    [InlineData("-12.50", "-12.50")]
    [InlineData("+3", "+3")]
    [InlineData("-0.5", "-0.5")]
    [InlineData("-12.50 EUR", "'-12.50 EUR")]
    [InlineData("-1,234.50", "'-1,234.50")]
    [InlineData("-1e5", "'-1e5")]
    [InlineData("1234.56", "1234.56")]
    [InlineData("plain text", "plain text")]
    [InlineData("", "")]
    public void TheGuardPrefixesFormulaTextButNotPlainDecimals(string cell, string expected)
    {
        Assert.Equal(expected, ReportExporter.Guard(cell));
    }

    [Fact]
    public void ACarriageReturnAtTheStartIsGuardedAndQuoted()
    {
        Assert.Equal("\"'\rx\"", ReportExporter.Cell("\rx"));
    }

    [Fact]
    public void AValueWithCommaAndQuoteIsQuotedWithTheQuoteDoubled()
    {
        var lines = Lines(ReportExporter.Csv(Report()));

        var row = Assert.Single(lines, l => l.StartsWith("Parties,Supplier.Address,", StringComparison.Ordinal));
        Assert.StartsWith("Parties,Supplier.Address,\"1 \"\"Sample\"\" Street, Sampletown\",", row, StringComparison.Ordinal);
        Assert.Equal("\"multi\nline\"", ReportExporter.Cell("multi\nline"));
        Assert.Equal("\"a,b\"", ReportExporter.Cell("a,b"));
        Assert.Equal("", ReportExporter.Cell(null));
    }

    [Fact]
    public void CsvUnderGermanCultureWritesInvariantNumbers()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var csv = ReportExporter.Csv(Report());

            Assert.Contains("Totals,NetTotal,1234.56,", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("1234,56", csv, StringComparison.Ordinal);
            Assert.Contains(",-12.50,", csv, StringComparison.Ordinal);
            Assert.Equal("'-x", ReportExporter.Guard("-x"));
            Assert.Equal("-12.50", ReportExporter.Guard("-12.50"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void TheTaxExemptionNoteIsExportedUnderTotalsInCsvAndJson()
    {
        const string note = "This supply is exempt from VAT under § 6 UStG.";
        var invoice = new Invoice([])
        {
            TaxExemptionNote = new(note, note),
            NetTotal = new(500.00m, "Net total 500,00"),
        };
        var report = CheckReport.Checked(invoice, "invented text", [new(RuleIds.SourceQuote, RuleStatus.Pass, "2 values checked")]);

        var lines = Lines(ReportExporter.Csv(report));
        var json = JsonNode.Parse(ReportExporter.JsonBytes(report))!;

        Assert.Equal("Totals", ResultModel.SectionTitle("TaxExemptionNote"));
        Assert.Equal($"Totals,TaxExemptionNote,{note},{note},Pass,", Row(lines, "TaxExemptionNote"));
        var value = Assert.Single(json["values"]!.AsArray(), v => v!["path"]!.GetValue<string>() == "TaxExemptionNote")!;
        Assert.Equal(note, value["value"]!.GetValue<string>());
        Assert.Equal(note, value["sourceQuote"]!.GetValue<string>());
        Assert.Equal("Pass", value["status"]!.GetValue<string>());
    }

    [Fact]
    public void TheUnitIsExportedUnderLineItemsInCsvAndJsonAfterTheQuantity()
    {
        var invoice = new Invoice(
        [
            new LineItem
            {
                Quantity = new(25m, "2 % 25 12,00 3,00"),
                Unit = new("%", "2 % 25 12,00 3,00"),
            },
        ]);
        var report = CheckReport.Checked(invoice, "invented text", [new(RuleIds.SourceQuote, RuleStatus.Pass, "2 values checked")]);

        var lines = Lines(ReportExporter.Csv(report));
        var json = JsonNode.Parse(ReportExporter.JsonBytes(report))!;

        Assert.Equal("Line items", ResultModel.SectionTitle("LineItems[1].Unit"));
        Assert.Equal("Line items,LineItems[1].Unit,%,\"2 % 25 12,00 3,00\",Pass,", Row(lines, "LineItems[1].Unit"));
        var paths = json["values"]!.AsArray().Select(v => v!["path"]!.GetValue<string>()).ToList();
        Assert.Equal(paths.IndexOf("LineItems[1].Quantity") + 1, paths.IndexOf("LineItems[1].Unit"));
        var value = Assert.Single(json["values"]!.AsArray(), v => v!["path"]!.GetValue<string>() == "LineItems[1].Unit")!;
        Assert.Equal("%", value["value"]!.GetValue<string>());
        Assert.Equal("2 % 25 12,00 3,00", value["sourceQuote"]!.GetValue<string>());
        Assert.Equal("Pass", value["status"]!.GetValue<string>());
    }

    [Fact]
    public void AnUnplacedValueIsExportedWithItsStatusAndTheRuleResultsUnplacedArray()
    {
        var invoice = UnplacedInvoice.Invoice();
        var report = CheckReport.Checked(invoice, UnplacedInvoice.Source, [new SourceQuoteRule().Check(invoice, UnplacedInvoice.Source)]);

        var lines = Lines(ReportExporter.Csv(report));
        var json = JsonNode.Parse(ReportExporter.JsonBytes(report))!;

        Assert.Equal(
            "Line items,LineItems[1].NetAmount,3.00,\"'= 3,00\",Line not confirmed,source-quote: quote not on the line of item 1",
            Row(lines, UnplacedInvoice.NetAmountPath));
        var value = Assert.Single(json["values"]!.AsArray(), v => v!["path"]!.GetValue<string>() == UnplacedInvoice.NetAmountPath)!;
        Assert.Equal("Unplaced", value["status"]!.GetValue<string>());
        var result = Assert.Single(json["results"]!.AsArray())!.AsObject();
        Assert.Equal(["ruleId", "status", "reason", "field", "fields", "unplaced"], result.Select(p => p.Key));
        Assert.Equal([UnplacedInvoice.NetAmountPath], result["unplaced"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Fact]
    public void EveryRuleResultCarriesAnEmptyUnplacedArrayWhenNothingIsUnplaced()
    {
        var json = JsonNode.Parse(ReportExporter.JsonBytes(Report()))!;

        Assert.All(json["results"]!.AsArray(), r => Assert.Empty(r!["unplaced"]!.AsArray()));
        Assert.Contains("\"fields\":[],\"unplaced\":[]}", CheckReportJson.Serialize(Report()), StringComparison.Ordinal);
    }

    [Fact]
    public void FileNamesUseTheIdOnly()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        Assert.Equal("invoice-check-0f8fad5b-d9cb-469f-a165-70867728950e.json", ReportExporter.FileName(id, "json"));
        Assert.Equal("invoice-check-0f8fad5b-d9cb-469f-a165-70867728950e.csv", ReportExporter.FileName(id, "csv"));
    }

    // ---- helpers ------------------------------------------------------------------------------

    /// <summary>
    /// An invented invoice with the values the CSV tests need: a formula as invoice number, text
    /// starting with <c>-</c>, a negative line amount, a formula in a quote, an address with a
    /// comma and quotes, a missing issue date and a net total of 1234.56. The source-quote rule
    /// passes, and two failing results name <c>Number</c> and one names <c>Supplier.Name</c>.
    /// </summary>
    public static CheckReport Report()
    {
        var invoice = new Invoice(
        [
            new LineItem
            {
                Description = new("Credit for returned goods", "Credit for returned goods"),
                NetAmount = new(-12.50m, "-12,50"),
            },
        ])
        {
            Number = new("=SUM(A1)", "=SUM(A1)"),
            Supplier = new Party
            {
                Name = new("-x", "-x"),
                Address = new("1 \"Sample\" Street, Sampletown", "1 \"Sample\" Street, Sampletown"),
            },
            Recipient = new Party { Name = new("Placeholder Customer", "=SUM(A1)") },
            NetTotal = new(1234.56m, "Net total 1.234,56"),
        };
        RuleResult[] results =
        [
            new(RuleIds.SourceQuote, RuleStatus.Pass, "8 values checked"),
            new("test-first", RuleStatus.Fail, "first reason", "Number"),
            new("test-second", RuleStatus.Fail, "second reason", "Number"),
            new("test-third", RuleStatus.Fail, "third reason", "Supplier.Name"),
        ];
        return CheckReport.Checked(invoice, "invented text", results);
    }

    /// <summary>The one record whose field column is <paramref name="path"/>.</summary>
    private static string Row(List<string> lines, string path) =>
        Assert.Single(lines, l => l.Split(',')[1] == path);

    /// <summary>The records of a CSV text whose fields contain no line breaks, without the BOM.</summary>
    private static List<string> Lines(string csv)
    {
        Assert.EndsWith("\r\n", csv, StringComparison.Ordinal);
        return [.. csv[..^2].Split("\r\n")];
    }
}
