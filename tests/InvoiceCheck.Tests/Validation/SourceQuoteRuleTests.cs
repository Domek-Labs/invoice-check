using System.Globalization;
using InvoiceCheck.Domain;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the source-quote rule. The invoice text and every value are invented; the IBAN uses
// the user-assigned country code QZ and check digits 00, so it cannot be a real account.
// Decision: docs/adr/0007-model-proposes-code-decides.md
public class SourceQuoteRuleTests
{
    private static readonly SourceQuoteRule Rule = new();

    private static Extracted<decimal?> Num(decimal value, string? quote) => new(value, quote);

    private static Extracted<string?> Str(string? value, string? quote) => new(value, quote);

    private static RuleResult Check(Invoice invoice, string source) => Rule.Check(invoice, source);

    /// <summary>One gross total with the given quote, checked against the given text.</summary>
    private static RuleResult Gross(decimal value, string? quote, string source) =>
        Check(new Invoice([]) { GrossTotal = Num(value, quote) }, source);

    // ---- id -----------------------------------------------------------------------------

    [Fact]
    public void IdEqualsItsConstant()
    {
        Assert.Equal(RuleIds.SourceQuote, Rule.Id);
        Assert.Equal("source-quote", RuleIds.SourceQuote);
    }

    // ---- the three outcomes per value ----------------------------------------------------

