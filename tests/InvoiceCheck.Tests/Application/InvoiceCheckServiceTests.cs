using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using InvoiceCheck.Application;
using InvoiceCheck.Domain;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fakes;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace InvoiceCheck.Tests.Application;

// End-to-end tests of the pipeline: fixture PDF → FakeModelClient answer → every rule → report.
// The invoice and every answer are invented (SampleInvoice); no test calls a model or the network.
// Decision: docs/adr/0011-extraction-pipeline.md
public class InvoiceCheckServiceTests
{
    private static InvoiceCheckService Service(FakeModelClient client, RuleSet? rules = null) =>
        new(new PdfTextReader(), new InvoiceExtractor(client), rules ?? DefaultRules.Create());

    private static async Task<CheckReport> Check(JsonNode answer, RuleSet? rules = null)
    {
        using var pdf = new MemoryStream(SampleInvoice.Pdf());
        return await Service(new FakeModelClient(answer.ToJsonString()), rules).CheckAsync(pdf);
    }

    private static async Task<CheckReport> CheckExempt(JsonNode answer)
    {
        using var pdf = new MemoryStream(ExemptInvoice.Pdf());
        return await Service(new FakeModelClient(answer.ToJsonString())).CheckAsync(pdf);
    }

    private static ValueVerdict VerdictOf(CheckReport report, string path) => Assert.Single(report.Values, v => v.Path == path);

    private static RuleResult ResultOf(CheckReport report, string ruleId) => Assert.Single(report.Results, r => r.RuleId == ruleId);

    // ---- a correct answer ------------------------------------------------------------------

    [Fact]
    public async Task CorrectAnswerGivesAValidReportWhereEveryValuePassesWithItsQuote()
    {
        var report = await Check(SampleInvoice.Answer());

        Assert.Equal(ReportStatus.Valid, report.Status);
        Assert.Null(report.UnreadableReason);
        Assert.NotNull(report.Invoice);
        Assert.DoesNotContain(report.Results, r => r.Status == RuleStatus.Fail);
        Assert.Equal(RuleStatus.Pass, ResultOf(report, RuleIds.SourceQuote).Status);
        Assert.Equal(SampleInvoice.Paths, report.Values.Select(v => v.Path));
        Assert.Equal(ValueStatus.Missing, VerdictOf(report, SampleInvoice.NotStatedPath).Status);
        Assert.All(report.Values.Where(v => v.Path != SampleInvoice.NotStatedPath), v =>
        {
            Assert.Equal(ValueStatus.Pass, v.Status);
            Assert.False(string.IsNullOrWhiteSpace(v.SourceQuote));
            Assert.Contains(v.SourceQuote!, report.SourceText, StringComparison.Ordinal);
            Assert.Empty(v.Reasons);
        });
    }

    // ---- a VAT-exempt invoice (ADR 0006 and ADR 0004, amendments of 2026-12-01) ------------

    [Fact]
    public async Task AnExemptFullInvoiceWithItsNoteIsValid()
    {
        // ExemptInvoice is a full invoice (gross 500.00 > 400): the full list applies, with the
        // supplier VAT ID present and the note in place of the tax breakdown.
        var report = await CheckExempt(ExemptInvoice.Answer());

        Assert.Equal(ReportStatus.Valid, report.Status);
        var mandatory = ResultOf(report, RuleIds.MandatoryFields);
        Assert.Equal(RuleStatus.Pass, mandatory.Status);
        Assert.StartsWith("full invoice (", mandatory.Reason, StringComparison.Ordinal);
        Assert.Contains("tax exemption note instead of tax breakdown", mandatory.Reason, StringComparison.Ordinal);
        var gross = ResultOf(report, RuleIds.GrossTotal);
        Assert.Equal(RuleStatus.Pass, gross.Status);
        Assert.Equal("Gross total matches net total; no tax (tax exemption note).", gross.Reason);
        Assert.Equal(RuleStatus.NotApplicable, ResultOf(report, RuleIds.TaxTotal).Status);
        var note = VerdictOf(report, "TaxExemptionNote");
        Assert.Equal(ValueStatus.Pass, note.Status);
        Assert.Equal(ExemptInvoice.Note, note.Value);
        Assert.Equal(ExemptInvoice.Note, note.SourceQuote);
    }

