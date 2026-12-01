using InvoiceCheck.Domain;

namespace InvoiceCheck.Tests.Domain;

public class ExtractedTests
{
    [Fact]
    public void MissingHasNoValueAndNoQuote()
    {
        Assert.Null(Extracted<decimal?>.Missing.Value);
        Assert.Null(Extracted<decimal?>.Missing.SourceQuote);
        Assert.False(Extracted<decimal?>.Missing.HasValue);
        Assert.Null(Extracted<string?>.Missing.Value);
        Assert.Null(Extracted<DateOnly?>.Missing.Value);
    }

    [Fact]
    public void ValueMayBePresentWithoutQuote()
    {
        var value = new Extracted<decimal?>(12.50m, null);

        Assert.True(value.HasValue);
        Assert.Equal(12.50m, value.Value);
        Assert.Null(value.SourceQuote);
    }

    [Fact]
    public void QuoteMayBePresentWithoutValue()
    {
        var value = new Extracted<decimal?>(null, "total: n/a");

        Assert.False(value.HasValue);
        Assert.Equal("total: n/a", value.SourceQuote);
    }

    [Fact]
    public void ZeroIsAValueNotMissing()
    {
        var value = new Extracted<decimal?>(0m, "0,00");

        Assert.True(value.HasValue);
        Assert.Equal(0m, value.Value);
    }

    [Fact]
    public void EqualValuesAndQuotesAreEqual()
    {
        Assert.Equal(new Extracted<string?>("EUR", "EUR"), new Extracted<string?>("EUR", "EUR"));
        Assert.NotEqual(new Extracted<string?>("EUR", "EUR"), new Extracted<string?>("EUR", "Currency: EUR"));
    }
}
