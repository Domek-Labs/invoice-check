using System.Globalization;
using InvoiceCheck.Domain;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the mandatory-fields rule. Only presence is checked, so every value is an obvious
// placeholder (e.g. "placeholder supplier VAT ID"), never a real name, address or identifier.
// Decision: docs/adr/0006-mandatory-fields-austrian-vat.md
public class MandatoryFieldsRuleTests
{
    private static readonly MandatoryFieldsRule Rule = new();

    private static Extracted<string?> S(string? value) => new(value, value);

    private static Extracted<decimal?> D(decimal? value) => new(value, value?.ToString(CultureInfo.InvariantCulture));

    private static LineItem Line(decimal quantity, string description, decimal rate) => new()
    {
        Quantity = D(quantity),
        Description = S(description),
        UnitPrice = D(1m),
        NetAmount = D(quantity),
        TaxRate = D(rate),
    };

    private static TaxLine Tax(decimal rate, decimal net, decimal tax) => new()
    {
        Rate = D(rate),
        Net = D(net),
        Tax = D(tax),
    };

    /// <summary>A full invoice with every mandatory field present, including the recipient VAT ID.</summary>
    private static Invoice Full(decimal? gross = 1200.00m) => new([Line(2m, "placeholder service A", 20m), Line(3m, "placeholder goods B", 20m)])
    {
        Number = S("INV-0001"),
        IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), "15.01.2026"),
        Supplier = new Party
        {
            Name = S("placeholder supplier"),
            Address = S("placeholder supplier address"),
            VatId = S("placeholder supplier VAT ID"),
        },
        Recipient = new Party
        {
            Name = S("placeholder recipient"),
            Address = S("placeholder recipient address"),
            VatId = S("placeholder recipient VAT ID"),
        },
        Currency = S("EUR"),
        TaxBreakdown = [Tax(20m, 1000.00m, 200.00m)],
        GrossTotal = D(gross),
    };

    /// <summary>A small invoice: no recipient, no VAT IDs, no number, no tax breakdown.</summary>
    private static Invoice Small(decimal gross = 120.00m) => new([Line(1m, "placeholder service", 20m)])
    {
        IssueDate = new Extracted<DateOnly?>(new DateOnly(2026, 1, 15), "15.01.2026"),
        Supplier = new Party
        {
            Name = S("placeholder supplier"),
            Address = S("placeholder supplier address"),
        },
        Currency = S("EUR"),
        GrossTotal = D(gross),
    };

    private static RuleResult Check(Invoice invoice) => Rule.Check(invoice, string.Empty);

    private static Invoice WithLine(Invoice invoice, int index, Func<LineItem, LineItem> change)
    {
        var lines = invoice.LineItems.ToArray();
        lines[index] = change(lines[index]);
        return invoice with { LineItems = lines };
    }

    private static Invoice WithTaxLine(Invoice invoice, int index, Func<TaxLine, TaxLine> change)
    {
        var lines = invoice.TaxBreakdown.ToArray();
        lines[index] = change(lines[index]);
        return invoice with { TaxBreakdown = lines };
    }

    /// <summary>Removes the field at <paramref name="path"/> from the invoice.</summary>
    private static Invoice Remove(Invoice invoice, string path) => path switch
    {
        "Supplier.Name" => invoice with { Supplier = invoice.Supplier with { Name = Extracted<string?>.Missing } },
        "Supplier.Address" => invoice with { Supplier = invoice.Supplier with { Address = Extracted<string?>.Missing } },
        "Supplier.VatId" => invoice with { Supplier = invoice.Supplier with { VatId = Extracted<string?>.Missing } },
        "Recipient.Name" => invoice with { Recipient = invoice.Recipient with { Name = Extracted<string?>.Missing } },
        "Recipient.Address" => invoice with { Recipient = invoice.Recipient with { Address = Extracted<string?>.Missing } },
        "Recipient.VatId" => invoice with { Recipient = invoice.Recipient with { VatId = Extracted<string?>.Missing } },
        "IssueDate" => invoice with { IssueDate = Extracted<DateOnly?>.Missing },
        "Number" => invoice with { Number = Extracted<string?>.Missing },
        // A line without quantity but with description and net amount is accepted (ADR 0006,
        // amendment of 2026-12-01), so removing the quantity removes the net amount as well.
        "LineItems[1].Quantity" => WithLine(invoice, 0, l => l with { Quantity = Extracted<decimal?>.Missing, NetAmount = Extracted<decimal?>.Missing }),
        "LineItems[1].Description" => WithLine(invoice, 0, l => l with { Description = Extracted<string?>.Missing }),
        "LineItems[2].Quantity" => WithLine(invoice, 1, l => l with { Quantity = Extracted<decimal?>.Missing, NetAmount = Extracted<decimal?>.Missing }),
        "LineItems[2].Description" => WithLine(invoice, 1, l => l with { Description = Extracted<string?>.Missing }),
        "TaxBreakdown[1].Net" => WithTaxLine(invoice, 0, t => t with { Net = Extracted<decimal?>.Missing }),
        "TaxBreakdown[1].Rate" => WithTaxLine(invoice, 0, t => t with { Rate = Extracted<decimal?>.Missing }),
        "TaxBreakdown[1].Tax" => WithTaxLine(invoice, 0, t => t with { Tax = Extracted<decimal?>.Missing }),
        _ => throw new ArgumentOutOfRangeException(nameof(path), path, "unknown field path"),
    };

    // ---- id and contract -----------------------------------------------------------------

    [Fact]
    public void IdEqualsItsConstant()
    {
        Assert.Equal(RuleIds.MandatoryFields, Rule.Id);
        Assert.Equal("mandatory-fields", RuleIds.MandatoryFields);
        Assert.False(string.IsNullOrWhiteSpace(Rule.Description));
    }

    [Fact]
    public void ThresholdsAreTheStatutoryAmounts()
    {
        Assert.Equal(400.00m, MandatoryFieldsRule.SmallInvoiceLimit);
        Assert.Equal(10_000.00m, MandatoryFieldsRule.RecipientVatIdLimit);
    }

    [Fact]
    public void ResultCarriesTheRuleId()
    {
        Assert.Equal(RuleIds.MandatoryFields, Check(new Invoice([])).RuleId);
        Assert.Equal(RuleIds.MandatoryFields, Check(Full()).RuleId);
    }

    // ---- full invoice --------------------------------------------------------------------

    [Fact]
    public void CompleteFullInvoicePasses()
    {
        var result = Check(Full());

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.StartsWith("full invoice", result.Reason, StringComparison.Ordinal);
        Assert.Null(result.Field);
        Assert.Empty(result.Fields);
    }

    // Every mandatory field of a full invoice above EUR 10,000, in table order.
    public static TheoryData<string> FullInvoiceFields =>
    [
        "Supplier.Name",
        "Supplier.Address",
        "Recipient.Name",
        "Recipient.Address",
        "Supplier.VatId",
        "Recipient.VatId",
        "IssueDate",
        "Number",
        "LineItems[1].Quantity",
        "LineItems[1].Description",
        "LineItems[2].Quantity",
        "LineItems[2].Description",
        "TaxBreakdown[1].Net",
        "TaxBreakdown[1].Rate",
        "TaxBreakdown[1].Tax",
    ];

    [Theory]
    [MemberData(nameof(FullInvoiceFields))]
    public void RemovingAnyMandatoryFieldFailsNamingIt(string path)
    {
        var complete = Full(12_000.00m);
        Assert.Equal(RuleStatus.Pass, Check(complete).Status);

        var result = Check(Remove(complete, path));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(path, result.Field);
        Assert.Equal($"full invoice (gross total 12000.00; recipient VAT ID required): missing: {path}.", result.Reason);
    }

    [Fact]
    public void ThreeMissingFieldsAreListedInTableOrderAndTheFirstIsTheField()
    {
        var invoice = Remove(Remove(Remove(Full(), "TaxBreakdown[1].Tax"), "LineItems[2].Quantity"), "Supplier.VatId");

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.VatId", result.Field);
        Assert.Equal(["Supplier.VatId", "LineItems[2].Quantity", "TaxBreakdown[1].Tax"], result.Fields);
        Assert.Equal("full invoice (gross total 1200.00): missing: Supplier.VatId, LineItems[2].Quantity, TaxBreakdown[1].Tax.", result.Reason);
    }

    [Fact]
    public void WhitespaceOnlySupplierNameCountsAsMissing()
    {
        var invoice = Full() with { Supplier = Full().Supplier with { Name = S(" \t ") } };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.Name", result.Field);
    }

    [Fact]
    public void EmptyStringCountsAsMissing()
    {
        var result = Check(Full() with { Number = S(string.Empty) });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Number", result.Field);
    }

    [Fact]
    public void EmptyLineItemsListCountsAsMissing()
    {
        var result = Check(Full() with { LineItems = [] });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("LineItems", result.Field);
        Assert.EndsWith("missing: LineItems.", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyTaxBreakdownCountsAsMissing()
    {
        var result = Check(Full() with { TaxBreakdown = [] });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("TaxBreakdown", result.Field);
        Assert.EndsWith("missing: TaxBreakdown.", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyInvoiceListsEveryFullInvoiceRequirement()
    {
        var result = Check(new Invoice([]));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(
            "full invoice (gross total missing, checked as full invoice; currency missing, treated as EUR): missing: "
            + "Supplier.Name, Supplier.Address, Recipient.Name, Recipient.Address, Supplier.VatId, IssueDate, Number, LineItems, TaxBreakdown.",
            result.Reason);
        Assert.Equal("Supplier.Name", result.Field);
        Assert.Equal(
            ["Supplier.Name", "Supplier.Address", "Recipient.Name", "Recipient.Address", "Supplier.VatId", "IssueDate", "Number", "LineItems", "TaxBreakdown"],
            result.Fields);
    }

    // ---- gross total missing -------------------------------------------------------------

    [Fact]
    public void MissingGrossTotalIsCheckedAsFullInvoiceWithoutRecipientVatId()
    {
        var invoice = Full(gross: null) with { Recipient = Full().Recipient with { VatId = Extracted<string?>.Missing } };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.StartsWith("full invoice (gross total missing, checked as full invoice)", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingGrossTotalRequiresTheFullList()
    {
        var invoice = Small() with { GrossTotal = Extracted<decimal?>.Missing };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("gross total missing, checked as full invoice", result.Reason, StringComparison.Ordinal);
        Assert.Equal("Recipient.Name", result.Field);
    }

    // ---- small invoice -------------------------------------------------------------------

    [Fact]
    public void SmallInvoicePassesWithoutRecipientAndVatIds()
    {
        var result = Check(Small());

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("small invoice (gross total 120.00): all mandatory fields present.", result.Reason);
        Assert.Null(result.Field);
    }

    [Fact]
    public void SmallInvoiceTaxRateFromTaxBreakdownIsEnough()
    {
        var invoice = WithLine(Small(), 0, l => l with { TaxRate = Extracted<decimal?>.Missing }) with
        {
            TaxBreakdown = [new TaxLine { Rate = D(10m) }],
        };

        Assert.Equal(RuleStatus.Pass, Check(invoice).Status);
    }

    [Fact]
    public void SmallInvoiceWithoutAnyTaxRateFails()
    {
        var invoice = WithLine(Small(), 0, l => l with { TaxRate = Extracted<decimal?>.Missing });

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(MandatoryFieldsRule.TaxRateField, result.Field);
        Assert.Equal([MandatoryFieldsRule.TaxRateField], result.Fields);
        Assert.Equal("small invoice (gross total 120.00): missing: TaxRate.", result.Reason);
    }

    // Every mandatory field of a small invoice that can be removed while it stays small.
    public static TheoryData<string> SmallInvoiceFields => ["Supplier.Name", "Supplier.Address", "IssueDate", "LineItems[1].Quantity", "LineItems[1].Description"];

    [Theory]
    [MemberData(nameof(SmallInvoiceFields))]
    public void RemovingAnySmallInvoiceFieldFailsNamingIt(string path)
    {
        var result = Check(Remove(Small(), path));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(path, result.Field);
        Assert.Equal($"small invoice (gross total 120.00): missing: {path}.", result.Reason);
    }

    [Fact]
    public void SmallInvoiceWithEmptyLineItemsFails()
    {
        var result = Check(Small() with { LineItems = [] });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("LineItems", result.Field);
        Assert.Equal("small invoice (gross total 120.00): missing: LineItems, TaxRate.", result.Reason);
    }

    // ---- line without a printed quantity --------------------------------------------------

    private static LineItem WithoutQuantity(LineItem line) => line with { Quantity = Extracted<decimal?>.Missing };

    [Fact]
    public void FullInvoiceLineWithDescriptionAndNetAmountButNoQuantityPassesWithANote()
    {
        var result = Check(WithLine(Full(), 0, WithoutQuantity));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(
            "full invoice (gross total 1200.00; quantity not printed on line 1, accepted as a service with description and amount): all mandatory fields present.",
            result.Reason);
        Assert.Null(result.Field);
        Assert.Empty(result.Fields);
    }

    [Fact]
    public void SmallInvoiceLineWithDescriptionAndNetAmountButNoQuantityPassesWithANote()
    {
        var result = Check(WithLine(Small(), 0, WithoutQuantity));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(
            "small invoice (gross total 120.00; quantity not printed on line 1, accepted as a service with description and amount): all mandatory fields present.",
            result.Reason);
    }

    [Fact]
    public void LineWithDescriptionButNoQuantityAndNoNetAmountFails()
    {
        var invoice = WithLine(Full(), 0, l => WithoutQuantity(l) with { NetAmount = Extracted<decimal?>.Missing });

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("LineItems[1].Quantity", result.Fields);
        Assert.Equal("full invoice (gross total 1200.00): missing: LineItems[1].Quantity.", result.Reason);
    }

    [Fact]
    public void LineWithQuantityAndNetAmountButNoDescriptionFails()
    {
        var invoice = WithLine(Full(), 0, l => l with { Description = Extracted<string?>.Missing });

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["LineItems[1].Description"], result.Fields);
    }

    [Fact]
    public void LineWithoutQuantityAndWithWhitespaceDescriptionIsNotAccepted()
    {
        var invoice = WithLine(Full(), 0, l => WithoutQuantity(l) with { Description = S("  ") });

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["LineItems[1].Quantity", "LineItems[1].Description"], result.Fields);
        Assert.DoesNotContain("quantity not printed", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void AcceptedLineStillShowsItsNoteWhenAnotherFieldIsMissing()
    {
        var invoice = Remove(WithLine(Full(), 1, WithoutQuantity), "Number");

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(["Number"], result.Fields);
        Assert.Equal(
            "full invoice (gross total 1200.00; quantity not printed on line 2, accepted as a service with description and amount): missing: Number.",
            result.Reason);
    }

    [Fact]
    public void EveryAcceptedLineGetsItsOwnNoteInLineOrderAfterTheOtherNotes()
    {
        var invoice = WithLine(WithLine(Full(12_000.00m), 0, WithoutQuantity), 1, WithoutQuantity) with { Currency = Extracted<string?>.Missing };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(
            "full invoice (gross total 12000.00; recipient VAT ID required; currency missing, treated as EUR; "
            + "quantity not printed on line 1, accepted as a service with description and amount; "
            + "quantity not printed on line 2, accepted as a service with description and amount): all mandatory fields present.",
            result.Reason);
    }

    // ---- tax exemption note (ADR 0006, amendment of 2026-12-01) ---------------------------

    private const string ExemptionNote = "This supply is exempt from VAT under § 6 UStG.";

    [Fact]
    public void FullInvoiceWithExemptionNoteAndNoTaxBreakdownPassesWithANote()
    {
        var invoice = Full() with { TaxBreakdown = [], TaxExemptionNote = S(ExemptionNote) };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(
            "full invoice (gross total 1200.00; tax exemption note instead of tax breakdown): all mandatory fields present.",
            result.Reason);
    }

    [Fact]
    public void FullInvoiceWithoutExemptionNoteAndNoTaxBreakdownStillMissesTheBreakdown()
    {
        var result = Check(Full() with { TaxBreakdown = [], TaxExemptionNote = Extracted<string?>.Missing });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("full invoice (gross total 1200.00): missing: TaxBreakdown.", result.Reason);
    }

    [Fact]
    public void WhitespaceExemptionNoteDoesNotReplaceTheBreakdown()
    {
        var result = Check(Full() with { TaxBreakdown = [], TaxExemptionNote = S("   ") });

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.EndsWith("missing: TaxBreakdown.", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(MandatoryFieldsRule.ExemptionNoteText, result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ExemptionNoteBesideANonEmptyBreakdownChangesNothing()
    {
        var withNote = Full() with { TaxExemptionNote = S(ExemptionNote) };
        var incomplete = WithTaxLine(withNote, 0, t => t with { Tax = Extracted<decimal?>.Missing });

        Assert.Equal(Check(Full()), Check(withNote));
        Assert.DoesNotContain(MandatoryFieldsRule.ExemptionNoteText, Check(withNote).Reason, StringComparison.Ordinal);
        var result = Check(incomplete);
        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("full invoice (gross total 1200.00): missing: TaxBreakdown[1].Tax.", result.Reason);
    }

    [Fact]
    public void ExemptFullInvoiceStillRequiresTheSupplierVatId()
    {
        var invoice = Full() with
        {
            TaxBreakdown = [],
            TaxExemptionNote = S(ExemptionNote),
            Supplier = Full().Supplier with { VatId = Extracted<string?>.Missing },
        };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal(
            "full invoice (gross total 1200.00; tax exemption note instead of tax breakdown): missing: Supplier.VatId.",
            result.Reason);
    }

    [Fact]
    public void SmallInvoiceWithExemptionNoteAndNoRateDoesNotMissTheTaxRate()
    {
        var invoice = WithLine(Small(), 0, l => l with { TaxRate = Extracted<decimal?>.Missing }) with { TaxExemptionNote = S(ExemptionNote) };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.DoesNotContain(MandatoryFieldsRule.TaxRateField, result.Fields);
        Assert.Equal("small invoice (gross total 120.00; tax exemption note instead of tax breakdown): all mandatory fields present.", result.Reason);
    }

    [Fact]
    public void SmallInvoiceWithExemptionNoteBesideATaxBreakdownWithoutRateStillMissesTheTaxRate()
    {
        var invoice = WithLine(Small(), 0, l => l with { TaxRate = Extracted<decimal?>.Missing }) with
        {
            TaxExemptionNote = S(ExemptionNote),
            TaxBreakdown = [new TaxLine { Net = D(100.00m), Tax = D(20.00m) }],
        };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("small invoice (gross total 120.00): missing: TaxRate.", result.Reason);
    }

    // ---- thresholds ----------------------------------------------------------------------

    [Fact]
    public void Gross400IsSmallAnd400Point01IsFull()
    {
        var at = Check(Small(400.00m));
        var above = Check(Small(400.01m));

        Assert.Equal(RuleStatus.Pass, at.Status);
        Assert.StartsWith("small invoice (gross total 400.00)", at.Reason, StringComparison.Ordinal);

        Assert.Equal(RuleStatus.Fail, above.Status);
        Assert.StartsWith("full invoice (gross total 400.01)", above.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Gross10000DoesNotRequireRecipientVatId()
    {
        var invoice = Full(10_000.00m) with { Recipient = Full().Recipient with { VatId = Extracted<string?>.Missing } };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("full invoice (gross total 10000.00): all mandatory fields present.", result.Reason);
    }

    [Fact]
    public void Gross10000Point01RequiresRecipientVatId()
    {
        var invoice = Full(10_000.01m) with { Recipient = Full().Recipient with { VatId = Extracted<string?>.Missing } };

        var result = Check(invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Recipient.VatId", result.Field);
        Assert.Equal("full invoice (gross total 10000.01; recipient VAT ID required): missing: Recipient.VatId.", result.Reason);
    }

    [Fact]
    public void Gross10000Point01WithRecipientVatIdPasses()
    {
        Assert.Equal(RuleStatus.Pass, Check(Full(10_000.01m)).Status);
    }

    // ---- currency ------------------------------------------------------------------------

    [Fact]
    public void UsdIsNotApplicableAndNamesTheCurrency()
    {
        var result = Check(Full() with { Currency = S("USD") });

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Thresholds are in EUR; currency USD not checked.", result.Reason);
        Assert.Null(result.Field);
    }

    [Fact]
    public void CurrencyIsCheckedBeforeTheFieldLists()
    {
        var result = Check(new Invoice([]) { Currency = S("CHF") });

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("CHF", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("€")]
    [InlineData("eur")]
    [InlineData(" EUR ")]
    [InlineData("Euro")]
    [InlineData("euros")]
    [InlineData(" EURO ")]
    public void EuroSpellingsAreTreatedAsEur(string currency)
    {
        var result = Check(Full() with { Currency = S(currency) });

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.DoesNotContain("currency", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void EuroNameAppliesTheEurThresholds()
    {
        var small = Check(Small() with { Currency = S("Euro"), IssueDate = Extracted<DateOnly?>.Missing });
        var full = Check(Remove(Full(10_000.01m), "Recipient.VatId") with { Currency = S("Euro") });

        Assert.Equal("small invoice (gross total 120.00): missing: IssueDate.", small.Reason);
        Assert.Equal(RuleStatus.Fail, full.Status);
        Assert.Equal(["Recipient.VatId"], full.Fields);
    }

    [Theory]
    [InlineData("Eurozone")]
    [InlineData("Swiss francs")]
    [InlineData("Dollar")]
    public void OtherNamesAreNotApplicable(string currency)
    {
        var result = Check(Full() with { Currency = S(currency) });

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal($"Thresholds are in EUR; currency {currency} not checked.", result.Reason);
    }

    [Fact]
    public void MissingCurrencyIsTreatedAsEurAndTheReasonSaysSo()
    {
        var pass = Check(Full() with { Currency = Extracted<string?>.Missing });
        var fail = Check(Small() with { Currency = Extracted<string?>.Missing, IssueDate = Extracted<DateOnly?>.Missing });

        Assert.Equal(RuleStatus.Pass, pass.Status);
        Assert.Equal("full invoice (gross total 1200.00; currency missing, treated as EUR): all mandatory fields present.", pass.Reason);
        Assert.Equal(RuleStatus.Fail, fail.Status);
        Assert.Equal("small invoice (gross total 120.00; currency missing, treated as EUR): missing: IssueDate.", fail.Reason);
    }

    // ---- culture -------------------------------------------------------------------------

    [Fact]
    public void ReasonDoesNotDependOnTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-AT");
            var result = Check(Full(10_000.01m));

            Assert.Equal("full invoice (gross total 10000.01; recipient VAT ID required): all mandatory fields present.", result.Reason);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
