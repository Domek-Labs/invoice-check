using InvoiceCheck.Domain;
using InvoiceCheck.Extraction;
using InvoiceCheck.Tests.Fakes;
using InvoiceCheck.Tests.Fixtures;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Validation;

/// <summary>
/// The typed field path: every shape round-trips through its string form, malformed strings are
/// rejected without throwing, and the walk of each fixture yields exactly the path strings it
/// yielded before the type existed. Every invoice is invented; nothing calls a model.
/// Decision: docs/adr/0019-typed-field-path.md
/// </summary>
public class FieldPathTests
{
    public static TheoryData<string> EveryShape => new()
    {
        "Number", "IssueDate", "Currency", "TaxExemptionNote", "NetTotal", "TaxTotal", "GrossTotal",
        "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
        "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
        "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].Unit", "LineItems[1].UnitPrice",
        "LineItems[1].NetAmount", "LineItems[12].TaxRate",
        "TaxBreakdown[1].Rate", "TaxBreakdown[2].Net", "TaxBreakdown[30].Tax",
        "LineItems", "TaxBreakdown", "TaxRate",
    };

    [Theory]
    [MemberData(nameof(EveryShape))]
    public void EveryShapeRoundTripsThroughItsStringForm(string text)
    {
        Assert.True(FieldPath.TryParse(text, out var path));

        Assert.Equal(text, path.ToString());
        Assert.Equal(path, FieldPath.Parse(text));
    }

    [Fact]
    public void FactoriesBuildTheStringFormAndItsParts()
    {
        Assert.Equal("Number", FieldPath.Value("Number").ToString());
        Assert.Equal("Supplier.Name", FieldPath.Supplier("Name").ToString());
        Assert.Equal("Recipient.Iban", FieldPath.Recipient("Iban").ToString());
        Assert.Equal("Recipient.VatId", FieldPath.Party("Recipient", "VatId").ToString());
        Assert.Equal("LineItems[2].NetAmount", FieldPath.LineItem(2, "NetAmount").ToString());
        Assert.Equal("TaxBreakdown[1].Rate", FieldPath.TaxLine(1, "Rate").ToString());
        Assert.Equal("LineItems", FieldPath.LineItems.ToString());
        Assert.Equal("TaxBreakdown", FieldPath.TaxBreakdown.ToString());
        Assert.Equal("TaxRate", FieldPath.TaxRate.ToString());

        var line = FieldPath.LineItem(2, "NetAmount");
        Assert.Equal("LineItems", line.Section);
        Assert.Equal(2, line.Index);
        Assert.Equal("NetAmount", line.Field);
        Assert.True(line.IsLineItem);
        Assert.False(line.IsTaxLine);
        Assert.False(line.IsParty);

        var party = FieldPath.Supplier("Address");
        Assert.Equal("Supplier", party.Section);
        Assert.Null(party.Index);
        Assert.Equal("Address", party.Field);
        Assert.True(party.IsParty);

        Assert.True(FieldPath.TaxLine(3, "Tax").IsTaxLine);
        Assert.False(FieldPath.LineItems.IsLineItem);
        Assert.False(FieldPath.TaxBreakdown.IsTaxLine);
        Assert.Null(FieldPath.Value("GrossTotal").Field);
    }

    [Fact]
    public void FactoriesRejectUnknownNamesAndIndexZero()
    {
        Assert.Throws<ArgumentException>(() => FieldPath.Value("Total"));
        Assert.Throws<ArgumentException>(() => FieldPath.Value("LineItems"));
        Assert.Throws<ArgumentException>(() => FieldPath.Party("Buyer", "Name"));
        Assert.Throws<ArgumentException>(() => FieldPath.Supplier("Phone"));
        Assert.Throws<ArgumentException>(() => FieldPath.LineItem(1, "Rate"));
        Assert.Throws<ArgumentException>(() => FieldPath.TaxLine(1, "NetAmount"));
        Assert.Throws<ArgumentOutOfRangeException>(() => FieldPath.LineItem(0, "Description"));
        Assert.Throws<ArgumentOutOfRangeException>(() => FieldPath.TaxLine(-1, "Tax"));
    }

