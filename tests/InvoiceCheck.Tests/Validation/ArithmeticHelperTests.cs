using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the helpers the arithmetic rules share: the sum-of-parts check of the two total
// rules and the missing-inputs skip of the per-line rules. All amounts are invented.
// Decision: docs/adr/0004-arithmetic-rules.md
public class ArithmeticHelperTests
{
    private static readonly SumOfParts Sum = new("net total", "line items", "line", "net amount");

    [Fact]
    public void SumOfPartsPassesWhenThePartsAddUpToTheTotal()
    {
        var result = Sum.Check("r", "NetTotal", 30m, [10m, 20m]);

        Assert.Equal(new RuleResult("r", RuleStatus.Pass, "Net total matches the sum of 2 lines.", "NetTotal"), result);
    }

    [Fact]
    public void SumOfPartsFailsWithExpectedAndFound()
    {
        var result = Sum.Check("r", "NetTotal", 31m, [10m, 20m]);

        Assert.Equal(new RuleResult("r", RuleStatus.Fail, "Net total: expected 30.00, found 31.00 (sum of 2 lines).", "NetTotal"), result);
    }

    [Fact]
    public void SumOfPartsNamesEveryMissingInput()
    {
        Assert.Equal("Missing: net total and line items.", Sum.Check("r", "NetTotal", null, []).Reason);
        Assert.Equal("Missing: net amount of lines 1, 3.", Sum.Check("r", "NetTotal", 5m, [null, 1m, null]).Reason);
    }

    [Fact]
    public void SkipIfMissingSkipsALineWithAMissingInputAndNamesItInOrder()
    {
        var check = new PerLineCheck("r", "line", i => FieldPath.LineItem(i, "NetAmount"));

        Assert.True(check.SkipIfMissing(0, ("quantity", null), ("unit price", 2m), ("net amount", null)));
        Assert.False(check.SkipIfMissing(1, ("quantity", 1m), ("unit price", 2m), ("net amount", 2m)));
        Assert.Equal("No line could be checked: quantity and net amount missing (line 1).", check.Result(2).Reason);
    }
}
