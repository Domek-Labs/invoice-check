using System.Globalization;
using System.Reflection;
using InvoiceCheck.Domain;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;
using Microsoft.Extensions.Logging.Abstractions;

namespace InvoiceCheck.Tests.Validation;

// Tests for the five arithmetic rules. All invoices are synthetic.
// Decision: docs/adr/0004-arithmetic-rules.md
public class ArithmeticRuleTests
{
    private static Extracted<decimal?> V(decimal value) => new(value, null);

    private static decimal D(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    private static LineItem Line(decimal? quantity, decimal? unitPrice, decimal? netAmount) => new()
    {
        Quantity = quantity is null ? Extracted<decimal?>.Missing : V(quantity.Value),
        UnitPrice = unitPrice is null ? Extracted<decimal?>.Missing : V(unitPrice.Value),
        NetAmount = netAmount is null ? Extracted<decimal?>.Missing : V(netAmount.Value),
    };

    private static TaxLine TaxLine(decimal? net, decimal? rate, decimal? tax) => new()
    {
        Net = net is null ? Extracted<decimal?>.Missing : V(net.Value),
        Rate = rate is null ? Extracted<decimal?>.Missing : V(rate.Value),
        Tax = tax is null ? Extracted<decimal?>.Missing : V(tax.Value),
    };

    private static Invoice Totals(decimal? net, decimal? tax, decimal? gross, params LineItem[] lines) => new(lines)
    {
        NetTotal = net is null ? Extracted<decimal?>.Missing : V(net.Value),
        TaxTotal = tax is null ? Extracted<decimal?>.Missing : V(tax.Value),
        GrossTotal = gross is null ? Extracted<decimal?>.Missing : V(gross.Value),
    };

    private static Invoice WithTaxLines(decimal? taxTotal, params TaxLine[] taxLines) => new([])
    {
        TaxBreakdown = taxLines,
        TaxTotal = taxTotal is null ? Extracted<decimal?>.Missing : V(taxTotal.Value),
    };

    private static RuleResult Run(IValidationRule rule, Invoice invoice) => rule.Check(invoice, string.Empty);

    // ---- rule ids ------------------------------------------------------------------------

    [Fact]
    public void EachRuleIdEqualsItsConstant()
    {
        Assert.Equal(RuleIds.LineItemAmount, new LineItemAmountRule().Id);
        Assert.Equal(RuleIds.TaxPerRate, new TaxPerRateRule().Id);
        Assert.Equal(RuleIds.NetTotal, new NetTotalRule().Id);
        Assert.Equal(RuleIds.TaxTotal, new TaxTotalRule().Id);
        Assert.Equal(RuleIds.GrossTotal, new GrossTotalRule().Id);
    }

    [Fact]
    public void RuleIdsHoldExactlyTheFixedIds()
    {
        var values = typeof(RuleIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();

        // The arithmetic ids (ADR 0004), the identifier ids (ADR 0005), the mandatory-fields id (ADR 0006)
        // and the source-quote id (ADR 0007).
        Assert.Equal(["gross-total", "iban", "line-item-amount", "mandatory-fields", "net-total", "source-quote", "tax-per-rate", "tax-total", "vat-id"], values);
    }

    [Fact]
    public void ResultsCarryTheRuleIdInEveryStatus()
    {
        IValidationRule[] rules = [new LineItemAmountRule(), new TaxPerRateRule(), new NetTotalRule(), new TaxTotalRule(), new GrossTotalRule()];
        var set = new RuleSet(rules, NullLogger<RuleSet>.Instance);

        var results = set.Run(new Invoice([]), string.Empty);

        Assert.Equal(5, results.Count);
        Assert.All(results, r => Assert.Equal(RuleStatus.NotApplicable, r.Status));
        Assert.Equal(rules.Select(r => r.Id).Order(StringComparer.Ordinal), results.Select(r => r.RuleId));
    }

    // ---- decimal only --------------------------------------------------------------------

    [Fact]
    public void DomainRecordsUseDecimalForEveryNumberNeverDouble()
    {
        var domainTypes = typeof(Invoice).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(Invoice).Namespace && t.IsPublic && !t.IsGenericTypeDefinition)
            .ToArray();
        Assert.Contains(typeof(LineItem), domainTypes);

        var numeric = new List<string>();
        foreach (var type in domainTypes)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var valueType = property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() == typeof(Extracted<>)
                    ? property.PropertyType.GetGenericArguments()[0]
                    : property.PropertyType;
                var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;

                Assert.False(
                    underlying == typeof(double) || underlying == typeof(float) || underlying == typeof(Half),
                    $"{type.Name}.{property.Name} is a binary floating-point type.");
                if (underlying == typeof(decimal))
                {
                    numeric.Add($"{type.Name}.{property.Name}");
                }
            }
        }

