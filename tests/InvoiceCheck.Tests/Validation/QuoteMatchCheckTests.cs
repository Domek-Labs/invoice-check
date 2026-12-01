using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the quote presence and match check of the source-quote rule. All text is invented.
// Decision: docs/adr/0007-model-proposes-code-decides.md, docs/adr/0014-quote-scope.md
public class QuoteMatchCheckTests
{
    private static readonly SourceLines Lines = new("Invoice INV-7\nTotal 120,00 EUR");

    [Fact]
    public void ABlankQuoteIsMissing()
    {
        var outcome = QuoteMatchCheck.Check(new InvoiceValue("NetTotal", ValueKind.Money, 120m, "  "), Lines, null);

        Assert.Equal(SourceQuoteRule.QuoteMissing, outcome.Reason);
    }

    [Fact]
    public void AQuoteThatIsNotInTheTextIsNotFound()
    {
        var outcome = QuoteMatchCheck.Check(new InvoiceValue("NetTotal", ValueKind.Money, 120m, "Total 130,00"), Lines, null);

        Assert.Equal(SourceQuoteRule.QuoteNotFound, outcome.Reason);
    }

    [Fact]
    public void AValueThatCannotBeReadFromItsQuoteIsAMismatch()
    {
        var outcome = QuoteMatchCheck.Check(new InvoiceValue("NetTotal", ValueKind.Money, 121m, "Total 120,00"), Lines, null);

        Assert.Equal(SourceQuoteRule.ValueMismatch, outcome.Reason);
    }

    [Fact]
    public void AMatchingValueHasNoReasonAndKeepsItsOccurrences()
    {
        var outcome = QuoteMatchCheck.Check(new InvoiceValue("NetTotal", ValueKind.Money, 120m, "Total 120,00"), Lines, null);

        Assert.Null(outcome.Reason);
        Assert.Equal("Total 120,00", outcome.Quote);
        Assert.Equal(2, Assert.Single(outcome.Occurrences).FirstLine);
    }

    [Fact]
    public void ANumberWithATooLongQuoteGetsTheLengthReasonBeforeTheMatch()
    {
        var text = "Total 120,00 " + new string('x', QuoteScope.MaxQuoteLength);
        var outcome = QuoteMatchCheck.Check(new InvoiceValue("NetTotal", ValueKind.Money, 999m, text), new SourceLines(text), null);

        Assert.Equal(QuoteSpanCheck.QuoteTooLong(text.Length), outcome.Reason);
    }
}
