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

    // ---- addresses compared by their found parts (amendment "address parts in rule 3") ------

    // Two addresses printed side by side; the text layer joins the columns line by line.
    private const string SideBySide = "Elm Road 4 Harbour Street 17\n4020 Northtown 80331 Southcity\nSampleland Exampleland";

    private static QuoteCandidate Address(SourceLines lines, string path, string value, string quote)
    {
        var parts = AddressPartsCheck.AddressParts(value);
        var admissible = QuoteSpanCheck.Admissible(lines.Find(TextNormalizer.Normalize(quote)));
        return new(new InvoiceValue(path, ValueKind.Text, value, quote), admissible, AddressPartsCheck.Placements(lines, parts, admissible));
    }

    [Fact]
    public void TwoAddressesSideBySideWithASharedQuoteAreNotShared()
    {
        var lines = new SourceLines(SideBySide);
        var supplier = Address(lines, "Supplier.Address", "Elm Road 4\n4020 Northtown\nSampleland", SideBySide);
        var recipient = Address(lines, "Recipient.Address", "Harbour Street 17\n80331 Southcity\nExampleland", SideBySide);

        Assert.Empty(QuoteSharingCheck.Shared([supplier, recipient], _ => false));
    }

    [Fact]
    public void OnePrintedAddressUsedForBothValuesIsShared()
    {
        const string source = "Elm Road 4\n4020 Northtown";
        var lines = new SourceLines(source);
        var supplier = Address(lines, "Supplier.Address", "Elm Road 4\n4020 Northtown", source);
        var recipient = Address(lines, "Recipient.Address", "Elm Road 4\n4020 Northtown", source);

        Assert.Equal(
            [("Supplier.Address", "Recipient.Address"), ("Recipient.Address", "Supplier.Address")],
            QuoteSharingCheck.Shared([supplier, recipient], _ => false));
    }

    [Fact]
    public void APartPrintedOnceForBothAddressesIsSharedAndPrintedTwiceIsNot()
    {
        // The search must try the second occurrence of a repeated part for the one address
        // when the other address needs the first.
        const string once = "Elm Road 4 Harbour Street 17\nSampleland";
        const string twice = "Elm Road 4 Harbour Street 17\nSampleland Sampleland";

        foreach (var (source, expectShared) in new[] { (once, true), (twice, false) })
        {
            var lines = new SourceLines(source);
            var supplier = Address(lines, "Supplier.Address", "Elm Road 4, Sampleland", "Elm Road 4");
            var recipient = Address(lines, "Recipient.Address", "Harbour Street 17, Sampleland", "Harbour Street 17");

            Assert.Equal(expectShared, QuoteSharingCheck.Shared([supplier, recipient], _ => false).Count == 2);
        }
    }

    [Fact]
    public void SingleLineAddressesAreComparedByTheirQuoteAsBefore()
    {
        // Each one-part value is found inside the line, but the quote is the whole line for both.
        const string source = "Elm Road 4 Harbour Street 17";
        var lines = new SourceLines(source);
        var supplier = Address(lines, "Supplier.Address", "Elm Road 4", source);
        var recipient = Address(lines, "Recipient.Address", "Harbour Street 17", source);

        Assert.Equal(
            [("Supplier.Address", "Recipient.Address"), ("Recipient.Address", "Supplier.Address")],
            QuoteSharingCheck.Shared([supplier, recipient], _ => false));
    }

    [Fact]
    public void AOnePartAddressBesideAMultiPartAddressWhosePartsItDoesNotOverlapIsNotShared()
    {
        // The recipient quotes the side-by-side block, which overlaps the supplier's one-part
        // quote, so a plain quote comparison would fail the pair. The supplier's one range is its
        // whole quote occurrence; it overlaps none of the recipient's found parts.
        const string source = "Elm Road 4 Harbour Street 17\n4020 Northtown 80331 Southcity";
        var lines = new SourceLines(source);
        var supplier = Address(lines, "Supplier.Address", "Elm Road 4", "Elm Road 4");
        var recipient = Address(lines, "Recipient.Address", "Harbour Street 17\n80331 Southcity", source);

        Assert.Single(supplier.Placements!);
        Assert.True(supplier.Admissible.Single().Overlaps(recipient.Admissible.Single()));
        Assert.Empty(QuoteSharingCheck.Shared([supplier, recipient], _ => false));
    }

    [Fact]
    public void AOnePartAddressOverlappingAFoundPartOfAMultiPartAddressIsShared()
    {
        // Each quote occurs once, so each address has one placement. The two quotes do not
        // overlap, but the supplier's one range is the recipient's only occurrence of its second
        // part, so the pair is shared.
        const string source = "Harbour Street 17\n4020 Northtown";
        var lines = new SourceLines(source);
        var supplier = Address(lines, "Supplier.Address", "4020 Northtown", "4020 Northtown");
        var recipient = Address(lines, "Recipient.Address", "Harbour Street 17, 4020 Northtown", "Harbour Street 17");

        Assert.Single(supplier.Placements!);
        Assert.Single(recipient.Placements!);
        Assert.False(supplier.Admissible.Single().Overlaps(recipient.Admissible.Single()));

        var shared = QuoteSharingCheck.Shared([supplier, recipient], _ => false);

        Assert.Equal([("Supplier.Address", "Recipient.Address"), ("Recipient.Address", "Supplier.Address")], shared);
        Assert.Equal(
            ["quote shared with Recipient.Address", "quote shared with Supplier.Address"],
            shared.Select(pair => QuoteSharingCheck.QuoteSharedWith(pair.Partner)));
    }

    [Fact]
    public void AnAddressWithAReasonMakesThePairComparedByQuote()
    {
        // The pair would be separate by parts, but the supplier's address already has a reason,
        // so the recipient's address is judged by the shared quote, as before.
        var lines = new SourceLines(SideBySide);
        var supplier = Address(lines, "Supplier.Address", "Elm Road 4\n4020 Northtown\nSampleland", SideBySide);
        var recipient = Address(lines, "Recipient.Address", "Harbour Street 17\n80331 Southcity\nExampleland", SideBySide);

        var shared = QuoteSharingCheck.Shared([supplier, recipient], path => path == "Supplier.Address");

        Assert.Equal([("Recipient.Address", "Supplier.Address")], shared);
    }
}
