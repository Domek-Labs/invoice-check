using InvoiceCheck.Extraction;
using InvoiceCheck.Validation;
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

        Assert.Equal(160, QuoteScope.MaxQuoteLength);
        Assert.Equal(3, QuoteScope.MaxQuoteLines);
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
            "Quote each party's values from where they are printed for that party: supplier values from the supplier's block or the supplier's footer, recipient values from the recipient's block, never from the other party's block.",
            prompt,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Quote supplier values from the supplier's block and recipient values", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptAsksForTheValueAsPrintedInTheQuote()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains("the shortest exact passage of the invoice text that contains the value as printed.", prompt, StringComparison.Ordinal);
        Assert.Contains("Amounts, quantities, rates and dates are converted only in `value` (rules 7 to 9), never in the quote.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptLetsOnlyFieldsOfDifferentKindsShareAPrinting()
    {
        // ADR 0014 rule 3: two values of the same kind need separate printings; rule 4: a line
        // item's net amount stays on its item's line, so the example uses a single item's line.
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains("not a longer passage that also holds the values of other fields.", prompt, StringComparison.Ordinal);
        Assert.Contains("Fields of different kinds may share the same printed text:", prompt, StringComparison.Ordinal);
        Assert.Contains("the item's net amount and the net total may both quote that line.", prompt, StringComparison.Ordinal);
        Assert.Contains(
            "Two values of the same kind (the supplier's and the recipient's name, address, VAT ID or IBAN) never share one printing.",
            prompt,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptLetsAPartyQuoteItsIdentifiersFromTheFooter()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains(
            "A VAT ID or IBAN is often printed in the footer rather than in the address block; quote it from where it is printed.",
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
    public void TheLoadedPromptAsksForTheTaxExemptionNote()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains(
            "If the invoice states that the supply is exempt from VAT (usually one sentence with a legal reference), put that sentence in `taxExemptionNote`",
            prompt,
            StringComparison.Ordinal);
        Assert.Contains("If the invoice states no exemption, set `taxExemptionNote` to `null`.", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLoadedPromptAsksForTheUnitOfEachLineItem()
    {
        var prompt = ExtractionPrompts.ExtractInvoice;

        Assert.Contains(
            "Put the unit printed for its quantity (for example `h`, `pcs`, `month` or `%`) in `unit`, quoted like every other value; set `unit` to `null` when no unit is printed.",
            prompt,
            StringComparison.Ordinal);
        Assert.DoesNotContain("from the line above", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("from another line", prompt, StringComparison.Ordinal);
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
        Assert.Equal($"quote spans more than {QuoteScope.MaxQuoteLines} lines", SourceQuoteRule.QuoteSpansTooManyLines);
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