    [Fact]
    public async Task TheExemptInvoiceWithoutTheNoteMissesTheTaxBreakdown()
    {
        var answer = ExemptInvoice.Answer();
        answer["taxExemptionNote"] = null;

        var report = await CheckExempt(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        var mandatory = ResultOf(report, RuleIds.MandatoryFields);
        Assert.Equal(RuleStatus.Fail, mandatory.Status);
        Assert.EndsWith("missing: TaxBreakdown.", mandatory.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("tax exemption note", mandatory.Reason, StringComparison.Ordinal);
        Assert.Equal(RuleStatus.NotApplicable, ResultOf(report, RuleIds.GrossTotal).Status);
    }

    [Fact]
    public async Task AnExemptionNoteWhoseQuoteIsNotInTheTextFailsSourceQuote()
    {
        const string invented = "This supply is exempt from VAT under § 99 of an invented act.";
        var answer = ExemptInvoice.Answer();
        answer["taxExemptionNote"] = new JsonObject { ["value"] = invented, ["sourceQuote"] = invented };

        var report = await CheckExempt(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        var sourceQuote = ResultOf(report, RuleIds.SourceQuote);
        Assert.Equal(RuleStatus.Fail, sourceQuote.Status);
        Assert.Equal("TaxExemptionNote: quote not found in document", sourceQuote.Reason);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "TaxExemptionNote").Status);
    }

    [Fact]
    public async Task TheModelGetsThePromptFileTheInvoiceTextAndTheSchema()
    {
        var client = new FakeModelClient(SampleInvoice.Answer().ToJsonString());
        using var pdf = new MemoryStream(SampleInvoice.Pdf());

        var report = await Service(client).CheckAsync(pdf);

        var call = Assert.Single(client.Calls);
        Assert.Equal(FilledPromptFile(), call.SystemPrompt);
        Assert.Equal(report.SourceText, call.UserPrompt);
        Assert.Equal(InvoiceSchema.Json, call.JsonSchema);
        Assert.Equal(string.Join('\n', SampleInvoice.Lines), report.SourceText);
    }

    // ---- an invented value -----------------------------------------------------------------

    [Fact]
    public async Task AnInventedValueFailsOnlyThatValueAndTheReportIsNotValid()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["name"] = new JsonObject { ["value"] = "Invented Trading Ltd", ["sourceQuote"] = "Invented Trading Ltd" };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        var sourceQuote = ResultOf(report, RuleIds.SourceQuote);
        Assert.Equal(RuleStatus.Fail, sourceQuote.Status);
        Assert.Equal("Supplier.Name", sourceQuote.Field);
        Assert.Equal(["Supplier.Name"], sourceQuote.Fields);
        Assert.Equal("Supplier.Name: quote not found in document", sourceQuote.Reason);

        var invented = VerdictOf(report, "Supplier.Name");
        Assert.Equal(ValueStatus.Fail, invented.Status);
        Assert.Equal([sourceQuote.Reason], invented.Reasons);
        Assert.All(
            report.Values.Where(v => v.Path is not "Supplier.Name" and not SampleInvoice.NotStatedPath),
            v => Assert.Equal(ValueStatus.Pass, v.Status));
    }

    [Fact]
    public async Task AFailNamingSeveralRulesKeepsTheReasonsInRuleSetOrder()
    {
        // A net total of 999.00 with a quote that is not in the text: both net-total and
        // source-quote fail and name NetTotal.
        var answer = SampleInvoice.Answer();
        answer["netTotal"] = new JsonObject { ["value"] = 999.00m, ["sourceQuote"] = "Net total 999,00" };

        var report = await Check(answer);

        var verdict = VerdictOf(report, "NetTotal");
        Assert.Equal(ValueStatus.Fail, verdict.Status);
        var expected = report.Results
            .Where(r => r.Status == RuleStatus.Fail && (r.Field == "NetTotal" || r.Fields.Contains("NetTotal")))
            .Select(r => r.Reason)
            .ToArray();
        Assert.True(expected.Length >= 2, "net-total and source-quote both name NetTotal");
        Assert.Equal(expected, verdict.Reasons);
    }

    // ---- the review examples of #9: a quote must support exactly its own field (ADR 0014) ---