    [Fact]
    public void ValueWithMatchingQuoteInTheTextPasses()
    {
        var result = Gross(120.00m, "Total EUR 120,00", "Placeholder Ltd\nTotal EUR 120,00\nThank you");

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("1 value checked; every quote found in the document and matching its value.", result.Reason);
        Assert.Null(result.Field);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void QuoteNotInTheTextFails()
    {
        var result = Gross(120.00m, "Total EUR 120,00", "Total EUR 100,00");

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("GrossTotal: quote not found in document", result.Reason);
        Assert.Equal("GrossTotal", result.Field);
        Assert.Equal(["GrossTotal"], result.Fields);
    }

    [Fact]
    public void QuoteInTheTextThatDoesNotMatchTheValueFails()
    {
        var result = Gross(121.00m, "Total EUR 120,00", "Total EUR 120,00");

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("GrossTotal: value does not match its quote", result.Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n ")]
    public void NullEmptyOrBlankQuoteIsQuoteMissing(string? quote)
    {
        var result = Gross(120.00m, quote, "Total EUR 120,00 \r\n ");

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("GrossTotal: quote missing", result.Reason);
    }

    [Fact]
    public void QuoteNotFoundIsReportedBeforeAValueMismatch()
    {
        // Neither found nor matching: only "not found" is reported, the value is not checked.
        var result = Gross(999.00m, "Total EUR 120,00", "something else");

        Assert.Equal("GrossTotal: quote not found in document", result.Reason);
    }

    [Fact]
    public void EmptySourceTextFindsNoQuote()
    {
        var result = Gross(120.00m, "120,00", string.Empty);

        Assert.Equal("GrossTotal: quote not found in document", result.Reason);
    }

    [Fact]
    public void QuoteIsCaseSensitive()
    {
        var invoice = new Invoice([]) { Number = Str("INV-7", "Invoice INV-7") };

        Assert.Equal(RuleStatus.Fail, Check(invoice, "INVOICE INV-7").Status);
        Assert.Equal(RuleStatus.Pass, Check(invoice, "Invoice INV-7").Status);
    }

    // ---- one result for all values -------------------------------------------------------

    [Fact]
    public void TwoOffendingFieldsGiveOneFailNamingBothInWalkOrder()
    {
        const string source = "Invoice INV-7\nIBAN QZ00 1234 5678 9012 3456\nTotal EUR 120,00";
        var invoice = new Invoice([])
        {
            Number = Str("INV-7", "Invoice INV-7"),
            Supplier = new Party { Iban = Str("QZ00123456789012345", "IBAN QZ00 9999") },
            GrossTotal = Num(121.00m, "Total EUR 120,00"),
        };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.Iban: quote not found in document; GrossTotal: value does not match its quote", result.Reason);
        Assert.Equal("Supplier.Iban", result.Field);
        Assert.Equal(["Supplier.Iban", "GrossTotal"], result.Fields);
    }

    [Fact]
    public void InvoiceWithoutValuesIsNotApplicable()
    {
        var result = Check(new Invoice([new LineItem()]) { TaxBreakdown = [new TaxLine()] }, "any text");

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("no extracted values", result.Reason);
        Assert.Null(result.Field);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void NullValueWithAQuoteIsSkipped()
    {
        var result = Check(new Invoice([]) { GrossTotal = new Extracted<decimal?>(null, "not in the text") }, "text");

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyStringValueCountsAsMissingAndIsSkipped(string value)
    {
        var withoutQuote = Check(new Invoice([]) { Number = Str(value, null) }, "text");
        var withStrayQuote = Check(new Invoice([]) { Number = Str(value, "not in the text") }, "text");

        Assert.Equal(RuleStatus.NotApplicable, withoutQuote.Status);
        Assert.Equal(RuleStatus.NotApplicable, withStrayQuote.Status);
    }

    [Fact]
    public void EveryFieldIsWalkedInTheFixedOrder()
    {
        // Every value has a quote that is not in the text, so every path is reported, in walk order.
        static Extracted<string?> S() => new("x", "absent");
        static Extracted<decimal?> N() => new(1m, "absent");
        static Party P() => new() { Name = S(), Address = S(), VatId = S(), Iban = S() };
        var line = new LineItem { Description = S(), Quantity = N(), UnitPrice = N(), NetAmount = N(), TaxRate = N() };
        var tax = new TaxLine { Rate = N(), Net = N(), Tax = N() };
        var invoice = new Invoice([line, line])
        {
            Number = S(),
            IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), "absent"),
            Supplier = P(),
            Recipient = P(),
            Currency = S(),
            TaxBreakdown = [tax],
            NetTotal = N(),
            TaxTotal = N(),
            GrossTotal = N(),
        };

        var result = Check(invoice, "text");

        Assert.Equal(
            [
                "Number", "IssueDate",
                "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
                "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
                "Currency",
                "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].UnitPrice", "LineItems[1].NetAmount", "LineItems[1].TaxRate",
                "LineItems[2].Description", "LineItems[2].Quantity", "LineItems[2].UnitPrice", "LineItems[2].NetAmount", "LineItems[2].TaxRate",
                "TaxBreakdown[1].Rate", "TaxBreakdown[1].Net", "TaxBreakdown[1].Tax",
                "NetTotal", "TaxTotal", "GrossTotal",
            ],
            result.Fields);
        Assert.Equal("Number", result.Field);
    }

    [Fact]
    public void PassCountsEveryCheckedValue()
    {
        const string source = "Invoice INV-7 dated 15.01.2026\nTotal EUR 120,00";
        var invoice = new Invoice([])
        {
            Number = Str("INV-7", "INV-7"),
            IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), "dated 15.01.2026"),
            GrossTotal = Num(120m, "EUR 120,00"),
        };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.StartsWith("3 values checked", result.Reason, StringComparison.Ordinal);
    }

    // ---- normalisation in the rule -------------------------------------------------------

    [Fact]
    public void QuoteSplitOverALineBreakIsFound()
    {
        var invoice = new Invoice([]) { Supplier = new Party { Address = Str("Example Street 1, 1000 Sampletown", "Example Street 1, 1000 Sampletown") } };

        Assert.Equal(RuleStatus.Pass, Check(invoice, "Example Street 1,\r\n1000 Sampletown").Status);
    }

    [Fact]
    public void NonBreakingSpaceInTheTextIsFound()
    {
        Assert.Equal(RuleStatus.Pass, Gross(120m, "EUR 120,00", "Total EUR 120,00").Status);
    }

    [Fact]
    public void EnDashInTheTextIsFound()
    {
        var invoice = new Invoice([]) { Number = Str("2026-0042", "No. 2026-0042") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, "No. 2026–0042").Status);
    }

