using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for rule 4 of the quote scope: a line item's numbers on the line of its description.
// All text is invented.
// Decision: docs/adr/0014-quote-scope.md
public class LineItemLocalityCheckTests
{
    private static QuoteCandidate Candidate(string path, int line) =>
        new(new InvoiceValue(path, ValueKind.Text, "x", "x"), [new SourceOccurrence(line * 100, 5, line, line)]);

    [Fact]
    public void NumbersOnTheLineOfTheirDescriptionOrDirectlyBelowArePlaced()
    {
        QuoteCandidate[] candidates =
        [
            Candidate("LineItems[1].Description", 1),
            Candidate("LineItems[1].Quantity", 1),
            Candidate("LineItems[1].NetAmount", 2),
        ];

        Assert.Empty(LineItemLocalityCheck.Unplaced(candidates, _ => false));
    }

    [Fact]
    public void NumbersTwoLinesBelowOrUnderAnotherItemsDescriptionAreUnplaced()
    {
        QuoteCandidate[] candidates =
        [
            Candidate("LineItems[1].Description", 1),
            Candidate("LineItems[2].Description", 2),
            Candidate("LineItems[1].Quantity", 2),
            Candidate("LineItems[1].NetAmount", 3),
        ];

        Assert.Equal(["LineItems[1].Quantity", "LineItems[1].NetAmount"], LineItemLocalityCheck.Unplaced(candidates, _ => false));
    }

    [Fact]
    public void AnItemWhoseDescriptionHasAReasonIsNotChecked()
    {
        QuoteCandidate[] candidates = [Candidate("LineItems[1].Description", 1), Candidate("LineItems[1].Quantity", 5)];

        Assert.Empty(LineItemLocalityCheck.Unplaced(candidates, path => path == "LineItems[1].Description"));
    }
}