        string[] money =
        [
            "Invoice.NetTotal", "Invoice.TaxTotal", "Invoice.GrossTotal",
            "LineItem.Quantity", "LineItem.UnitPrice", "LineItem.NetAmount", "LineItem.TaxRate",
            "TaxLine.Rate", "TaxLine.Net", "TaxLine.Tax",
        ];
        Assert.All(money, m => Assert.Contains(m, numeric));
    }

    // ---- line-item-amount ----------------------------------------------------------------

    [Fact]
    public void LineItemAmountPassesWhenEveryLineMatches()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(2m, 60.00m, 120.00m), Line(3m, 0.50m, 1.50m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(RuleIds.LineItemAmount, result.RuleId);
        Assert.Equal("2 lines checked.", result.Reason);
    }

    [Fact]
    public void LineItemAmountFailsAndStatesExpectedAndFound()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(2m, 60.00m, 121.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("line 1: expected 120.00, found 121.00", result.Reason, StringComparison.Ordinal);
        Assert.Equal("LineItems[1].NetAmount", result.Field);
    }

    [Fact]
    public void LineItemAmountWithTwoFailingLinesOutOfThreeReturnsOneFailNamingBoth()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null,
            Line(1m, 10.00m, 11.00m),
            Line(2m, 5.00m, 10.00m),
            Line(4m, 2.50m, 12.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("line 1: expected 10.00, found 11.00", result.Reason, StringComparison.Ordinal);
        Assert.Contains("line 3: expected 10.00, found 12.00", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("line 2:", result.Reason, StringComparison.Ordinal);
        Assert.StartsWith("2 of 3 lines checked wrong.", result.Reason, StringComparison.Ordinal);
        Assert.Equal("LineItems[1].NetAmount", result.Field);
        Assert.Equal(["LineItems[1].NetAmount", "LineItems[3].NetAmount"], result.Fields);
    }

    [Fact]
    public void LineItemAmountFieldNamesTheFirstFailingLineOneBased()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(1m, 10.00m, 10.00m), Line(1m, 10.00m, 10.50m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("LineItems[2].NetAmount", result.Field);
    }

    [Fact]
    public void LineItemAmountIsNotApplicableWhenEveryLineMissesQuantity()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(null, 10.00m, 10.00m), Line(null, 5.00m, 5.00m)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("quantity missing (line 1)", result.Reason, StringComparison.Ordinal);
        Assert.Contains("quantity missing (line 2)", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void LineItemAmountIsNotApplicableWithoutLineItems()
    {
        var result = Run(new LineItemAmountRule(), new Invoice([]));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("No lines.", result.Reason);
    }

    [Fact]
    public void LineItemAmountSkipsLinesMissingAnInputAndCountsThemInAPass()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null,
            Line(1m, 10.00m, 10.00m),
            Line(2m, 5.00m, 10.00m),
            Line(null, 3.00m, 3.00m),
            Line(1m, 1.00m, 1.00m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("3 lines checked, 1 skipped: quantity missing (line 3).", result.Reason);
    }

    [Theory]
    [InlineData("100.01", RuleStatus.Pass)]
    [InlineData("99.99", RuleStatus.Pass)]
    [InlineData("100.02", RuleStatus.Fail)]
    [InlineData("99.98", RuleStatus.Fail)]
    public void LineItemAmountToleratesOneCentButNotTwo(string found, RuleStatus expected)
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(1m, 100.00m, D(found))));

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public void LineItemAmountRoundsTheComputedValueAwayFromZero()
    {
        // 3 × 3.335 = 10.005 → 10.01; found 10.02 is within one cent of the rounded value.
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, Line(3m, 3.335m, 10.02m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
    }

    // ---- tax-per-rate --------------------------------------------------------------------

    // Percentage lines (ADR 0004, amendment of 2026-12-01, unit).

    private static LineItem WithUnit(LineItem line, string? unit) =>
        line with { Unit = unit is null ? Extracted<string?>.Missing : new Extracted<string?>(unit, null) };

    [Fact]
    public void APercentLineIsCheckedAsQuantityPercentOfTheUnitPrice()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(25m, 12.00m, 3.00m), "%")));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("1 line checked.", result.Reason);
    }

    [Fact]
    public void AWrongPercentLineFailsNamingItAsPercent()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null,
            Line(1m, 10.00m, 10.00m),
            WithUnit(Line(25m, 12.00m, 3.10m), "%")));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("1 of 2 lines checked wrong. line 2 (percent): expected 3.00, found 3.10", result.Reason);
        Assert.Equal("LineItems[2].NetAmount", result.Field);
    }

    [Fact]
    public void APercentUnitIsComparedAfterTrimming()
    {
        var result = Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(25m, 12.00m, 3.00m), " % ")));

        Assert.Equal(RuleStatus.Pass, result.Status);
    }

    [Fact]
    public void AnHourUnitKeepsQuantityTimesUnitPrice()
    {
        Assert.Equal(RuleStatus.Pass, Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(2m, 50.00m, 100.00m), "h"))).Status);

        var result = Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(25m, 12.00m, 3.00m), "h")));
        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("1 of 1 line checked wrong. line 1: expected 300.00, found 3.00", result.Reason);
    }

    [Fact]
    public void AMissingUnitKeepsQuantityTimesUnitPrice()
    {
        Assert.Equal(RuleStatus.Pass, Run(new LineItemAmountRule(), Totals(null, null, null, Line(2m, 50.00m, 100.00m))).Status);

        var result = Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(25m, 12.00m, 3.00m), null)));
        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("line 1: expected 300.00, found 3.00", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("(percent)", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void APercentLineUsesTheSameRoundingTolerance()
    {
        // 7.5 % of 13.33 = 0.99975, rounded 1.00; 1.01 is within one cent, 1.02 is not.
        Assert.Equal(RuleStatus.Pass, Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(7.5m, 13.33m, 1.01m), "%"))).Status);
        Assert.Equal(RuleStatus.Fail, Run(new LineItemAmountRule(), Totals(null, null, null, WithUnit(Line(7.5m, 13.33m, 1.02m), "%"))).Status);
    }

    [Fact]
    public void TaxPerRatePassesForNet100Rate19Tax19()
    {
        var result = Run(new TaxPerRateRule(), WithTaxLines(null, TaxLine(100.00m, 19m, 19.00m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(RuleIds.TaxPerRate, result.RuleId);
        Assert.Equal("1 tax line checked.", result.Reason);
    }

    [Fact]
    public void TaxPerRateFailsForNet100Rate19Tax1900()
    {
        var result = Run(new TaxPerRateRule(), WithTaxLines(null, TaxLine(100.00m, 19m, 1900.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("tax line 1: expected 19.00, found 1900.00", result.Reason, StringComparison.Ordinal);
        Assert.Equal("TaxBreakdown[1].Tax", result.Field);
        Assert.Equal(["TaxBreakdown[1].Tax"], result.Fields);
    }

    [Fact]
    public void TaxPerRateWithTwoFailingTaxLinesListsBothInFields()
    {
        var result = Run(new TaxPerRateRule(), WithTaxLines(null,
            TaxLine(100.00m, 20m, 21.00m),
            TaxLine(100.00m, 10m, 10.00m),
            TaxLine(50.00m, 13m, 7.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("TaxBreakdown[1].Tax", result.Field);
        Assert.Equal(["TaxBreakdown[1].Tax", "TaxBreakdown[3].Tax"], result.Fields);
    }

    [Fact]
    public void PassingAndSingleFieldResultsLeaveFieldsEmpty()
    {
        // Single-field rules name their field in Field only; consumers fall back to Field (ADR 0007).
        Assert.Empty(Run(new LineItemAmountRule(), Totals(null, null, null, Line(2m, 60.00m, 120.00m))).Fields);
        var gross = Run(new GrossTotalRule(), Totals(100.00m, 20.00m, 121.00m));
        Assert.Equal(RuleStatus.Fail, gross.Status);
        Assert.Equal("GrossTotal", gross.Field);
        Assert.Empty(gross.Fields);
    }

    [Fact]
    public void TaxPerRateIsNotApplicableWithoutTaxLines()
    {
        var result = Run(new TaxPerRateRule(), new Invoice([]));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("No tax lines.", result.Reason);
    }

    [Fact]
    public void TaxPerRateIsNotApplicableWhenEveryTaxLineMissesAnInput()
    {
        var result = Run(new TaxPerRateRule(), WithTaxLines(null, TaxLine(100.00m, null, 19.00m), TaxLine(null, 7m, null)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("rate missing (tax line 1)", result.Reason, StringComparison.Ordinal);
        Assert.Contains("net and tax missing (tax line 2)", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("19.01", RuleStatus.Pass)]
    [InlineData("18.99", RuleStatus.Pass)]
    [InlineData("19.02", RuleStatus.Fail)]
    [InlineData("18.98", RuleStatus.Fail)]
    public void TaxPerRateToleratesOneCentButNotTwo(string found, RuleStatus expected)
    {
        var result = Run(new TaxPerRateRule(), WithTaxLines(null, TaxLine(100.00m, 19m, D(found))));

        Assert.Equal(expected, result.Status);
    }

    // ---- net-total -----------------------------------------------------------------------

    [Fact]
    public void NetTotalPassesWhenTheLineSumMatches()
    {
        var result = Run(new NetTotalRule(), Totals(130.50m, null, null, Line(null, null, 120.00m), Line(null, null, 10.50m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(RuleIds.NetTotal, result.RuleId);
        Assert.Equal("NetTotal", result.Field);
    }

    [Fact]
    public void NetTotalFailsAndStatesExpectedAndFound()
    {
        var result = Run(new NetTotalRule(), Totals(121.00m, null, null, Line(null, null, 100.00m), Line(null, null, 20.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("expected 120.00, found 121.00", result.Reason, StringComparison.Ordinal);
        Assert.Equal("NetTotal", result.Field);
    }

    [Fact]
    public void NetTotalIsNotApplicableWhenTheNetTotalIsMissing()
    {
        var result = Run(new NetTotalRule(), Totals(null, null, null, Line(null, null, 10.00m)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("net total", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NetTotalIsNotApplicableWithoutLineItems()
    {
        var result = Run(new NetTotalRule(), Totals(0.00m, null, null));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("line items", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void NetTotalTreatsAMissingLineNetAmountAsMissingNotZero()
    {
        // If the missing amount counted as zero, 10.00 + 0 = 10.00 would pass.
        var result = Run(new NetTotalRule(), Totals(10.00m, null, null, Line(null, null, 10.00m), Line(1m, 5.00m, null)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("net amount of line 2", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("100.01", RuleStatus.Pass)]
    [InlineData("99.99", RuleStatus.Pass)]
    [InlineData("100.02", RuleStatus.Fail)]
    [InlineData("99.98", RuleStatus.Fail)]
    public void NetTotalToleratesOneCentButNotTwo(string found, RuleStatus expected)
    {
        var result = Run(new NetTotalRule(), Totals(D(found), null, null, Line(null, null, 60.00m), Line(null, null, 40.00m)));

        Assert.Equal(expected, result.Status);
    }

    // ---- tax-total -----------------------------------------------------------------------

    [Fact]
    public void TaxTotalPassesWhenTheTaxLineSumMatches()
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(26.00m, TaxLine(100.00m, 19m, 19.00m), TaxLine(100.00m, 7m, 7.00m)));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(RuleIds.TaxTotal, result.RuleId);
        Assert.Equal("TaxTotal", result.Field);
    }

    [Fact]
    public void TaxTotalFailsAndStatesExpectedAndFound()
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(27.00m, TaxLine(null, null, 19.00m), TaxLine(null, null, 7.00m)));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("expected 26.00, found 27.00", result.Reason, StringComparison.Ordinal);
        Assert.Equal("TaxTotal", result.Field);
    }

    [Fact]
    public void TaxTotalIsNotApplicableWhenTheTaxTotalIsMissing()
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(null, TaxLine(null, null, 19.00m)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("tax total", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TaxTotalIsNotApplicableWithAnEmptyTaxBreakdown()
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(0.00m));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("tax breakdown", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void TaxTotalTreatsAMissingTaxAsMissingNotZero()
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(19.00m, TaxLine(null, null, 19.00m), TaxLine(100.00m, 7m, null)));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains("tax of tax line 2", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("26.01", RuleStatus.Pass)]
    [InlineData("25.99", RuleStatus.Pass)]
    [InlineData("26.02", RuleStatus.Fail)]
    [InlineData("25.98", RuleStatus.Fail)]
    public void TaxTotalToleratesOneCentButNotTwo(string found, RuleStatus expected)
    {
        var result = Run(new TaxTotalRule(), WithTaxLines(D(found), TaxLine(null, null, 19.00m), TaxLine(null, null, 7.00m)));

        Assert.Equal(expected, result.Status);
    }

    // ---- gross-total ---------------------------------------------------------------------

    [Fact]
    public void GrossTotalPassesWhenNetPlusTaxMatches()
    {
        var result = Run(new GrossTotalRule(), Totals(100.00m, 20.00m, 120.00m));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal(RuleIds.GrossTotal, result.RuleId);
        Assert.Equal("GrossTotal", result.Field);
    }

    [Fact]
    public void GrossTotalFailsAndStatesExpectedAndFound()
    {
        var result = Run(new GrossTotalRule(), Totals(100.00m, 20.00m, 121.00m));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("expected 120.00, found 121.00", result.Reason, StringComparison.Ordinal);
        Assert.Equal("GrossTotal", result.Field);
    }

    [Fact]
    public void GrossTotalIsNotApplicableWhenAnInputIsMissing()
    {
        var result = Run(new GrossTotalRule(), Totals(100.00m, null, 120.00m));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Missing: tax total.", result.Reason);
    }

    [Theory]
    [InlineData("120.01", RuleStatus.Pass)]
    [InlineData("119.99", RuleStatus.Pass)]
    [InlineData("120.02", RuleStatus.Fail)]
    [InlineData("119.98", RuleStatus.Fail)]
    public void GrossTotalToleratesOneCentButNotTwo(string found, RuleStatus expected)
    {
        var result = Run(new GrossTotalRule(), Totals(100.00m, 20.00m, D(found)));

        Assert.Equal(expected, result.Status);
    }

    // ---- gross-total with a tax exemption note (ADR 0004, amendment of 2026-12-01) --------

    private static Invoice Exempt(decimal? net, decimal? gross, string? note = "This supply is exempt from VAT under § 6 UStG.") =>
        Totals(net, null, gross) with
        {
            TaxExemptionNote = note is null ? Extracted<string?>.Missing : new Extracted<string?>(note, note),
        };

    [Fact]
    public void GrossTotalWithExemptionNotePassesWhenNetEqualsGross()
    {
        var result = Run(new GrossTotalRule(), Exempt(100.00m, 100.00m));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("Gross total matches net total; no tax (tax exemption note).", result.Reason);
        Assert.Equal("GrossTotal", result.Field);
    }

    [Fact]
    public void GrossTotalWithExemptionNoteFailsWhenNetDiffersFromGross()
    {
        var result = Run(new GrossTotalRule(), Exempt(100.00m, 110.00m));

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("expected 100.00, found 110.00 (no tax: tax exemption note)", result.Reason, StringComparison.Ordinal);
        Assert.Equal("Gross total: expected 100.00, found 110.00 (no tax: tax exemption note).", result.Reason);
        Assert.Equal("GrossTotal", result.Field);
    }

    [Fact]
    public void GrossTotalWithExemptionNoteIsNotApplicableWithoutNetTotal()
    {
        var result = Run(new GrossTotalRule(), Exempt(null, 100.00m));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Missing: net total.", result.Reason);
    }

    [Fact]
    public void GrossTotalWithoutExemptionNoteAndWithoutTaxTotalStaysNotApplicable()
    {
        var result = Run(new GrossTotalRule(), Exempt(100.00m, 100.00m, note: null));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Missing: tax total.", result.Reason);
    }

    [Fact]
    public void GrossTotalWithExemptionNoteBesideATaxBreakdownStaysNotApplicable()
    {
        var invoice = Exempt(100.00m, 100.00m) with { TaxBreakdown = [TaxLine(100.00m, 20m, 20.00m)] };

        var result = Run(new GrossTotalRule(), invoice);

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Missing: tax total.", result.Reason);
    }

    [Fact]
    public void GrossTotalWithExemptionNoteAndATaxTotalChecksNetPlusTax()
    {
        var invoice = Exempt(100.00m, 100.00m) with { TaxTotal = V(20.00m) };

        var result = Run(new GrossTotalRule(), invoice);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Gross total: expected 120.00, found 100.00 (net total plus tax total).", result.Reason);
    }

    // ---- culture -------------------------------------------------------------------------

    [Fact]
    public void FailReasonsUseADotUnderGermanCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1,50", 1.5m.ToString("0.00", CultureInfo.CurrentCulture));

            var reasons = new[]
            {
                Run(new LineItemAmountRule(), Totals(null, null, null, Line(2m, 60.00m, 121.00m))).Reason,
                Run(new NetTotalRule(), Totals(121.00m, null, null, Line(null, null, 120.00m))).Reason,
                Run(new GrossTotalRule(), Totals(100.00m, 20.00m, 121.00m)).Reason,
            };

            Assert.All(reasons, r => Assert.Contains("expected 120.00, found 121.00", r, StringComparison.Ordinal));
            Assert.Contains(
                "expected 19.00, found 1900.00",
                Run(new TaxPerRateRule(), WithTaxLines(null, TaxLine(100.00m, 19m, 1900.00m))).Reason,
                StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }
}
