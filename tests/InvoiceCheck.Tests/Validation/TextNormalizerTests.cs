using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Validation;

// Tests for the normalisation applied to source text and quotes alike.
// Decision: docs/adr/0007-model-proposes-code-decides.md
public class TextNormalizerTests
{
    [Fact]
    public void LineBreaksTabsAndFormFeedsCollapseToOneSpace()
    {
        Assert.Equal("Service fee March", TextNormalizer.Normalize("Service\r\nfee \t\f March"));
    }

    [Fact]
    public void LeadingAndTrailingWhitespaceIsTrimmed()
    {
        Assert.Equal("Total", TextNormalizer.Normalize(" \n Total \n "));
    }

    [Fact]
    public void NonBreakingSpacesBecomeOrdinarySpaces()
    {
        Assert.Equal("EUR 1.234,56", TextNormalizer.Normalize("EUR 1.234,56"));
        Assert.Equal("1 234", TextNormalizer.Normalize("1 234"));
    }

    [Fact]
    public void LigaturesAreResolved()
    {
        Assert.Equal("office supplies", TextNormalizer.Normalize("oﬃce supplies"));
    }

    [Theory]
    [InlineData('‐')]
    [InlineData('‑')]
    [InlineData('‒')]
    [InlineData('–')] // en dash
    [InlineData('—')]
    [InlineData('―')]
    [InlineData('−')] // minus sign
    public void DashesBecomeHyphenMinus(char dash)
    {
        Assert.Equal("2026-01-15", TextNormalizer.Normalize($"2026{dash}01{dash}15"));
    }

    [Fact]
    public void TypographicQuotesBecomeStraightQuotes()
    {
        Assert.Equal("'Basic' plan", TextNormalizer.Normalize("‘Basic’ plan"));
        Assert.Equal("\"Basic\" plan", TextNormalizer.Normalize("“Basic” plan"));
        Assert.Equal("\"Basic\" plan", TextNormalizer.Normalize("„Basic“ plan"));
        Assert.Equal("\"Basic\" plan", TextNormalizer.Normalize("«Basic» plan"));
    }

    [Fact]
    public void CaseIsPreserved()
    {
        Assert.Equal("Invoice INVOICE invoice", TextNormalizer.Normalize("Invoice INVOICE invoice"));
    }

    [Fact]
    public void WhitespaceOnlyBecomesEmpty()
    {
        Assert.Equal(string.Empty, TextNormalizer.Normalize(" \r\n\t "));
    }
}