    [Fact]
    public void TypographicQuotesInTheTextAreFound()
    {
        var invoice = new Invoice([new LineItem { Description = Str("Plan \"Basic\"", "Plan \"Basic\"") }]);

        Assert.Equal(RuleStatus.Pass, Check(invoice, "1 x Plan „Basic“").Status);
    }

    // ---- numbers -------------------------------------------------------------------------

    [Theory]
    [InlineData("1.234,56", "1234.56")] // German
    [InlineData("1,234.56", "1234.56")] // English
    [InlineData("1 234,56", "1234.56")] // space as thousands separator
    [InlineData("1.234.567", "1234567")]
    [InlineData("-12,50", "-12.50")]
    [InlineData("12.50", "12.5")]
    [InlineData("EUR 1.234,56", "1234.56")]
    [InlineData("€1,234.56", "1234.56")]
    [InlineData("19 %", "19")]
    [InlineData("19%", "19")]
    [InlineData("1,234", "1234")] // ambiguous: thousands
    [InlineData("1,234", "1.234")] // ambiguous: decimals
    [InlineData("1.234", "1234")]
    [InlineData("1.234", "1.234")]
    [InlineData("2 x 10,00 = 20,00", "10")] // every number is a candidate
    [InlineData("2 x 10,00 = 20,00", "2")]
    public void NumberIsDerivedFromItsQuote(string quote, string value)
    {
        var number = decimal.Parse(value, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        var result = Gross(number, quote, quote);

        Assert.Equal(RuleStatus.Pass, result.Status);
    }

    [Theory]
    [InlineData("1.234,56", "123456")]
    [InlineData("12,50", "1250")] // two digits after the separator are never thousands
    [InlineData("-12,50", "12.50")] // the sign belongs to the number
    [InlineData("1.234.567", "1.234")]
    [InlineData("19 %", "0.19")]
    [InlineData("INV-12", "-12")] // a hyphen after a letter is not a sign
    [InlineData("no number here", "0")]
    public void NumberNotDerivableFromItsQuoteFails(string quote, string value)
    {
        var number = decimal.Parse(value, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        var result = Gross(number, quote, quote);

        Assert.Equal("GrossTotal: value does not match its quote", result.Reason);
    }

    [Fact]
    public void NonAsciiDigitsAreNotNumbers()
    {
        // Arabic-Indic digits one, two, three.
        Assert.Equal(RuleStatus.Fail, Gross(123m, "١٢٣", "١٢٣").Status);
    }

    // ---- dates ---------------------------------------------------------------------------

    [Theory]
    [InlineData("15.01.2026")]
    [InlineData("15.1.2026")]
    [InlineData("2026-01-15")]
    [InlineData("2026–01–15")] // en dashes, normalised
    [InlineData("15/01/2026")]
    [InlineData("Date: 15.01.2026, due 29.01.2026")]
    public void DateIsDerivedFromItsQuote(string quote)
    {
        var invoice = new Invoice([]) { IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), quote) };

        Assert.Equal(RuleStatus.Pass, Check(invoice, quote).Status);
    }

