using InvoiceCheck.Domain;

namespace InvoiceCheck.Tests.Domain;

public class InvoiceTests
{
    [Fact]
    public void InvoiceWithOnlyEmptyLineItemsHasEveryOptionalFieldMissing()
    {
        var invoice = new Invoice([]);

        Assert.Empty(invoice.LineItems);
        Assert.Empty(invoice.TaxBreakdown);
        Assert.False(invoice.Number.HasValue);
        Assert.Null(invoice.Number.Value);
        Assert.Null(invoice.IssueDate.Value);
        Assert.Null(invoice.Currency.Value);
        Assert.Null(invoice.NetTotal.Value);
        Assert.Null(invoice.TaxTotal.Value);
        Assert.Null(invoice.GrossTotal.Value);
        Assert.Same(Party.Empty, invoice.Supplier);
        Assert.Same(Party.Empty, invoice.Recipient);
        Assert.Null(invoice.Supplier.Name.Value);
        Assert.Null(invoice.Supplier.Address.Value);
        Assert.Null(invoice.Supplier.VatId.Value);
        Assert.Null(invoice.Supplier.Iban.Value);
    }

    [Fact]
    public void InvoiceCarriesAllFieldsWhenSet()
    {
        var line = new LineItem
        {
            Description = new("Sample consulting hour", "Sample consulting hour"),
            Quantity = new(2m, "2"),
            UnitPrice = new(50.00m, "50,00"),
            NetAmount = new(100.00m, "100,00"),
            TaxRate = new(20m, "20 %"),
        };
        var invoice = new Invoice([line])
        {
            Number = new("TEST-0001", "Invoice no. TEST-0001"),
            IssueDate = new(new DateOnly(2026, 1, 15), "15.01.2026"),
            Supplier = new Party { Name = new("Example Supplier Ltd", "Example Supplier Ltd") },
            Recipient = new Party { Name = new("Example Recipient", "Example Recipient") },
            Currency = new("EUR", "EUR"),
            TaxBreakdown = [new TaxLine { Rate = new(20m, "20 %"), Net = new(100.00m, "100,00"), Tax = new(20.00m, "20,00") }],
            NetTotal = new(100.00m, "100,00"),
            TaxTotal = new(20.00m, "20,00"),
            GrossTotal = new(120.00m, "120,00"),
        };

        Assert.Same(line, Assert.Single(invoice.LineItems));
        Assert.Equal("TEST-0001", invoice.Number.Value);
        Assert.Equal(new DateOnly(2026, 1, 15), invoice.IssueDate.Value);
        Assert.Equal("Example Supplier Ltd", invoice.Supplier.Name.Value);
        Assert.Null(invoice.Supplier.Iban.Value);
        Assert.Equal(20m, Assert.Single(invoice.TaxBreakdown).Rate.Value);
        Assert.Equal(120.00m, invoice.GrossTotal.Value);
        Assert.Equal("120,00", invoice.GrossTotal.SourceQuote);
    }

    [Fact]
    public void LineItemAndTaxLineDefaultToMissing()
    {
        var line = new LineItem();
        var tax = new TaxLine();

        Assert.Null(line.Description.Value);
        Assert.Null(line.Quantity.Value);
        Assert.Null(line.UnitPrice.Value);
        Assert.Null(line.NetAmount.Value);
        Assert.Null(line.TaxRate.Value);
        Assert.Null(tax.Rate.Value);
        Assert.Null(tax.Net.Value);
        Assert.Null(tax.Tax.Value);
    }

    [Fact]
    public void MoneyAndRatesAreDecimalAndDateIsDateOnly()
    {
        Assert.Equal(typeof(decimal?), typeof(Invoice).GetProperty(nameof(Invoice.GrossTotal))!.PropertyType.GetProperty("Value")!.PropertyType);
        Assert.Equal(typeof(decimal?), typeof(LineItem).GetProperty(nameof(LineItem.TaxRate))!.PropertyType.GetProperty("Value")!.PropertyType);
        Assert.Equal(typeof(DateOnly?), typeof(Invoice).GetProperty(nameof(Invoice.IssueDate))!.PropertyType.GetProperty("Value")!.PropertyType);
    }
}
