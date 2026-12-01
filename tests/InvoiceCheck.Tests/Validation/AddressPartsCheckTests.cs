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
}