    public static TheoryData<string> Malformed => new()
    {
        "",
        "LineItems[0].NetAmount",
        "TaxBreakdown[0].Rate",
        "LineItems[01].NetAmount",
        "LineItems[-1].NetAmount",
        "LineItems[+1].NetAmount",
        "LineItems[].NetAmount",
        "LineItems[x].NetAmount",
        "LineItems[1.NetAmount",
        "LineItems1].NetAmount",
        "LineItems[1]NetAmount",
        "LineItems[1].",
        "LineItems[1]",
        "LineItems[1].Rate",
        "TaxBreakdown[1].NetAmount",
        "LineItems[99999999999].NetAmount",
        "Items[1].NetAmount",
        "Supplier",
        "Supplier.",
        "Supplier.Phone",
        "Buyer.Name",
        "Supplier.Name.Extra",
        "Total",
        "number",
        " Number",
        "Number ",
        "LineItems[ 1].NetAmount",
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void MalformedStringsAreRejectedWithoutThrowing(string text)
    {
        Assert.False(FieldPath.TryParse(text, out var path));
        Assert.Null(path);
        Assert.Throws<FormatException>(() => FieldPath.Parse(text));
    }

    [Fact]
    public void NullIsRejected()
    {
        Assert.False(FieldPath.TryParse(null, out var path));
        Assert.Null(path);
    }

    [Fact]
    public async Task TheWalkOfTheSampleYieldsTheSamePathsAsBefore()
    {
        var invoice = await Extract(SampleInvoice.Answer().ToJsonString(), SampleInvoice.Lines);

        AssertWalk(
        [
            "Number", "IssueDate",
            "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
            "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
            "Currency", "TaxExemptionNote",
            "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].Unit",
            "LineItems[1].UnitPrice", "LineItems[1].NetAmount", "LineItems[1].TaxRate",
            "LineItems[2].Description", "LineItems[2].Quantity", "LineItems[2].Unit",
            "LineItems[2].UnitPrice", "LineItems[2].NetAmount", "LineItems[2].TaxRate",
            "TaxBreakdown[1].Rate", "TaxBreakdown[1].Net", "TaxBreakdown[1].Tax",
            "NetTotal", "TaxTotal", "GrossTotal",
        ], invoice);
    }

    [Fact]
    public async Task TheWalkOfTheExemptInvoiceYieldsTheSamePathsAsBefore()
    {
        var invoice = await Extract(ExemptInvoice.Answer().ToJsonString(), ExemptInvoice.Lines);

        AssertWalk(
        [
            "Number", "IssueDate",
            "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
            "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
            "Currency", "TaxExemptionNote",
            "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].Unit",
            "LineItems[1].UnitPrice", "LineItems[1].NetAmount", "LineItems[1].TaxRate",
            "NetTotal", "TaxTotal", "GrossTotal",
        ], invoice);
    }

    [Fact]
    public void TheWalkOfTheUnplacedInvoiceYieldsTheSamePathsAsBefore()
    {
        AssertWalk(
        [
            "Number", "IssueDate",
            "Supplier.Name", "Supplier.Address", "Supplier.VatId", "Supplier.Iban",
            "Recipient.Name", "Recipient.Address", "Recipient.VatId", "Recipient.Iban",
            "Currency", "TaxExemptionNote",
            "LineItems[1].Description", "LineItems[1].Quantity", "LineItems[1].Unit",
            "LineItems[1].UnitPrice", "LineItems[1].NetAmount", "LineItems[1].TaxRate",
            "NetTotal", "TaxTotal", "GrossTotal",
        ], UnplacedInvoice.Invoice());
    }

    private static void AssertWalk(string[] expected, Invoice invoice)
    {
        var paths = InvoiceValues.Walk(invoice).Select(v => v.Path).ToList();

        Assert.Equal(expected, paths);
        Assert.All(paths, p => Assert.Equal(p, FieldPath.Parse(p).ToString()));
    }

    private static async Task<Invoice> Extract(string answer, IReadOnlyList<string> lines)
    {
        var proposal = await new InvoiceExtractor(new FakeModelClient(answer)).ExtractAsync(string.Join("\n", lines));
        return Assert.IsType<Invoice>(proposal.Invoice);
    }
}
