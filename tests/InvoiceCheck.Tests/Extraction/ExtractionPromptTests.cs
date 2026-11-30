using InvoiceCheck.Extraction;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Extraction;

// Tests for the loaded extraction prompt: the quote instructions and the limits filled in from
// SourceQuoteRule, so prompt and rule cannot drift apart. No test calls a model.
// Decision: docs/adr/0011-extraction-pipeline.md, docs/adr/0014-quote-scope.md
public class ExtractionPromptTests
{
    private static string Template() =>
        File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "InvoiceCheck", "Extraction", "Prompts", "extract-invoice.md"));

    [Fact]
    public void TheLoadedPromptAsksForTheShortestVerbatimQuote()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains("the shortest exact passage of the invoice text that contains the value", prompt, StringComparison.Ordinal);
        Assert.Contains("copied verbatim", prompt, StringComparison.Ordinal);
        Assert.Contains("Do not paraphrase", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptStatesTheLimitsOfTheRule()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Equal(160, SourceQuoteRule.MaxQuoteLength);
        Assert.Equal(3, SourceQuoteRule.MaxQuoteLines);
        Assert.Contains("one line of the invoice where possible", prompt, StringComparison.Ordinal);
        Assert.Contains("never more than 3 lines and never more than 160 characters", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptAsksForOneFieldPerQuote()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains("A quote supports exactly one field.", prompt, StringComparison.Ordinal);
        Assert.Contains("For a line item, quote its quantity, unit price and net amount from that item's own line.", prompt, StringComparison.Ordinal);
        Assert.Contains(
            "Quote supplier values from the supplier's block and recipient values from the recipient's block, never from the other party's block.",
            prompt,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptAsksForNullInsteadOfAGuess()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains("Never guess. If a value is not printed on the invoice, set `value` and `sourceQuote` to `null`.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptHasNoUnfilledPlaceholder()
    {
        Assert.DoesNotContain("{{", ExtractionPrompts.ExtractInvoice, StringComparison.Ordinal);
        Assert.DoesNotContain("}}", ExtractionPrompts.ExtractInvoice, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePromptFileCarriesThePlaceholdersNotTheNumbers()
    {
        var template = Template();

        Assert.Contains(ExtractionPrompts.MaxQuoteLinesPlaceholder, template, StringComparison.Ordinal);
        Assert.Contains(ExtractionPrompts.MaxQuoteLengthPlaceholder, template, StringComparison.Ordinal);
        Assert.DoesNotContain("160", template, StringComparison.Ordinal);
        Assert.DoesNotContain("3 lines", template, StringComparison.Ordinal);
    }

    [Fact]
    public void FillingWithOtherLimitsChangesTheNumbersInThePrompt()
    {
        var filled = ExtractionPrompts.Fill(Template(), maxQuoteLength: 1200, maxQuoteLines: 5);

        Assert.Contains("never more than 5 lines and never more than 1200 characters", filled, StringComparison.Ordinal);
        Assert.DoesNotContain("160", filled, StringComparison.Ordinal);
        Assert.NotEqual(ExtractionPrompts.ExtractInvoice, filled);
    }

    [Fact]
    public void FillFailsOnAnUnknownPlaceholder()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ExtractionPrompts.Fill("at most {{maxQuoteLength}} characters and {{maxQuoteWords}} words", 160, 3));

        Assert.Equal("The prompt has an unfilled placeholder {{maxQuoteWords}}.", error.Message);
    }

    [Fact]
    public void TheLineSpanReasonNamesTheRulesLimit()
    {
        Assert.Equal($"quote spans more than {SourceQuoteRule.MaxQuoteLines} lines", SourceQuoteRule.QuoteSpansTooManyLines);
    }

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
}
