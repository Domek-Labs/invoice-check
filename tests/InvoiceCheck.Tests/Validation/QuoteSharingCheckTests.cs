using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for rule 3 of the quote scope: two party values of the same kind must not share their
// only quote occurrence. All names are invented.
// Decision: docs/adr/0014-quote-scope.md
public class QuoteSharingCheckTests
{
    private static QuoteCandidate Candidate(string path, params SourceOccurrence[] admissible) =>
        new(new InvoiceValue(path, ValueKind.Text, "Sample Ltd", "Sample Ltd"), admissible);

    [Fact]
    public void TwoNamesOnTheSameOccurrenceShareTheirQuote()
    {
        var occurrence = new SourceOccurrence(0, 10, 1, 1);

        var shared = QuoteSharingCheck.Shared([Candidate("Supplier.Name", occurrence), Candidate("Recipient.Name", occurrence)], _ => false);

        Assert.Equal([("Supplier.Name", "Recipient.Name"), ("Recipient.Name", "Supplier.Name")], shared);
        Assert.Equal("quote shared with Recipient.Name", QuoteSharingCheck.QuoteSharedWith("Recipient.Name"));
    }

    [Fact]
    public void SeparateOccurrencesOrDifferentKindsDoNotShare()
    {
        var first = new SourceOccurrence(0, 10, 1, 1);
        var second = new SourceOccurrence(20, 10, 3, 3);

        Assert.Empty(QuoteSharingCheck.Shared([Candidate("Supplier.Name", first, second), Candidate("Recipient.Name", first, second)], _ => false));
        Assert.Empty(QuoteSharingCheck.Shared([Candidate("Supplier.Name", first), Candidate("Recipient.Address", first)], _ => false));
    }

    [Fact]
    public void AValueThatAlreadyHasAReasonIsNotJudgedAgain()
    {
        var occurrence = new SourceOccurrence(0, 10, 1, 1);

        var shared = QuoteSharingCheck.Shared([Candidate("Supplier.Name", occurrence), Candidate("Recipient.Name", occurrence)], path => path == "Supplier.Name");

        Assert.Equal([("Recipient.Name", "Supplier.Name")], shared);
    }
}
