using System.Globalization;
using InvoiceCheck.Domain;
using InvoiceCheck.Tests.Fixtures;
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
    public void TaxExemptionNoteWithQuoteInTheTextPasses()
    {
        const string note = "This supply is exempt from VAT under § 6 UStG.";
        var invoice = new Invoice([]) { TaxExemptionNote = Str(note, note) };

        var result = Check(invoice, $"Net total 100,00\n{note}\nGross total 100,00");

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("1 value checked; every quote found in the document and matching its value.", result.Reason);
    }

    [Fact]
    public void TaxExemptionNoteWithQuoteNotInTheTextFails()
    {
        const string note = "This supply is exempt from VAT under § 6 UStG.";
        var invoice = new Invoice([]) { TaxExemptionNote = Str(note, note) };

        var result = Check(invoice, "Net total 100,00\nGross total 100,00");

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("TaxExemptionNote: quote not found in document", result.Reason);
        Assert.Equal(["TaxExemptionNote"], result.Fields);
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

    // Currency names (ADR 0007, amendment of 2026-12-01): whole words, any case.
    [Theory]
    [InlineData("EUR", "Prices in euros")]
    [InlineData("EUR", "PRICES IN EUROS")]
    [InlineData("EUR", "Amount in Euro")]
    [InlineData("EUR", "Total (Euros)")]
    [InlineData("USD", "Amounts in US-Dollar")]
    [InlineData("USD", "Amounts in US Dollar")]
    [InlineData("USD", "Amounts in US dollars")]
    [InlineData("GBP", "Amounts in pound sterling")]
    [InlineData("GBP", "Betrag in Pfund Sterling")]
    [InlineData("CHF", "Amount in Swiss franc")]
    [InlineData("CHF", "Amounts in Swiss francs")]
    [InlineData("CHF", "Betrag in Schweizer Franken")]
    [InlineData("Euro", "EUR 10,00")]
    [InlineData("euro", "€ 10,00")]
    [InlineData("Swiss francs", "CHF 10.00")]
    public void CurrencyNameMatchesItsCode(string value, string quote)
    {
        var invoice = new Invoice([]) { Currency = Str(value, quote) };

        Assert.Equal(RuleStatus.Pass, Check(invoice, quote).Status);
    }

    [Theory]
    [InlineData("EUR", "Eurozone pricing")] // not a whole word
    [InlineData("EUR", "Prices in Euroland")]
    [InlineData("USD", "Amounts in Dollar")] // ambiguous name, not in the table
    [InlineData("GBP", "Amounts in Pound")]
    [InlineData("CHF", "Amounts in Franc")]
    [InlineData("USD", "Prices in euros")] // a name of another code
    [InlineData("Euro", "CHF 10.00")]
    public void CurrencyNameNotDerivableFromItsQuoteFails(string value, string quote)
    {
        var invoice = new Invoice([]) { Currency = Str(value, quote) };

        Assert.Equal("Currency: value does not match its quote", Check(invoice, quote).Reason);
    }

    // ---- quote scope (ADR 0014) ----------------------------------------------------------

    private const string Iban = "QZ001234567890123456";
    private const string IbanPrinted = "QZ00 1234 5678 9012 3456";

    private static Party Named(string value, string quote) => new() { Name = Str(value, quote) };

    private static Party WithIban(string quote) => new() { Iban = Str(Iban, quote) };

    private static Party WithAddress(string value, string quote) => new() { Address = Str(value, quote) };

    /// <summary>Text of <paramref name="length"/> characters: <paramref name="start"/> padded with <c>x</c>.</summary>
    private static string Padded(string start, int length) => start + new string('x', length - start.Length);

    // Rule 1: length.

    [Fact]
    public void AQuoteThatIsTheWholeDocumentIsTooLong()
    {
        // Review example 5 of #9: the value "Ltd" with the whole invoice text as its quote.
        var source = string.Join('\n', SampleInvoice.Lines);
        var length = TextNormalizer.Normalize(source).Length;
        var invoice = new Invoice([]) { Supplier = Named("Ltd", source) };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["Supplier.Name"], result.Fields);
        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"Supplier.Name: quote too long ({length} characters, at most 160)"),
            result.Reason);
    }

    [Fact]
    public void A160CharacterQuotePassesAndA161CharacterQuoteFails()
    {
        var quote160 = Padded("Invoice INV-7 ", 160);
        var quote161 = Padded("Invoice INV-7 ", 161);

        var passes = Check(new Invoice([]) { Number = Str("INV-7", quote160) }, quote160);
        var fails = Check(new Invoice([]) { Number = Str("INV-7", quote161) }, quote161);

        Assert.Equal(RuleStatus.Pass, passes.Status);
        Assert.Equal("Number: quote too long (161 characters, at most 160)", fails.Reason);
    }

    [Fact]
    public void QuoteLengthIsCountedAfterNormalisation()
    {
        // 170 raw characters, 160 after the whitespace runs are folded.
        var quote = "Invoice INV-7" + new string(' ', 11) + Padded(string.Empty, 146);
        Assert.Equal(170, quote.Length);

        Assert.Equal(RuleStatus.Pass, Check(new Invoice([]) { Number = Str("INV-7", quote) }, quote).Status);
    }

    // Rule 1 before the value match for numbers, money and dates (ADR 0014, amendment of
    // 2026-12-01, length before match).

    [Fact]
    public void AMoneyValueWhoseTooLongQuoteDoesNotContainItGetsTheTooLongReason()
    {
        // The quote holds 120,00, not 99,00: before the amendment this was a value mismatch.
        var quote = Padded("Total EUR 120,00 ", 161);

        var result = Gross(99.00m, quote, "Placeholder Ltd\n" + quote);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["GrossTotal"], result.Fields);
        Assert.Equal("GrossTotal: quote too long (161 characters, at most 160)", result.Reason);
    }

    [Fact]
    public void ADateValueWhoseTooLongQuoteDoesNotContainItGetsTheTooLongReason()
    {
        var quote = Padded("dated 15.01.2026 ", 161);
        var invoice = new Invoice([]) { IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 2, 1), quote) };

        var result = Check(invoice, quote);

        Assert.Equal("IssueDate: quote too long (161 characters, at most 160)", result.Reason);
    }

    [Fact]
    public void AQuoteMissingOrNotFoundKeepsItsReasonAheadOfTheLengthCheck()
    {
        var quote = Padded("Total EUR 120,00 ", 161);

        Assert.Equal("GrossTotal: quote not found in document", Gross(99.00m, quote, "Placeholder Ltd").Reason);
        Assert.Equal("GrossTotal: quote missing", Gross(99.00m, "   ", "Placeholder Ltd").Reason);
    }

    [Fact]
    public void ALongQuoteOfThousandsOfDigitGroupsIsRejectedQuickly()
    {
        // 5,000 space-separated 3-digit groups, placed in the source text so the quote is found
        // and reaches the length check; it is rejected without reading a number from it.
        var quote = string.Join(' ', Enumerable.Range(0, 5000).Select(i => (100 + (i % 900)).ToString(CultureInfo.InvariantCulture)));
        var source = "Placeholder Ltd\n" + quote + "\nThank you";

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = Gross(120.00m, quote, source);
        watch.Stop();

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"GrossTotal: quote too long ({quote.Length} characters, at most 160)"),
            result.Reason);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
    }

    [Fact]
    public void NumbersInJoinsAtMostTheBoundOfSpaceSeparatedGroups()
    {
        Assert.Equal(6, QuoteReading.MaxJoinedGroups);

        // Seven space-separated groups: every reading of six or fewer joined groups is there,
        // the reading that joins all seven is not.
        var numbers = QuoteReading.NumbersIn("1 234 567 890 123 456 789");

        Assert.Contains(1234567890123456m, numbers);
        Assert.Contains(234567890123456789m, numbers);
        Assert.DoesNotContain(1234567890123456789m, numbers);
        Assert.All(numbers, n => Assert.True(n < 1_000_000_000_000_000_000m, $"{n} joins more than six groups"));
    }

    [Fact]
    public void NumbersInStillReadsSpaceGroupedAmountsWithTheirDecimalGroup()
    {
        Assert.Contains(1234.56m, QuoteReading.NumbersIn("Total 1 234,56"));
        Assert.Contains(12345678.90m, QuoteReading.NumbersIn("Total 12 345 678,90"));
        Assert.Contains(1234567890123456.78m, QuoteReading.NumbersIn("1 234 567 890 123 456,78"));

        // A run that joins neighbouring numbers still yields each of them.
        var joined = QuoteReading.NumbersIn("2 10,00");
        Assert.Contains(2m, joined);
        Assert.Contains(10.00m, joined);
    }

    // Rule 2: span.

    [Fact]
    public void AnAddressQuoteOverThreeLinesPasses()
    {
        const string source = "Sample Supplier Ltd\n1 Sample Street\nBuilding 2\n1010 Sampletown\nThank you";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street Building 2 1010 Sampletown", "1 Sample Street\nBuilding 2\n1010 Sampletown"),
        };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void TheSameAddressTextOverFourLinesFails()
    {
        const string source = "Sample Supplier Ltd\n1 Sample Street\nBuilding 2\nFloor 3\n1010 Sampletown\nThank you";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street Building 2 Floor 3 1010 Sampletown", "1 Sample Street Building 2 Floor 3 1010 Sampletown"),
        };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.Address: quote spans more than 3 lines", result.Reason);
    }

    [Fact]
    public void ABlankLineCountsTowardsTheSpan()
    {
        const string source = "1 Sample Street\n\nBuilding 2\n1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street Building 2 1010 Sampletown", "1 Sample Street Building 2 1010 Sampletown"),
        };

        Assert.Equal("Supplier.Address: quote spans more than 3 lines", Check(invoice, source).Reason);
    }

    [Fact]
    public void OneOccurrenceWithinThreeLinesIsEnough()
    {
        // The quote occurs over four lines and again on one line.
        const string source = "Total\n\n\nEUR 120,00\nTotal EUR 120,00";

        Assert.Equal(RuleStatus.Pass, Gross(120.00m, "Total EUR 120,00", source).Status);
    }

    // Rule 3: no shared occurrence between fields of the same kind.

    [Fact]
    public void SupplierAndRecipientIbanFromTheSameOccurrenceBothFail()
    {
        // Review example 15 of #9: the supplier's IBAN given as the recipient's IBAN.
        const string source = "Sample Supplier Ltd\nIBAN " + IbanPrinted + "\nBill to Placeholder Customer Ltd";
        var invoice = new Invoice([])
        {
            Supplier = WithIban("IBAN " + IbanPrinted),
            Recipient = WithIban("IBAN " + IbanPrinted),
        };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["Supplier.Iban", "Recipient.Iban"], result.Fields);
        Assert.Equal("Supplier.Iban: quote shared with Recipient.Iban; Recipient.Iban: quote shared with Supplier.Iban", result.Reason);
    }

    [Theory]
    [InlineData("IBAN " + IbanPrinted, IbanPrinted)]
    [InlineData(IbanPrinted, "Account IBAN " + IbanPrinted)]
    public void ADifferentQuotePrefixAroundTheSameIbanStillFails(string supplierQuote, string recipientQuote)
    {
        const string source = "Sample Supplier Ltd\nAccount IBAN " + IbanPrinted;
        var invoice = new Invoice([])
        {
            Supplier = WithIban(supplierQuote),
            Recipient = WithIban(recipientQuote),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Iban", "Recipient.Iban"], result.Fields);
        Assert.Equal("Supplier.Iban: quote shared with Recipient.Iban; Recipient.Iban: quote shared with Supplier.Iban", result.Reason);
    }

    [Fact]
    public void TheSameIbanPrintedTwicePasses()
    {
        const string source = "Pay to IBAN " + IbanPrinted + "\nBill to Placeholder Customer Ltd\nDirect debit from IBAN " + IbanPrinted;
        var invoice = new Invoice([])
        {
            Supplier = WithIban("IBAN " + IbanPrinted),
            Recipient = WithIban("IBAN " + IbanPrinted),
        };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Theory]
    [InlineData("Bill to Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd")]
    [InlineData("Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd")]
    public void TheRecipientNameGivenAsTheSupplierNameFailsBothNames(string supplierQuote, string recipientQuote)
    {
        // Review example 4 of #9: both names quoted from the one printing of the recipient's name.
        const string source = "Sample Supplier Ltd\n1 Sample Street, 1010 Sampletown\nBill to Placeholder Customer Ltd";
        var invoice = new Invoice([])
        {
            Supplier = Named("Placeholder Customer Ltd", supplierQuote),
            Recipient = Named("Placeholder Customer Ltd", recipientQuote),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Name", "Recipient.Name"], result.Fields);
        Assert.Equal("Supplier.Name: quote shared with Recipient.Name; Recipient.Name: quote shared with Supplier.Name", result.Reason);
    }

    [Fact]
    public void PartyNamesFromTheirOwnLinesPass()
    {
        const string source = "Sample Supplier Ltd\nBill to Placeholder Customer Ltd";
        var invoice = new Invoice([])
        {
            Supplier = Named("Sample Supplier Ltd", "Sample Supplier Ltd"),
            Recipient = Named("Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd"),
        };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void ValuesOfDifferentKindsMayShareAnOccurrence()
    {
        const string source = "Sample Supplier Ltd, 1 Sample Street, 1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = new Party
            {
                Name = Str("Sample Supplier Ltd", source),
                Address = Str("1 Sample Street, 1010 Sampletown", source),
            },
        };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void APartnerThatFailedTheLengthRuleStillCountsInTheSharingRule()
    {
        // Supplier.Name is quoted from a 170-character line that holds the recipient's name; it
        // keeps its own first reason, and the recipient's name, quoted from inside that line,
        // fails as shared.
        var line = Padded("Bill to Placeholder Customer Ltd ", 170);
        var invoice = new Invoice([])
        {
            Supplier = Named("Placeholder Customer Ltd", line),
            Recipient = Named("Placeholder Customer Ltd", "Placeholder Customer Ltd"),
        };

        var result = Check(invoice, "Sample Supplier Ltd\n" + line);

        Assert.Equal(
            "Supplier.Name: quote too long (170 characters, at most 160); Recipient.Name: quote shared with Supplier.Name",
            result.Reason);
    }

    [Fact]
    public void APartnerWithoutAnOccurrenceWithinThreeLinesSharesNothing()
    {
        // Supplier.Address fails the span rule; with no occurrence within three lines it has
        // nothing the recipient's address could share.
        const string source = "1 Sample Street\nBuilding 2\nFloor 3\n1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street Building 2 Floor 3 1010 Sampletown", "1 Sample Street Building 2 Floor 3 1010 Sampletown"),
            Recipient = WithAddress("Building 2", "Building 2"),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Address"], result.Fields);
        Assert.Equal("Supplier.Address: quote spans more than 3 lines", result.Reason);
    }

    // Rule 4: line items stay on their line.

    private const string ItemTable = "Consulting hours 2 x 50,00 = 100,00\nTravel flat fee 1 x 20,00 = 20,00";

    private static LineItem Item(string description, string descriptionQuote) => new() { Description = Str(description, descriptionQuote) };

    [Fact]
    public void AQuantityQuotedFromTheAdjacentItemsLineIsUnplaced()
    {
        // Review example 16 of #9: the quantity of item 1 quoted from item 2's line.
        // Item 2 is extracted too: its description on the line below item 1 keeps that line from
        // counting as item 1's numbers line (amendment of 2026-12-01 in ADR 0014).
        var item = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00") with
        {
            Quantity = Num(1m, "Travel flat fee 1 x 20,00 = 20,00"),
        };
        var second = Item("Travel flat fee", "Travel flat fee 1 x 20,00 = 20,00");

        var result = Check(new Invoice([item, second]), ItemTable);

        // Rule 4 reports the value as unplaced, not as failed (amendment of 2026-12-01, unplaced values).
        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
        Assert.Equal(["LineItems[1].Quantity"], result.Unplaced);
        Assert.Equal(
            "3 values checked; every quote found in the document and matching its value; "
            + "unplaced: LineItems[1].Quantity (quote not on the line of item 1).",
            result.Reason);
    }

    [Fact]
    public void AQuantityQuotedFromTheLineOfAnItemThatWasNotExtractedPasses()
    {
        // Documented gap, ADR 0014 "What still passes" (amendment of 2026-12-01): review
        // example 16 with item 2 left out. No extracted description is on the line below item 1,
        // so that line counts as item 1's numbers line. net-total is what catches it.
        var item = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00") with
        {
            Quantity = Num(1m, "Travel flat fee 1 x 20,00 = 20,00"),
        };

        var result = Check(new Invoice([item]), ItemTable);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void QuantityUnitPriceAndNetAmountQuotedFromTheirOwnLinePass()
    {
        var first = Item("Consulting hours", "Consulting hours") with
        {
            Quantity = Num(2m, "2 x 50,00"),
            UnitPrice = Num(50.00m, "50,00 ="),
            NetAmount = Num(100.00m, "= 100,00"),
        };
        var second = Item("Travel flat fee", "Travel flat fee 1 x 20,00 = 20,00") with
        {
            Quantity = Num(1m, "Travel flat fee 1 x 20,00 = 20,00"),
        };

        Assert.Equal(RuleStatus.Pass, Check(new Invoice([first, second]), ItemTable).Status);
    }

    [Fact]
    public void UnitPriceAndNetAmountFromTheAdjacentLineAreUnplacedWithTheirItemNumber()
    {
        var second = Item("Travel flat fee", "Travel flat fee") with
        {
            UnitPrice = Num(50.00m, "2 x 50,00"),
            NetAmount = Num(100.00m, "= 100,00"),
        };

        var result = Check(new Invoice([new LineItem(), second]), ItemTable);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
        Assert.Equal(["LineItems[2].UnitPrice", "LineItems[2].NetAmount"], result.Unplaced);
        Assert.Equal(
            "3 values checked; every quote found in the document and matching its value; "
            + "unplaced: LineItems[2].UnitPrice (quote not on the line of item 2); "
            + "unplaced: LineItems[2].NetAmount (quote not on the line of item 2).",
            result.Reason);
    }

    [Fact]
    public void AWrappedDescriptionCountsWithEveryLineItSpans()
    {
        const string source = "Consulting hours for the\nplanning workshop 2 x 50,00 = 100,00";
        var item = Item("Consulting hours for the planning workshop", "Consulting hours for the planning workshop") with
        {
            Quantity = Num(2m, "2 x 50,00"),
        };

        Assert.Equal(RuleStatus.Pass, Check(new Invoice([item]), source).Status);
    }

    [Fact]
    public void AnItemWithoutADescriptionIsNotCheckedByTheLineRule()
    {
        var item = new LineItem { Quantity = Num(1m, "Travel flat fee 1 x 20,00 = 20,00"), UnitPrice = Num(50.00m, "2 x 50,00") };

        Assert.Equal(RuleStatus.Pass, Check(new Invoice([item]), ItemTable).Status);
    }

    [Fact]
    public void AnItemWhoseDescriptionFailedItsOwnCheckIsNotCheckedByTheLineRule()
    {
        var notFound = Item("Consulting hours", "Consulting days") with { Quantity = Num(1m, "Travel flat fee 1 x 20,00") };
        var tooLong = Item("Consulting hours", Padded("Consulting hours ", 161)) with { Quantity = Num(1m, "Travel flat fee 1 x 20,00") };

        var first = Check(new Invoice([notFound]), ItemTable);
        var second = Check(new Invoice([tooLong]), Padded("Consulting hours ", 161) + "\n" + ItemTable);

        Assert.Equal(["LineItems[1].Description"], first.Fields);
        Assert.Equal(["LineItems[1].Description"], second.Fields);
    }

    // Rule 4, amendment of 2026-12-01: a description printed on the line above its numbers.

    private const string NumbersLine = "2 % 25 12,00 3,00";

    private static LineItem Surcharge(string numbersQuote) => Item("Handling surcharge", "Handling surcharge") with
    {
        Quantity = Num(25m, numbersQuote),
        UnitPrice = Num(12.00m, numbersQuote),
        NetAmount = Num(3.00m, numbersQuote),
    };

    private static readonly string[] NumbersBelowPaths = ["LineItems[2].Quantity", "LineItems[2].UnitPrice", "LineItems[2].NetAmount"];

    // Two descriptions and three numbers checked; the three numbers of item 2 are unplaced.
    private const string NumbersBelowReason =
        "5 values checked; every quote found in the document and matching its value; "
        + "unplaced: LineItems[2].Quantity (quote not on the line of item 2); "
        + "unplaced: LineItems[2].UnitPrice (quote not on the line of item 2); "
        + "unplaced: LineItems[2].NetAmount (quote not on the line of item 2).";

    [Fact]
    public void NumbersOnTheLineDirectlyBelowTheirDescriptionPass()
    {
        const string source = "Consulting hours 2 x 50,00 = 100,00\nHandling surcharge\n2  %  25  12,00  3,00\nNet total 103,00";
        var first = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00") with { Quantity = Num(2m, "2 x 50,00") };

        var result = Check(new Invoice([first, Surcharge(NumbersLine)]), source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Unplaced);
    }

    [Fact]
    public void NumbersTwoLinesBelowTheirDescriptionAreUnplaced()
    {
        const string source = "Consulting hours 2 x 50,00 = 100,00\nHandling surcharge\nas agreed\n2 % 25 12,00 3,00";
        var first = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00");

        var result = Check(new Invoice([first, Surcharge(NumbersLine)]), source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
        Assert.Equal(NumbersBelowPaths, result.Unplaced);
        Assert.Equal(NumbersBelowReason, result.Reason);
    }

    [Fact]
    public void ABlankLineBetweenDescriptionAndNumbersCountsAsALine()
    {
        const string source = "Consulting hours 2 x 50,00 = 100,00\nHandling surcharge\n\n2 % 25 12,00 3,00";
        var first = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00");

        var result = Check(new Invoice([first, Surcharge(NumbersLine)]), source);

        Assert.Equal(NumbersBelowReason, result.Reason);
    }

    [Fact]
    public void TheLineBelowDoesNotCountWhenItHoldsAnotherItemsDescription()
    {
        const string source = "Consulting hours 2 x 50,00 = 100,00\nHandling surcharge\nPackaging 2 % 25 12,00 3,00";
        var first = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00");
        var third = Item("Packaging", "Packaging");

        var result = Check(new Invoice([first, Surcharge(NumbersLine), third]), source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(NumbersBelowPaths, result.Unplaced);
        Assert.Equal(
            "6 values checked; every quote found in the document and matching its value; "
            + "unplaced: LineItems[2].Quantity (quote not on the line of item 2); "
            + "unplaced: LineItems[2].UnitPrice (quote not on the line of item 2); "
            + "unplaced: LineItems[2].NetAmount (quote not on the line of item 2).",
            result.Reason);
    }

    [Fact]
    public void NumbersOnTheLineAboveTheirDescriptionAreStillUnplaced()
    {
        const string source = "Consulting hours 2 x 50,00 = 100,00\n2 % 25 12,00 3,00\nHandling surcharge";
        var first = Item("Consulting hours", "Consulting hours 2 x 50,00 = 100,00");

        var result = Check(new Invoice([first, Surcharge(NumbersLine)]), source);

        Assert.Equal(NumbersBelowReason, result.Reason);
    }

    [Fact]
    public void ANumbersQuoteReachingTwoLinesDownDoesNotCountAsTheLineBelow()
    {
        const string source = "Handling surcharge\n2 % 25 12,00\n3,00";
        var item = Item("Handling surcharge", "Handling surcharge") with { NetAmount = Num(3.00m, "12,00 3,00") };

        var result = Check(new Invoice([item]), source);

        Assert.Equal(["LineItems[1].NetAmount"], result.Unplaced);
        Assert.Equal(
            "2 values checked; every quote found in the document and matching its value; "
            + "unplaced: LineItems[1].NetAmount (quote not on the line of item 1).",
            result.Reason);
    }

    // Rule 4, amendment of 2026-12-01 (unplaced values): an unplaced value does not fail.

    [Fact]
    public void ANetAmountTwoLinesBelowItsDescriptionIsUnplacedAndTheRulePasses()
    {
        var result = Check(UnplacedInvoice.Invoice(), UnplacedInvoice.Source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Null(result.Field);
        Assert.Empty(result.Fields);
        Assert.Equal([UnplacedInvoice.NetAmountPath], result.Unplaced);
        Assert.Equal(
            "2 values checked; every quote found in the document and matching its value; "
            + "unplaced: LineItems[1].NetAmount (quote not on the line of item 1).",
            result.Reason);
    }

    [Fact]
    public void AnotherOffenceFailsAndListsTheUnplacedPathAfterTheFailingOnes()
    {
        // GrossTotal comes after the line items in walk order; its failure is still listed first.
        var invoice = UnplacedInvoice.Invoice() with { GrossTotal = Num(3.00m, "Gross total 3,00") };

        var result = Check(invoice, UnplacedInvoice.Source);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("GrossTotal", result.Field);
        Assert.Equal(["GrossTotal"], result.Fields);
        Assert.Equal([UnplacedInvoice.NetAmountPath], result.Unplaced);
        Assert.Equal(
            "GrossTotal: quote not found in document; unplaced: LineItems[1].NetAmount (quote not on the line of item 1)",
            result.Reason);
    }

    [Fact]
    public void AResultWithoutUnplacedPathsKeepsTheSharedEmptyDefault()
    {
        var passing = Gross(120.00m, "Total EUR 120,00", "Total EUR 120,00");
        var failing = Gross(120.00m, "Total EUR 120,00", "Total EUR 100,00");

        Assert.Empty(passing.Unplaced);
        Assert.Empty(failing.Unplaced);
        Assert.Same(new RuleResult("x", RuleStatus.Pass, "y").Unplaced, passing.Unplaced);
        Assert.Same(new RuleResult("x", RuleStatus.Pass, "y").Unplaced, failing.Unplaced);
        Assert.Equal(new RuleResult(RuleIds.SourceQuote, RuleStatus.Pass, passing.Reason), passing);
    }

    // Order and one reason per value.

    [Fact]
    public void AValueFailingTwoNewRulesGetsOnlyTheFirstReason()
    {
        // Longer than 160 characters and spread over five lines: rules 1 and 2 both fail.
        var source = string.Join('\n', Enumerable.Range(1, 5).Select(i => Padded("Line " + i.ToString(CultureInfo.InvariantCulture) + " ", 40)));
        var invoice = new Invoice([]) { Supplier = Named("Line 1", source) };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Name"], result.Fields);
        Assert.Equal("Supplier.Name: quote too long (204 characters, at most 160)", result.Reason);
    }

    [Fact]
    public void AValueFailingTheSpanAndTheSharingRuleGetsOnlyTheSpanReason()
    {
        const string source = "1 Sample Street\nBuilding 2\nFloor 3\n1010 Sampletown";
        const string quote = "1 Sample Street Building 2 Floor 3 1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress(quote, quote),
            Recipient = WithAddress(quote, quote),
        };

        var result = Check(invoice, source);

        Assert.Equal("Supplier.Address: quote spans more than 3 lines; Recipient.Address: quote spans more than 3 lines", result.Reason);
    }

    [Fact]
    public void ScopeReasonsAreListedInWalkOrderWithTheOtherReasons()
    {
        const string source = "Invoice INV-7\nBill to Placeholder Customer Ltd\nTotal EUR 120,00";
        var invoice = new Invoice([])
        {
            Number = Str("INV-7", "Invoice INV-8"),
            Supplier = Named("Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd"),
            Recipient = Named("Placeholder Customer Ltd", "Bill to Placeholder Customer Ltd"),
            GrossTotal = Num(121.00m, "Total EUR 120,00"),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Number", "Supplier.Name", "Recipient.Name", "GrossTotal"], result.Fields);
        Assert.Equal("Number", result.Field);
    }

    // Address parts (ADR 0014, amendment #41).

    // Two columns joined line by line, as PDF text extraction returns them.
    private const string SideBySide =
        "From                        To\n" +
        "Sample Supplier Ltd         Placeholder Customer Ltd\n" +
        "1 Sample Street             2 Example Road\n" +
        "1010 Sampletown             1020 Exampleville\n" +
        "Sampleland                  Exampleland";

    [Fact]
    public void AddressesPrintedSideBySidePassPartByPart()
    {
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street, 1010 Sampletown, Sampleland", "1 Sample Street"),
            Recipient = WithAddress("2 Example Road, 1020 Exampleville, Exampleland", "2 Example Road"),
        };

        var result = Check(invoice, SideBySide);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void APrintedBulletSeparatorMatchesAValueWrittenWithAComma()
    {
        const string source = "Sample Supplier Ltd\n1 Sample Street • 1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street • 1010 Sampletown") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void APartThatOccursNowhereFailsWithItsPosition()
    {
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown, Inventedland", "1 Sample Street") };

        var result = Check(invoice, SideBySide);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["Supplier.Address"], result.Fields);
        Assert.Equal("Supplier.Address: address part 3 not found near its quote", result.Reason);
    }

    [Fact]
    public void APartOneLinePastTheWindowFails()
    {
        // The quote starts on line 1; the window is lines 1 to MaxQuoteLines (3); the second part
        // is on line 4.
        const string source = "1 Sample Street\nBuilding 2\nFloor 3\n1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street") };

        Assert.Equal("Supplier.Address: address part 2 not found near its quote", Check(invoice, source).Reason);
    }

    [Fact]
    public void APartOnTheLastLineOfTheWindowPasses()
    {
        const string source = "1 Sample Street\nBuilding 2\n1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void APartAboveTheQuoteIsOutsideTheWindow()
    {
        const string source = "1010 Sampletown\n1 Sample Street";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street") };

        Assert.Equal("Supplier.Address: address part 2 not found near its quote", Check(invoice, source).Reason);
    }

    [Fact]
    public void APartMaySpanLinesInsideTheWindow()
    {
        const string source = "1 Sample Street\nBuilding 2\n1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, Building 2 1010 Sampletown", "1 Sample Street") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void TheSecondOccurrenceOfTheQuoteCanBeTheAnchor()
    {
        // The first occurrence (line 1) has the second part outside its window; the second
        // occurrence (line 5) has it on the next line.
        const string source = "1 Sample Street\nOther text\nMore text\nFiller\n1 Sample Street\n1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void TheReportedPartIsTheFirstFailingPartOfTheFirstAnchor()
    {
        // Anchor on line 1 holds part 2 but not part 3; anchor on line 6 holds part 3 but not
        // part 2. No anchor works; the first anchor in text order names part 3.
        const string source = "1 Sample Street\n1010 Sampletown\nFiller 1\nFiller 2\nFiller 3\n1 Sample Street\nSampleland";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown, Sampleland", "1 Sample Street") };

        Assert.Equal("Supplier.Address: address part 3 not found near its quote", Check(invoice, source).Reason);
    }

    [Fact]
    public void AValueIsSplitAtLineBreaksBeforeItIsNormalised()
    {
        const string source = "1 Sample Street\n1010 Sampletown";
        var passes = new Invoice([]) { Supplier = WithAddress("1 Sample Street\r\n1010 Sampletown", "1 Sample Street") };
        var fails = new Invoice([]) { Supplier = WithAddress("1 Sample Street\nInventedland", "1 Sample Street") };

        Assert.Equal(RuleStatus.Pass, Check(passes, source).Status);
        Assert.Equal("Supplier.Address: address part 2 not found near its quote", Check(fails, source).Reason);
    }

    [Fact]
    public void EmptyPartsAreDropped()
    {
        const string source = "1 Sample Street\n1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, , 1010 Sampletown,", "1 Sample Street") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void AnAddressQuoteWithoutTheFirstPartDoesNotMatch()
    {
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1010 Sampletown") };

        Assert.Equal("Supplier.Address: value does not match its quote", Check(invoice, SideBySide).Reason);
    }

    [Fact]
    public void ASingleLineQuoteOfTheWholeAddressStillPasses()
    {
        const string source = "Sample Supplier Ltd\n1 Sample Street, 1010 Sampletown";
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street, 1010 Sampletown") };

        Assert.Equal(RuleStatus.Pass, Check(invoice, source).Status);
    }

    [Fact]
    public void TheLengthRuleComesBeforeThePartCheck()
    {
        var quote = Padded("1 Sample Street ", 170);
        var invoice = new Invoice([]) { Supplier = WithAddress("1 Sample Street, Inventedland", quote) };

        Assert.Equal("Supplier.Address: quote too long (170 characters, at most 160)", Check(invoice, quote).Reason);
    }

    [Fact]
    public void AnAddressFailingThePartCheckStillCountsInTheSharingRule()
    {
        // Both quotes have the one occurrence on line 1; the supplier's address fails the part
        // check and keeps that reason, the recipient's fails as shared with it.
        const string source = "1 Sample Street\n1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street, Inventedland", "1 Sample Street"),
            Recipient = WithAddress("1 Sample Street", "1 Sample Street"),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Address", "Recipient.Address"], result.Fields);
        Assert.Equal(
            "Supplier.Address: address part 2 not found near its quote; Recipient.Address: quote shared with Supplier.Address",
            result.Reason);
    }

    [Fact]
    public void TwoAddressesSharingTheirOnlyOccurrenceStillFailAsShared()
    {
        const string source = "1 Sample Street\n1010 Sampletown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street"),
            Recipient = WithAddress("1 Sample Street, 1010 Sampletown", "1 Sample Street"),
        };

        Assert.Equal(
            "Supplier.Address: quote shared with Recipient.Address; Recipient.Address: quote shared with Supplier.Address",
            Check(invoice, source).Reason);
    }

    // Address parts in rule 3 (ADR 0014, amendment #61): two addresses side by side, each line
    // holding one line of both, quoted with the whole block for both values.
    private const string ColumnsBlock = "Elm Road 4 Harbour Street 17\n4020 Northtown 80331 Southcity\nSampleland Exampleland";

    [Fact]
    public void TwoAddressesSideBySideQuotedWithTheSharedBlockBothPass()
    {
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("Elm Road 4\n4020 Northtown\nSampleland", ColumnsBlock),
            Recipient = WithAddress("Harbour Street 17\n80331 Southcity\nExampleland", ColumnsBlock),
        };

        var result = Check(invoice, ColumnsBlock);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void OnePrintedAddressUsedForBothValuesStillFailsAsShared()
    {
        const string source = "Elm Road 4\n4020 Northtown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("Elm Road 4\n4020 Northtown", source),
            Recipient = WithAddress("Elm Road 4\n4020 Northtown", source),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Address", "Recipient.Address"], result.Fields);
        Assert.Equal(
            "Supplier.Address: quote shared with Recipient.Address; Recipient.Address: quote shared with Supplier.Address",
            result.Reason);
    }

    [Fact]
    public void TheSameAddressPrintedTwiceInSeparateBlocksStillPasses()
    {
        const string source = "Elm Road 4\n4020 Northtown\nline\nline\nElm Road 4\n4020 Northtown";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("Elm Road 4, 4020 Northtown", "Elm Road 4"),
            Recipient = WithAddress("Elm Road 4, 4020 Northtown", "Elm Road 4"),
        };

        var result = Check(invoice, source);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void AnAddressFailingThePartCheckBesideTheColumnsKeepsItsReasonAndItsPartnerIsJudgedByQuote()
    {
        // The recipient's parts are all found, but the supplier's address fails the part check,
        // so the pair is compared by the one shared quote occurrence, as before.
        const string source = "Elm Road 4 Harbour Street 17\n4020 Northtown 80331 Southcity";
        var invoice = new Invoice([])
        {
            Supplier = WithAddress("Elm Road 4, Inventedland", source),
            Recipient = WithAddress("Harbour Street 17, 80331 Southcity", source),
        };

        var result = Check(invoice, source);

        Assert.Equal(["Supplier.Address", "Recipient.Address"], result.Fields);
        Assert.Equal(
            "Supplier.Address: address part 2 not found near its quote; Recipient.Address: quote shared with Supplier.Address",
            result.Reason);
    }

    [Fact]
    public void OtherPathsAreNotSplitIntoParts()
    {
        const string source = "Sample Supplier Ltd\nBranch Office";
        var invoice = new Invoice([]) { Supplier = Named("Sample Supplier Ltd, Branch Office", "Sample Supplier Ltd") };

        Assert.Equal("Supplier.Name: value does not match its quote", Check(invoice, source).Reason);
    }
}
