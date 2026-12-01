using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the part check of address values. All addresses are invented.
// Decision: docs/adr/0014-quote-scope.md
public class AddressPartsCheckTests
{
    [Fact]
    public void AnAddressIsSplitAtLineBreaksAndCommasAndEmptyPartsAreDropped()
    {
        Assert.Equal(["1 Sample Street", "1010 Sampletown", "Region"], AddressPartsCheck.AddressParts("1 Sample Street\r\n1010 Sampletown, , Region"));
        Assert.Equal([","], AddressPartsCheck.AddressParts(" , "));
    }

    [Fact]
    public void OnlyPartyAddressValuesHaveParts()
    {
        Assert.NotNull(AddressPartsCheck.PartsOf(new InvoiceValue("Supplier.Address", ValueKind.Text, "1 Sample Street", null)));
        Assert.Null(AddressPartsCheck.PartsOf(new InvoiceValue("Supplier.Name", ValueKind.Text, "Sample Ltd", null)));
        Assert.Null(AddressPartsCheck.PartsOf(new InvoiceValue("LineItems[1].Description", ValueKind.Text, "Address check", null)));
    }

    [Fact]
    public void APartFarFromEveryAnchorNamesItsPosition()
    {
        var lines = new SourceLines("1 Sample Street\nline\nline\nline\n1010 Sampletown");
        var anchors = QuoteSpanCheck.Admissible(lines.Find("1 Sample Street"));

        Assert.Equal("address part 2 not found near its quote", AddressPartsCheck.Reason(lines, ["1 Sample Street", "1010 Sampletown"], anchors));
    }

    [Fact]
    public void APartWithinTheWindowOfAnAnchorPasses()
    {
        var lines = new SourceLines("1 Sample Street\n1010 Sampletown");
        var anchors = QuoteSpanCheck.Admissible(lines.Find("1 Sample Street"));

        Assert.Null(AddressPartsCheck.Reason(lines, ["1 Sample Street", "1010 Sampletown"], anchors));
    }

    [Fact]
    public void ThePlacementOfAnAddressHoldsTheAnchorAndTheOccurrencesOfEveryPart()
    {
        // Two addresses side by side, quoted with the whole three-line block.
        const string source = "Elm Road 4 Harbour Street 17\n4020 Northtown 80331 Southcity\nSampleland Exampleland";
        var lines = new SourceLines(source);
        var anchors = QuoteSpanCheck.Admissible(lines.Find(TextNormalizer.Normalize(source)));

        var placement = Assert.Single(AddressPartsCheck.Placements(lines, ["Elm Road 4", "4020 Northtown", "Sampleland"], anchors));

        Assert.Equal(Assert.Single(anchors), placement.Anchor);
        Assert.Equal(
            [[new SourceOccurrence(0, 10, 1, 1)], [new SourceOccurrence(29, 14, 2, 2)], [new SourceOccurrence(60, 10, 3, 3)]],
            placement.Parts);
    }

    [Fact]
    public void AnAnchorThatMissesAPartHasNoPlacementAndAOnePartAddressIsPlacedAtItsQuote()
    {
        var lines = new SourceLines("1 Sample Street\nline\nline\nline\n1 Sample Street\n1010 Sampletown");
        var anchors = QuoteSpanCheck.Admissible(lines.Find("1 Sample Street"));

        var placement = Assert.Single(AddressPartsCheck.Placements(lines, ["1 Sample Street", "1010 Sampletown"], anchors));
        Assert.Equal(5, placement.Anchor.FirstLine);

        var wholeLine = new SourceLines("From 1 Sample Street");
        var quoted = QuoteSpanCheck.Admissible(wholeLine.Find("From 1 Sample Street"));
        var single = Assert.Single(AddressPartsCheck.Placements(wholeLine, ["1 Sample Street"], quoted));
        Assert.Equal([[Assert.Single(quoted)]], single.Parts);
    }
}