    [Fact]
    public async Task ReviewExample4TheRecipientNameAsSupplierNameIsNotValid()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["name"] = new JsonObject { ["value"] = "Placeholder Customer Ltd", ["sourceQuote"] = "Bill to Placeholder Customer Ltd" };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "Supplier.Name").Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "Recipient.Name").Status);
        Assert.Equal(
            "Supplier.Name: quote shared with Recipient.Name; Recipient.Name: quote shared with Supplier.Name",
            ResultOf(report, RuleIds.SourceQuote).Reason);
    }

    // ---- two addresses printed side by side (ADR 0014, amendment #61) -----------------------

    [Fact]
    public async Task AnInvoiceWithTheAddressesSideBySideQuotedWithTheSharedBlockIsValid()
    {
        // The sample invoice with names and addresses in two columns ("From" left, "To" right).
        // The text layer joins each row into one line, so the model quotes the three-line block
        // for both addresses. Names, VAT IDs and IBANs keep separate occurrences.
        (string Left, string Right)[] columns =
        [
            ("Sample Supplier Ltd", "Placeholder Customer Ltd"),
            ("1 Sample Street", "2 Example Road"),
            ("1010 Sampletown", "1020 Exampleville"),
            ("Sampleland", "Exampleland"),
        ];
        IReadOnlyList<string> single =
        [
            .. SampleInvoice.Lines.Take(2),
            .. new[] { 4, 5, 8, 9 }.Select(i => SampleInvoice.Lines[i]),
            .. SampleInvoice.Lines.Skip(10),
        ];
        const string block = "1 Sample Street 2 Example Road\n1010 Sampletown 1020 Exampleville\nSampleland Exampleland";
        var answer = SampleInvoice.Answer();
        answer["recipient"]!["name"] = new JsonObject { ["value"] = "Placeholder Customer Ltd", ["sourceQuote"] = "Placeholder Customer Ltd" };
        answer["supplier"]!["address"] = new JsonObject { ["value"] = "1 Sample Street\n1010 Sampletown\nSampleland", ["sourceQuote"] = block };
        answer["recipient"]!["address"] = new JsonObject { ["value"] = "2 Example Road\n1020 Exampleville\nExampleland", ["sourceQuote"] = block };

        using var pdf = new MemoryStream(ColumnsPdf(single.Take(2).ToList(), columns, single.Skip(2).ToList()));
        var report = await Service(new FakeModelClient(answer.ToJsonString())).CheckAsync(pdf);

        Assert.Contains("1 Sample Street 2 Example Road\n1010 Sampletown 1020 Exampleville", report.SourceText, StringComparison.Ordinal);
        Assert.Equal(ReportStatus.Valid, report.Status);
        Assert.Equal(RuleStatus.Pass, ResultOf(report, RuleIds.SourceQuote).Status);
        Assert.Equal(ValueStatus.Pass, VerdictOf(report, "Supplier.Address").Status);
        Assert.Equal(ValueStatus.Pass, VerdictOf(report, "Recipient.Address").Status);
    }

    // A one-page PDF: the lines above, then rows of two text runs (left and right column), then
    // the lines below.
    private static byte[] ColumnsPdf(IReadOnlyList<string> above, IReadOnlyList<(string Left, string Right)> rows, IReadOnlyList<string> below)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        var y = 800.0;
        foreach (var line in above)
        {
            page.AddText(line, 10, new PdfPoint(50, y), font);
            y -= 18;
        }

        foreach (var (left, right) in rows)
        {
            page.AddText(left, 10, new PdfPoint(50, y), font);
            page.AddText(right, 10, new PdfPoint(300, y), font);
            y -= 18;
        }

        foreach (var line in below)
        {
            page.AddText(line, 10, new PdfPoint(50, y), font);
            y -= 18;
        }

        return builder.Build();
    }

    [Fact]
    public async Task ReviewExample5AValueQuotedWithTheWholeDocumentIsNotValid()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["name"] = new JsonObject { ["value"] = "Ltd", ["sourceQuote"] = string.Join('\n', SampleInvoice.Lines) };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        var verdict = VerdictOf(report, "Supplier.Name");
        Assert.Equal(ValueStatus.Fail, verdict.Status);
        Assert.Equal(["Supplier.Name"], ResultOf(report, RuleIds.SourceQuote).Fields);
        Assert.StartsWith("Supplier.Name: quote too long (", ResultOf(report, RuleIds.SourceQuote).Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReviewExample15TheSupplierIbanAsRecipientIbanIsNotValid()
    {
        var answer = SampleInvoice.Answer();
        answer["recipient"]!["iban"] = new JsonObject
        {
            ["value"] = SampleInvoice.SupplierIban.Replace(" ", string.Empty, StringComparison.Ordinal),
            ["sourceQuote"] = $"IBAN {SampleInvoice.SupplierIban}",
        };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "Recipient.Iban").Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "Supplier.Iban").Status);
        Assert.Equal(["Supplier.Iban", "Recipient.Iban"], ResultOf(report, RuleIds.SourceQuote).Fields);
    }

    [Fact]
    public async Task ReviewExample16AQuantityQuotedFromTheNextItemsLineIsNotValid()
    {
        var answer = SampleInvoice.Answer();
        answer["lineItems"]![0]!["quantity"] = new JsonObject { ["value"] = 1m, ["sourceQuote"] = "Travel flat fee 1 pcs x 20,00 = 20,00 20 %" };

        var report = await Check(answer);

        // Source-quote reports the quantity as unplaced, no longer as failed (ADR 0014, amendment
        // of 2026-12-01, unplaced values); line-item-amount still fails item 1 (1 x 50.00 is not
        // 100.00), so the report stays not valid.
        Assert.Equal(ReportStatus.NotValid, report.Status);
        Assert.Equal(["LineItems[1].Quantity"], ResultOf(report, RuleIds.SourceQuote).Unplaced);
        Assert.Equal(RuleStatus.Fail, ResultOf(report, RuleIds.LineItemAmount).Status);
        Assert.Equal(["LineItems[1].NetAmount"], ResultOf(report, RuleIds.LineItemAmount).Fields);
        var verdict = VerdictOf(report, "LineItems[1].Quantity");
        Assert.Equal(ValueStatus.Unplaced, verdict.Status);
        Assert.Equal(["source-quote: quote not on the line of item 1"], verdict.Reasons);
    }

    [Fact]
    public async Task ReviewExample16WithTheNextItemLeftOutIsNotValidThroughTheNetTotal()
    {
        // Source-quote accepts item 2's line as item 1's numbers line when item 2 is not
        // extracted (ADR 0014, amendment of 2026-12-01, "What still passes"); net-total fails
        // because the sum of the extracted lines lacks item 2's net amount.
        var answer = SampleInvoice.Answer();
        var lineItems = answer["lineItems"]!.AsArray();
        lineItems.RemoveAt(1);
        lineItems[0]!["quantity"] = new JsonObject { ["value"] = 1m, ["sourceQuote"] = "Travel flat fee 1 pcs x 20,00 = 20,00 20 %" };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        Assert.DoesNotContain("LineItems[1].Quantity", ResultOf(report, RuleIds.SourceQuote).Fields);
        var netTotal = ResultOf(report, RuleIds.NetTotal);
        Assert.Equal(RuleStatus.Fail, netTotal.Status);
        Assert.Equal("Net total: expected 100.00, found 120.00 (sum of 1 line).", netTotal.Reason);
    }

    // ---- unreadable answers ----------------------------------------------------------------

    [Fact]
    public async Task AnAnswerThatBreaksTheSchemaIsUnreadableWithAReason()
    {
        var answer = SampleInvoice.Answer();
        answer["grossTotal"]!["value"] = "144,00";

        var report = await Check(answer);

        Assert.Equal(ReportStatus.Unreadable, report.Status);
        Assert.Equal("$.grossTotal.value: expected a number or null", report.UnreadableReason);
        Assert.Null(report.Invoice);
        Assert.Empty(report.Results);
        Assert.Empty(report.Values);
        Assert.Equal(string.Join('\n', SampleInvoice.Lines), report.SourceText);
    }

    [Fact]
    public async Task ADateNotInIsoFormatIsUnreadableNamingItsJsonPath()
    {
        var answer = SampleInvoice.Answer();
        answer["issueDate"]!["value"] = "30.11.2026";

        var report = await Check(answer);

        Assert.Equal(ReportStatus.Unreadable, report.Status);
        Assert.Equal("$.issueDate.value: expected a date as yyyy-MM-dd or null", report.UnreadableReason);
        Assert.DoesNotContain("30.11.2026", report.UnreadableReason!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAbsentPropertyIsUnreadableNamingItsJsonPath()
    {
        var answer = SampleInvoice.Answer();
        answer["lineItems"]![0]!.AsObject().Remove("taxRate");

        var report = await Check(answer);

        Assert.Equal(ReportStatus.Unreadable, report.Status);
        Assert.Equal("$.lineItems[0].taxRate: required property missing", report.UnreadableReason);
    }

    [Fact]
    public async Task AnUnknownPropertyIsUnreadableNamingItsJsonPath()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["website"] = new JsonObject { ["value"] = "x", ["sourceQuote"] = "x" };

        var report = await Check(answer);

        Assert.Equal(ReportStatus.Unreadable, report.Status);
        Assert.Equal("$.supplier.website: unknown property", report.UnreadableReason);
    }

    // ---- null mapping ----------------------------------------------------------------------

    public static TheoryData<string> NullTaxRates => new()
    {
        """{ "value": null, "sourceQuote": null }""",
        "null",
    };

    [Theory]
    [MemberData(nameof(NullTaxRates))]
    public async Task ANullTaxRateObjectOrValueMapsToANullValueAndIsMissing(string taxRate)
    {
        var answer = SampleInvoice.Answer();
        answer["lineItems"]![0]!["taxRate"] = JsonNode.Parse(taxRate);

        var report = await Check(answer);

        Assert.NotNull(report.Invoice);
        var extracted = report.Invoice.LineItems[0].TaxRate;
        Assert.NotNull(extracted);
        Assert.Null(extracted.Value);
        Assert.Null(extracted.SourceQuote);
        var verdict = VerdictOf(report, "LineItems[1].TaxRate");
        Assert.Equal(ValueStatus.Missing, verdict.Status);
        Assert.Null(verdict.Value);
    }

    [Fact]
    public async Task ANullListBecomesEmpty()
    {
        var answer = SampleInvoice.Answer();
        answer["taxBreakdown"] = null;

        var report = await Check(answer);

        Assert.NotNull(report.Invoice);
        Assert.Empty(report.Invoice.TaxBreakdown);
        Assert.DoesNotContain(report.Values, v => v.Path.StartsWith("TaxBreakdown", StringComparison.Ordinal));
    }

    // ---- missing text is never Pass --------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" \t\n ")]
    public async Task EmptyOrWhitespaceTextIsMissingNeverPass(string text)
    {
        var answer = SampleInvoice.Answer();
        answer["recipient"]!["address"] = new JsonObject { ["value"] = text, ["sourceQuote"] = "2 Example Road, 1020 Exampleville" };

        var report = await Check(answer);

        var verdict = VerdictOf(report, "Recipient.Address");
        Assert.Equal(ValueStatus.Missing, verdict.Status);
        Assert.Equal(text, verdict.Value);
    }

    // ---- the hard gate: nothing is Pass that no rule positively checked ---------------------

    [Fact]
    public async Task WhenTheSourceQuoteRuleThrowsNoValueIsPassAndTheReportIsNotValid()
    {
        var rules = new RuleSet(DefaultRules.Create().Rules
            .Where(r => r.Id != RuleIds.SourceQuote)
            .Append(new ThrowingRule(RuleIds.SourceQuote)), NullLogger<RuleSet>.Instance);
        var answer = SampleInvoice.Answer();
        answer["recipient"]!["address"] = new JsonObject { ["value"] = null, ["sourceQuote"] = null };

        var report = await Check(answer, rules);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        var sourceQuote = ResultOf(report, RuleIds.SourceQuote);
        Assert.Equal(RuleStatus.Fail, sourceQuote.Status);
        Assert.Null(sourceQuote.Field);
        Assert.DoesNotContain(report.Values, v => v.Status == ValueStatus.Pass);
        Assert.Equal(ValueStatus.Missing, VerdictOf(report, "Recipient.Address").Status);
        Assert.Equal(ValueStatus.Missing, VerdictOf(report, SampleInvoice.NotStatedPath).Status);
        Assert.All(report.Values.Where(v => v.Path is not "Recipient.Address" and not SampleInvoice.NotStatedPath), v =>
        {
            Assert.Equal(ValueStatus.Unchecked, v.Status);
            Assert.Equal([$"source-quote: Fail: {sourceQuote.Reason}"], v.Reasons);
        });
    }

    [Fact]
    public async Task WithoutASourceQuoteResultEveryValueIsUnchecked()
    {
        var rules = new RuleSet(DefaultRules.Create().Rules.Where(r => r.Id != RuleIds.SourceQuote), NullLogger<RuleSet>.Instance);

        var report = await Check(SampleInvoice.Answer(), rules);

        Assert.Equal(ReportStatus.NotValid, report.Status);
        Assert.DoesNotContain(report.Results, r => r.Status == RuleStatus.Fail);
        Assert.Equal(ValueStatus.Missing, VerdictOf(report, SampleInvoice.NotStatedPath).Status);
        Assert.All(report.Values.Where(v => v.Path != SampleInvoice.NotStatedPath), v => Assert.Equal(ValueStatus.Unchecked, v.Status));
    }

    [Fact]
    public void TheStatusStepsRunInTheOrderMissingFailUncheckedPass()
    {
        // One invoice, one result list, each value hitting a different step. The source-quote
        // result is a Fail without fields, so every value that is neither missing nor failed is
        // Unchecked; a Fail naming a missing value still leaves it Missing (step 1 before 2).
        var invoice = new Invoice([])
        {
            Number = new Extracted<string?>("A-1", "Invoice A-1"),
            Currency = new Extracted<string?>(" ", "EUR"),
            GrossTotal = new Extracted<decimal?>(10m, "10,00"),
        };
        RuleResult[] results =
        [
            RuleResult.ForFields("gross-total", RuleStatus.Fail, "gross wrong", ["GrossTotal"]),
            RuleResult.ForFields("mandatory-fields", RuleStatus.Fail, "currency missing", ["Currency", "TaxRate"]),
            new RuleResult(RuleIds.SourceQuote, RuleStatus.Fail, RuleSet.InternalErrorReason),
        ];

        var report = CheckReport.Checked(invoice, "Invoice A-1 10,00", results);

        Assert.Equal(ValueStatus.Missing, VerdictOf(report, "Currency").Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "GrossTotal").Status);
        Assert.Equal(["gross wrong"], VerdictOf(report, "GrossTotal").Reasons);
        Assert.Equal(ValueStatus.Unchecked, VerdictOf(report, "Number").Status);
        Assert.DoesNotContain(report.Values, v => v.Path == "TaxRate");
        Assert.Equal(ReportStatus.NotValid, report.Status);

        // With a passing source-quote result, the same unnamed value passes (step 4).
        var passing = CheckReport.Checked(invoice, "Invoice A-1 10,00", [new RuleResult(RuleIds.SourceQuote, RuleStatus.Pass, "ok")]);
        Assert.Equal(ValueStatus.Pass, VerdictOf(passing, "Number").Status);
        Assert.Equal(ReportStatus.Valid, passing.Status);
    }

    [Fact]
    public void ASourceQuoteFailThatNamesOtherFieldsConfirmsTheRest()
    {
        var invoice = new Invoice([])
        {
            Number = new Extracted<string?>("A-1", "Invoice A-1"),
            GrossTotal = new Extracted<decimal?>(10m, "Total 12,00"),
        };
        RuleResult[] results =
        [
            RuleResult.ForFields(RuleIds.SourceQuote, RuleStatus.Fail, "GrossTotal: quote not found in document", ["GrossTotal"]),
        ];

        var report = CheckReport.Checked(invoice, "Invoice A-1", results);

        Assert.Equal(ValueStatus.Pass, VerdictOf(report, "Number").Status);
        Assert.Equal(ValueStatus.Fail, VerdictOf(report, "GrossTotal").Status);
        Assert.Equal(ReportStatus.NotValid, report.Status);
    }

    [Fact]
    public void ANotApplicableSourceQuoteResultLeavesValuesUnchecked()
    {
        var invoice = new Invoice([]) { Number = new Extracted<string?>("A-1", "Invoice A-1") };

        var report = CheckReport.Checked(invoice, "Invoice A-1", [new RuleResult(RuleIds.SourceQuote, RuleStatus.NotApplicable, "no extracted values")]);

        Assert.Equal(ValueStatus.Unchecked, VerdictOf(report, "Number").Status);
        Assert.Equal(ReportStatus.NotValid, report.Status);
    }

    // ---- unplaced values (ADR 0011, amendment of 2026-12-01) ------------------------------------

    [Fact]
    public void AnUnplacedValueIsUnplacedWithOneReasonAndTheReportIsValid()
    {
        var invoice = UnplacedInvoice.Invoice();
        var sourceQuote = new SourceQuoteRule().Check(invoice, UnplacedInvoice.Source);

        var report = CheckReport.Checked(invoice, UnplacedInvoice.Source, [sourceQuote]);

        var verdict = VerdictOf(report, UnplacedInvoice.NetAmountPath);
        Assert.Equal(ValueStatus.Unplaced, verdict.Status);
        Assert.Equal([UnplacedInvoice.NetAmountReason], verdict.Reasons);
        Assert.Equal(ValueStatus.Pass, VerdictOf(report, "LineItems[1].Description").Status);
        Assert.Equal(ReportStatus.Valid, report.Status);
    }

    [Fact]
    public void AnUnplacedValueThatAnotherRuleFailsIsFail()
    {
        var invoice = UnplacedInvoice.Invoice();
        RuleResult[] results =
        [
            new SourceQuoteRule().Check(invoice, UnplacedInvoice.Source),
            RuleResult.ForFields("line-item-amount", RuleStatus.Fail, "line amount wrong", [UnplacedInvoice.NetAmountPath]),
        ];

        var report = CheckReport.Checked(invoice, UnplacedInvoice.Source, results);

        Assert.Equal([UnplacedInvoice.NetAmountPath], ResultOf(report, RuleIds.SourceQuote).Unplaced);
        var verdict = VerdictOf(report, UnplacedInvoice.NetAmountPath);
        Assert.Equal(ValueStatus.Fail, verdict.Status);
        Assert.Equal(["line amount wrong"], verdict.Reasons);
        Assert.Equal(ReportStatus.NotValid, report.Status);
    }

    [Fact]
    public void AnUncheckedValueBesideAnUnplacedValueKeepsTheReportNotValid()
    {
        // Hand-made: the Unplaced step reads only the Unplaced list, not the source-quote status,
        // so a NotApplicable result leaves Number unchecked and still places the net amount.
        var invoice = UnplacedInvoice.Invoice() with { Number = new Extracted<string?>("A-1", "Invoice A-1") };
        RuleResult[] results =
        [
            new RuleResult(RuleIds.SourceQuote, RuleStatus.NotApplicable, "hand-made") { Unplaced = [UnplacedInvoice.NetAmountPath] },
        ];

        var report = CheckReport.Checked(invoice, UnplacedInvoice.Source, results);

        Assert.Equal(ValueStatus.Unplaced, VerdictOf(report, UnplacedInvoice.NetAmountPath).Status);
        Assert.Equal([UnplacedInvoice.NetAmountReason], VerdictOf(report, UnplacedInvoice.NetAmountPath).Reasons);
        Assert.Equal(ValueStatus.Unchecked, VerdictOf(report, "Number").Status);
        Assert.Equal(ReportStatus.NotValid, report.Status);
    }

    // ---- value formatting ------------------------------------------------------------------

    [Fact]
    public void ValuesAreFormattedInvariantlyWithoutRounding()
    {
        var invoice = new Invoice(
        [
            new LineItem
            {
                Quantity = new Extracted<decimal?>(0.125m, "q"),
                UnitPrice = new Extracted<decimal?>(12.345m, "p"),
                NetAmount = new Extracted<decimal?>(1234.5m, "n"),
                TaxRate = new Extracted<decimal?>(20.0m, "r"),
            },
        ])
        {
            IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 5), "d"),
            GrossTotal = new Extracted<decimal?>(144m, "g"),
        };

        var report = CheckReport.Checked(invoice, string.Empty, []);

        Assert.Equal("0.125", VerdictOf(report, "LineItems[1].Quantity").Value);
        Assert.Equal("12.345", VerdictOf(report, "LineItems[1].UnitPrice").Value);
        Assert.Equal("1234.50", VerdictOf(report, "LineItems[1].NetAmount").Value);
        Assert.Equal("20", VerdictOf(report, "LineItems[1].TaxRate").Value);
        Assert.Equal("2026-01-05", VerdictOf(report, "IssueDate").Value);
        Assert.Equal("144.00", VerdictOf(report, "GrossTotal").Value);
    }

    // ---- exceptions that are not reports ---------------------------------------------------

    [Fact]
    public async Task AModelCallExceptionPropagates()
    {
        var client = new FakeModelClient().EnqueueFailure(new ModelCallException(ModelCallException.ConnectionFailedMessage));
        using var pdf = new MemoryStream(SampleInvoice.Pdf());

        var ex = await Assert.ThrowsAsync<ModelCallException>(() => Service(client).CheckAsync(pdf));
        Assert.Equal(ModelCallException.ConnectionFailedMessage, ex.Message);
    }

    [Fact]
    public async Task ANoTextLayerExceptionPropagatesWithoutCallingTheModel()
    {
        var client = new FakeModelClient(SampleInvoice.Answer().ToJsonString());
        using var pdf = new MemoryStream(FixturePdf.EmptyPage());

        await Assert.ThrowsAsync<NoTextLayerException>(() => Service(client).CheckAsync(pdf));
        Assert.Empty(client.Calls);
    }

    [Fact]
    public async Task CancellationReachesTheModelClient()
    {
        var client = new FakeModelClient(SampleInvoice.Answer().ToJsonString());
        using var pdf = new MemoryStream(SampleInvoice.Pdf());
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Service(client).CheckAsync(pdf, cancelled.Token));
    }

    // ---- determinism -----------------------------------------------------------------------

    [Fact]
    public async Task TwoRunsOnTheSameInputGiveByteIdenticalSerialisations()
    {
        var answer = SampleInvoice.Answer();
        answer["supplier"]!["name"] = new JsonObject { ["value"] = "Invented Trading Ltd", ["sourceQuote"] = "Invented Trading Ltd" };

        var first = CheckReportJson.Serialize(await Check(answer));
        var second = CheckReportJson.Serialize(await Check(answer));

        Assert.Equal(first, second);
        Assert.StartsWith("""{"status":"NotValid","unreadableReason":null,"sourceText":""", first, StringComparison.Ordinal);
        Assert.Contains("""{"path":"Supplier.Name","value":"Invented Trading Ltd","sourceQuote":"Invented Trading Ltd","status":"Fail","reasons":["Supplier.Name: quote not found in document"]}""", first, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnreadableReportSerialisesWithEmptyArrays()
    {
        var json = CheckReportJson.Serialize(CheckReport.Unreadable("text", "$.number: required property missing"));

        Assert.Equal("""{"status":"Unreadable","unreadableReason":"$.number: required property missing","sourceText":"text","results":[],"values":[]}""", json);
    }

    // ---- default rule set and prompt file --------------------------------------------------

    [Fact]
    public void TheDefaultRuleIdsEqualTheConstantsInRuleIds()
    {
        var constants = typeof(RuleIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal);

        var ids = DefaultRules.Create().Rules.Select(r => r.Id).Order(StringComparer.Ordinal);

        Assert.Equal(constants, ids);
    }

    [Fact]
    public void ThePromptExistsInExactlyOneFileAndIsLoadedFromIt()
    {
        // The accessor returns the file with its placeholders filled from SourceQuoteRule.
        var prompt = File.ReadAllText(PromptFile());
        Assert.Equal(FilledPromptFile(), ExtractionPrompts.ExtractInvoice);

        // No C# source carries any sentence of the prompt.
        var sentences = prompt.Split('\n').Select(l => l.Trim()).Where(l => l.Length >= 40).ToArray();
        Assert.NotEmpty(sentences);
        var sources = Directory.GetFiles(Path.Combine(RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        foreach (var source in sources)
        {
            var text = File.ReadAllText(source);
            Assert.DoesNotContain(sentences, s => text.Contains(s, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void TheAppRegistersTheServiceWithOneDefaultRuleSet()
    {
        using var factory = new WebApplicationFactory<Program>();

        var service = factory.Services.GetRequiredService<InvoiceCheckService>();
        var rules = factory.Services.GetRequiredService<RuleSet>();

        Assert.NotNull(service);
        Assert.Same(rules, factory.Services.GetRequiredService<RuleSet>());
        Assert.Equal(DefaultRules.Create().Rules.Select(r => r.Id), rules.Rules.Select(r => r.Id));
    }

    [Fact]
    public void TheAppsRuleSetLogsAThrowingRuleThroughTheAppLogger()
    {
        var logs = new RuleLogSink();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging =>
            {
                logging.AddProvider(logs);
                logging.AddFilter<RuleLogSink>(null, LogLevel.Trace);
            }));
        var ruleSet = factory.Services.GetRequiredService<RuleSet>();

        // A line item that is null breaks the invoice contract, so the default rules that walk
        // the line items throw inside the registered instance; nothing is swapped into it.
        var results = ruleSet.Run(new Invoice([null!]), string.Empty);

        var failedIds = results.Where(r => r.Reason == RuleSet.InternalErrorReason).Select(r => r.RuleId).ToArray();
        Assert.NotEmpty(failedIds);
        var errors = logs.Entries.Where(e => e.Category == typeof(RuleSet).FullName && e.Level == LogLevel.Error).ToArray();
        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.NotNull(e.Exception));
        Assert.Contains(errors, e => e.Properties.Any(p => p.Key == "RuleId" && p.Value is string id && failedIds.Contains(id)));
    }

    private static string FilledPromptFile() =>
        ExtractionPrompts.Fill(File.ReadAllText(PromptFile()), QuoteScope.MaxQuoteLength, QuoteScope.MaxQuoteLines);

    private static string PromptFile() =>
        Path.Combine(RepositoryRoot(), "src", "InvoiceCheck", "Extraction", "Prompts", "extract-invoice.md");

    /// <summary>Tests run from <c>bin/</c>; the repository root is the first parent holding the solution.</summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "InvoiceCheck.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("InvoiceCheck.sln not found above " + AppContext.BaseDirectory);
    }

    private sealed class ThrowingRule(string id) : IValidationRule
    {
        public string Id => id;

        public RuleResult Check(Invoice invoice, string sourceText) => throw new InvalidOperationException("boom");
    }

    private sealed record RuleLogEntry(string Category, LogLevel Level, Exception? Exception, IReadOnlyList<KeyValuePair<string, object?>> Properties);

    /// <summary>Captures every log entry of every category with its structured properties.</summary>
    private sealed class RuleLogSink : ILoggerProvider
    {
        private readonly ConcurrentQueue<RuleLogEntry> entries = new();

        public IReadOnlyList<RuleLogEntry> Entries => [.. entries];

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, entries);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<RuleLogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new RuleLogEntry(category, logLevel, exception, [.. state as IReadOnlyList<KeyValuePair<string, object?>> ?? []]));
        }
    }
}
