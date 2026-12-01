using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for rules 1 and 2 of the quote scope (length and line span). All text is invented.
// Decision: docs/adr/0014-quote-scope.md
public class QuoteSpanCheckTests
{
    [Fact]
    public void OnlyOccurrencesWithinTheLineLimitAreAdmissible()
    {
        var lines = new SourceLines("Sample\nStreet 1\nSampletown\nRegion\nSample Street 1 Sampletown Region");

        var admissible = QuoteSpanCheck.Admissible(lines.Find("Sample Street 1 Sampletown Region"));

        Assert.Equal(5, Assert.Single(admissible).FirstLine);
    }

    [Fact]
    public void ATooLongQuoteFailsRuleOneBeforeRuleTwo()
    {
        var quote = new string('x', QuoteScope.MaxQuoteLength + 1);

        Assert.Equal(QuoteSpanCheck.QuoteTooLong(quote.Length), QuoteSpanCheck.Reason(quote, []));
        Assert.Equal($"quote too long ({quote.Length} characters, at most {QuoteScope.MaxQuoteLength})", QuoteSpanCheck.Reason(quote, []));
    }

    [Fact]
    public void AQuoteWithoutAdmissibleOccurrencesSpansTooManyLines()
    {
        Assert.Equal(SourceQuoteRule.QuoteSpansTooManyLines, QuoteSpanCheck.Reason("short", []));
        Assert.Null(QuoteSpanCheck.Reason("short", [new SourceOccurrence(0, 5, 1, 1)]));
    }
}
