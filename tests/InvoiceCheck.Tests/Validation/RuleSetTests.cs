using InvoiceCheck.Domain;
using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Validation;

public class RuleSetTests
{
    private static readonly Invoice EmptyInvoice = new([]);

    private sealed class FixedRule(string id, RuleStatus status = RuleStatus.Pass) : IValidationRule
    {
        public int Calls { get; private set; }

        public string Id => id;

        public string Description => "Returns a fixed status.";

        public RuleResult Check(Invoice invoice, string sourceText)
        {
            Calls++;
            return new RuleResult(id, status, $"Fixed {status}.");
        }
    }

    private sealed class ThrowingRule(string id) : IValidationRule
    {
        public int Calls { get; private set; }

        public string Id => id;

        public string Description => "Always throws.";

        public RuleResult Check(Invoice invoice, string sourceText)
        {
            Calls++;
            throw new InvalidOperationException("boom");
        }
    }

    private sealed class WrongIdRule : IValidationRule
    {
        public string Id => "own-id";

        public string Description => "Reports under another id.";

        public RuleResult Check(Invoice invoice, string sourceText) => new("other-id", RuleStatus.Pass, "ok");
    }

    private sealed class NullResultRule : IValidationRule
    {
        public string Id => "null-result";

        public string Description => "Returns null despite the contract.";

        public RuleResult Check(Invoice invoice, string sourceText) => null!;
    }

    [Fact]
    public void RunsEveryRuleExactlyOnce()
    {
        var rules = new[] { new FixedRule("b"), new FixedRule("a"), new FixedRule("c") };
        var set = new RuleSet(rules);

        var results = set.Run(EmptyInvoice, "source");

        Assert.Equal(3, results.Count);
        Assert.All(rules, r => Assert.Equal(1, r.Calls));
    }

    [Fact]
    public void ResultsAreOrderedByRuleIdOrdinal()
    {
        // Ordinal: upper case sorts before lower case, digits before letters.
        var set = new RuleSet([new FixedRule("b"), new FixedRule("a"), new FixedRule("B"), new FixedRule("10"), new FixedRule("2")]);

        var results = set.Run(EmptyInvoice, "source");

        Assert.Equal(["10", "2", "B", "a", "b"], results.Select(r => r.RuleId));
        Assert.Equal(["10", "2", "B", "a", "b"], set.Rules.Select(r => r.Id));
    }

    [Fact]
    public void ThrowingRuleYieldsFailNamingExceptionTypeAndRunContinues()
    {
        var thrower = new ThrowingRule("a-throws");
        var after = new FixedRule("b-after");
        var set = new RuleSet([after, thrower]);

        var results = set.Run(EmptyInvoice, "source");

        Assert.Equal(2, results.Count);
        var failed = results[0];
        Assert.Equal("a-throws", failed.RuleId);
        Assert.Equal(RuleStatus.Fail, failed.Status);
        Assert.Contains(nameof(InvalidOperationException), failed.Reason);
        Assert.Equal(1, thrower.Calls);
        Assert.Equal("b-after", results[1].RuleId);
        Assert.Equal(RuleStatus.Pass, results[1].Status);
        Assert.Equal(1, after.Calls);
    }

    [Fact]
    public void DuplicateRuleIdsAreRejected()
    {
        var ex = Assert.Throws<ArgumentException>(() => new RuleSet([new FixedRule("same"), new FixedRule("same")]));

        Assert.Contains("same", ex.Message);
    }

    [Fact]
    public void IdsDifferingOnlyInCaseAreDistinct()
    {
        var set = new RuleSet([new FixedRule("a"), new FixedRule("A")]);

        Assert.Equal(2, set.Run(EmptyInvoice, "source").Count);
    }

    [Fact]
    public void EmptyRuleIdIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new RuleSet([new FixedRule(" ")]));
    }

    [Fact]
    public void ResultUnderAnotherIdBecomesFailForTheRule()
    {
        var result = Assert.Single(new RuleSet([new WrongIdRule()]).Run(EmptyInvoice, "source"));

        Assert.Equal("own-id", result.RuleId);
        Assert.Equal(RuleStatus.Fail, result.Status);
    }

    [Fact]
    public void NullResultBecomesFailForTheRule()
    {
        var result = Assert.Single(new RuleSet([new NullResultRule()]).Run(EmptyInvoice, "source"));

        Assert.Equal("null-result", result.RuleId);
        Assert.Equal(RuleStatus.Fail, result.Status);
    }

    [Fact]
    public void EmptyRuleSetReturnsNoResults()
    {
        Assert.Empty(new RuleSet([]).Run(EmptyInvoice, "source"));
    }

    [Fact]
    public void RuleResultsKeepStatusReasonAndField()
    {
        var result = new RuleResult("r", RuleStatus.NotApplicable, "No gross total.", "GrossTotal");

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("No gross total.", result.Reason);
        Assert.Equal("GrossTotal", result.Field);
        Assert.Null(new RuleResult("r", RuleStatus.Pass, "ok").Field);
    }

    [Fact]
    public void FieldsDefaultsToOneSharedEmptyListSoDefaultResultsStayEqual()
    {
        var first = new RuleResult("r", RuleStatus.Fail, "bad", "GrossTotal");
        var second = new RuleResult("r", RuleStatus.Fail, "bad", "GrossTotal");

        Assert.Empty(first.Fields);
        Assert.Same(first.Fields, second.Fields);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ForFieldsSetsFieldToTheFirstAndCopiesTheList()
    {
        var paths = new List<string> { "LineItems[2].NetAmount", "LineItems[5].NetAmount" };

        var result = RuleResult.ForFields("r", RuleStatus.Fail, "bad", paths);
        paths.Add("changed later");

        Assert.Equal("LineItems[2].NetAmount", result.Field);
        Assert.Equal(["LineItems[2].NetAmount", "LineItems[5].NetAmount"], result.Fields);

        var none = RuleResult.ForFields("r", RuleStatus.Pass, "ok", []);
        Assert.Null(none.Field);
        Assert.Empty(none.Fields);
    }

    [Fact]
    public void RuleSetPassesFieldsThrough()
    {
        var rule = new FieldsRule();

        var result = Assert.Single(new RuleSet([rule]).Run(EmptyInvoice, "source"));

        Assert.Equal(["A", "B"], result.Fields);
        Assert.Equal("A", result.Field);
    }

    private sealed class FieldsRule : IValidationRule
    {
        public string Id => "fields";

        public string Description => "Fails on two fields.";

        public RuleResult Check(Invoice invoice, string sourceText) => RuleResult.ForFields(Id, RuleStatus.Fail, "two", ["A", "B"]);
    }

    [Fact]
    public void RuleContractTakesOnlyInvoiceAndSourceText()
    {
        var methods = typeof(IValidationRule).GetMethods().Where(m => !m.IsSpecialName).ToArray();

        var check = Assert.Single(methods);
        Assert.Equal(nameof(IValidationRule.Check), check.Name);
        Assert.Equal(typeof(RuleResult), check.ReturnType);
        Assert.Equal([typeof(Invoice), typeof(string)], check.GetParameters().Select(p => p.ParameterType));
        Assert.Equal(
            [nameof(IValidationRule.Description), nameof(IValidationRule.Id)],
            typeof(IValidationRule).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }
}
