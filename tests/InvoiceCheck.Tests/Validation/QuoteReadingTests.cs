using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for reading numbers, dates and currencies from a quote, the helper the source-quote
// rule matches values with. All text is invented.
// Decision: docs/adr/0007-model-proposes-code-decides.md
public class QuoteReadingTests
{
    [Fact]
    public void NumbersInReadsBothSeparatorConventions()
    {
        var numbers = QuoteReading.NumbersIn("Total 1.234,56 or 1,234.56");

        Assert.Contains(1234.56m, numbers);
        Assert.DoesNotContain(123456m, numbers);
    }

    [Fact]
    public void DatesInReadsEveryAcceptedFormAndSkipsImpossibleDates()
    {
        Assert.Equal([new DateOnly(2026, 1, 15)], QuoteReading.DatesIn("Date: 15.1.2026"));
        Assert.Equal([new DateOnly(2026, 1, 15)], QuoteReading.DatesIn("Date: 2026-01-15"));
        Assert.Equal([new DateOnly(2026, 1, 15)], QuoteReading.DatesIn("Date: 15/01/2026"));
        Assert.Empty(QuoteReading.DatesIn("Date: 31.02.2026"));
    }

    [Fact]
    public void ACurrencyCodeMatchesAnyPrintedFormOrNameOfTheSameCode()
    {
        Assert.True(QuoteReading.CurrencyMatches("EUR", "Total € 120,00"));
        Assert.True(QuoteReading.CurrencyMatches("CHF", "Total Fr. 120.00"));
        Assert.True(QuoteReading.CurrencyMatches("EUR", "Amounts in Euro"));
        Assert.False(QuoteReading.CurrencyMatches("EUR", "Total $ 120.00"));
    }

    [Fact]
    public void ACurrencyNameMatchesOnlyAsAWholeWord()
    {
        Assert.False(QuoteReading.CurrencyMatches("EUR", "Eurozone pricing"));
    }

    [Fact]
    public void EveryPrintedFormIsListedOnceAndNoNameIsAPrintedForm()
    {
        Assert.Equal(QuoteReading.CurrencyForms.Count, QuoteReading.CurrencyForms.Select(f => f.Printed).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(QuoteReading.CurrencyForms, f => CurrencyNamesContain(f.Printed));
    }

    [Fact]
    public void RemoveWhitespaceDropsEveryWhitespaceCharacter()
    {
        Assert.Equal("QZ001234", QuoteReading.RemoveWhitespace("QZ00 12\t34\n"));
    }

    private static bool CurrencyNamesContain(string text) =>
        InvoiceCheck.Validation.CurrencyNames.All.Any(n => string.Equals(n.Name, text, StringComparison.OrdinalIgnoreCase));
}