    [Theory]
    [InlineData("16.01.2026")]
    [InlineData("01/15/2026")] // read as d/M: month 15 does not exist
    [InlineData("31.02.2026")] // no such date
    [InlineData("15.01.26")] // two-digit years are out of scope
    public void DateNotDerivableFromItsQuoteFails(string quote)
    {
        var invoice = new Invoice([]) { IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), quote) };

        Assert.Equal("IssueDate: value does not match its quote", Check(invoice, quote).Reason);
    }

    // ---- culture -------------------------------------------------------------------------

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void NumberAndDateParsingDoesNotDependOnTheCurrentCulture(string cultureName)
    {
        const string source = "Date 15.01.2026, 2026-01-15, 15/01/2026\nAmounts 1.234,56 and 1,234.56 and 1,234";
        var invoice = new Invoice(
        [
            new LineItem { Quantity = Num(1234m, "1,234"), UnitPrice = Num(1.234m, "1,234") },
        ])
        {
            IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), "Date 15.01.2026, 2026-01-15, 15/01/2026"),
            NetTotal = Num(1234.56m, "1.234,56"),
            GrossTotal = Num(1234.56m, "1,234.56"),
            TaxTotal = Num(123456m, "1.234,56"),
        };

        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

            var result = Check(invoice, source);

            Assert.Equal(RuleStatus.Fail, result.Status);
            Assert.Equal(["TaxTotal"], result.Fields);
            Assert.Equal("TaxTotal: value does not match its quote", result.Reason);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    // ---- strings -------------------------------------------------------------------------

    [Fact]
    public void StringValueMustBeContainedInItsQuote()
    {
        const string source = "Bill to: Placeholder Ltd";
        var contained = new Invoice([]) { Recipient = new Party { Name = Str("Placeholder Ltd", "Bill to: Placeholder Ltd") } };
        var notContained = new Invoice([]) { Recipient = new Party { Name = Str("Placeholder GmbH", "Bill to: Placeholder Ltd") } };

        Assert.Equal(RuleStatus.Pass, Check(contained, source).Status);
        Assert.Equal("Recipient.Name: value does not match its quote", Check(notContained, source).Reason);
    }

    [Fact]
    public void IbanPrintedInGroupsMatchesTheValueWithoutSpaces()
    {
        const string source = "IBAN: QZ00 1234 5678 9012 3456";
        var invoice = new Invoice([]) { Supplier = new Party { Iban = Str("QZ001234567890123456", "QZ00 1234 5678 9012 3456") } };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void VatIdPrintedWithSpacesMatchesTheValueWithoutSpaces()
    {
        var invoice = new Invoice([]) { Supplier = new Party { VatId = Str("QZ123456789", "VAT ID QZ 123 456 789") } };

        Assert.Equal(RuleStatus.Pass, Check(invoice, "VAT ID QZ 123 456 789").Status);
    }

    [Fact]
    public void WhitespaceIsNotIgnoredInOtherStrings()
    {
        var invoice = new Invoice([]) { Number = Str("INV7", "INV 7") };

        Assert.Equal("Number: value does not match its quote", Check(invoice, "INV 7").Reason);
    }

    // ---- currency ------------------------------------------------------------------------

    [Theory]
    [InlineData("EUR", "€ 120,00")]
    [InlineData("EUR", "EUR 120,00")]
    [InlineData("€", "EUR 120,00")]
    [InlineData("USD", "$120.00")]
    [InlineData("GBP", "£120.00")]
    [InlineData("CHF", "Fr. 120.00")]
    [InlineData("CHF", "CHF 120.00")]
    [InlineData("SEK", "SEK 120,00")] // not in the table: literal match
    public void CurrencyCodeMatchesItsPrintedForm(string value, string quote)
    {
        var invoice = new Invoice([]) { Currency = Str(value, quote) };

        Assert.Equal(RuleStatus.Pass, Check(invoice, quote).Status);
    }

    [Theory]
    [InlineData("EUR", "$120.00")]
    [InlineData("USD", "€ 120,00")]
    [InlineData("SEK", "kr 120,00")] // not in the table: no symbol mapping
    [InlineData("eur", "€ 120,00")] // codes are matched exactly
    public void CurrencyNotDerivableFromItsQuoteFails(string value, string quote)
    {
        var invoice = new Invoice([]) { Currency = Str(value, quote) };

        Assert.Equal("Currency: value does not match its quote", Check(invoice, quote).Reason);
    }
}
