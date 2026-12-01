using InvoiceCheck.Application;

namespace InvoiceCheck.Tests.Application;

/// <summary>
/// The section of a value path, outside the UI: the same titles as before the move, the tax
/// exemption note under totals, and every other string under "Other values" without throwing.
/// Decision: docs/adr/0019-typed-field-path.md
/// </summary>
public class ValueSectionsTests
{
    [Theory]
    [InlineData("Supplier.Name", "Parties")]
    [InlineData("Recipient.Iban", "Parties")]
    [InlineData("Number", "Header")]
    [InlineData("IssueDate", "Header")]
    [InlineData("Currency", "Header")]
    [InlineData("LineItems[1].Description", "Line items")]
    [InlineData("LineItems[3].TaxRate", "Line items")]
    [InlineData("TaxExemptionNote", "Totals")]
    [InlineData("TaxBreakdown[1].Rate", "Totals")]
    [InlineData("NetTotal", "Totals")]
    [InlineData("TaxTotal", "Totals")]
    [InlineData("GrossTotal", "Totals")]
    [InlineData("LineItems", "Other values")]
    [InlineData("TaxBreakdown", "Other values")]
    [InlineData("TaxRate", "Other values")]
    [InlineData("", "Other values")]
    [InlineData("Unknown", "Other values")]
    [InlineData("LineItems[0].NetAmount", "Other values")]
    [InlineData("LineItems[1", "Other values")]
    public void EveryPathHasItsSection(string path, string title) =>
        Assert.Equal(title, ValueSections.TitleOf(path));

    [Fact]
    public void TheTitlesAreInPageOrder() =>
        Assert.Equal(["Parties", "Header", "Line items", "Totals", "Other values"], ValueSections.Titles);
}
