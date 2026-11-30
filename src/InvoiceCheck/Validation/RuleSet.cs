using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation;

/// <summary>
/// Runs a fixed list of rules against an invoice and returns one result per rule, ordered by
/// rule id with ordinal comparison. Rule ids must be unique and non-empty; the constructor
/// rejects duplicates. A rule that throws yields a <see cref="RuleStatus.Fail"/> result naming
/// the exception type; the run continues with the next rule.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md
/// </summary>
public sealed class RuleSet
{
    private readonly IValidationRule[] _rules;

    /// <summary>Creates a rule set. Throws <see cref="ArgumentException"/> on a null rule, an empty id or a duplicate id.</summary>
    public RuleSet(IEnumerable<IValidationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var list = new List<IValidationRule>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (rule is null)
            {
                throw new ArgumentException("A rule set cannot contain a null rule.", nameof(rules));
            }

            if (string.IsNullOrWhiteSpace(rule.Id))
            {
                throw new ArgumentException($"Rule {rule.GetType().Name} has an empty id.", nameof(rules));
            }

            if (!ids.Add(rule.Id))
            {
                throw new ArgumentException($"Duplicate rule id '{rule.Id}'.", nameof(rules));
            }

            list.Add(rule);
        }

        _rules = [.. list.OrderBy(r => r.Id, StringComparer.Ordinal)];
    }

    /// <summary>The rules in the order they run: by id, ordinal.</summary>
    public IReadOnlyList<IValidationRule> Rules => _rules;

    /// <summary>Runs every rule exactly once and returns the results ordered by rule id.</summary>
    public IReadOnlyList<RuleResult> Run(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(sourceText);

        var results = new RuleResult[_rules.Length];
        for (var i = 0; i < _rules.Length; i++)
        {
            results[i] = RunOne(_rules[i], invoice, sourceText);
        }

        return results;
    }

    private static RuleResult RunOne(IValidationRule rule, Invoice invoice, string sourceText)
    {
        RuleResult? result;
        try
        {
            result = rule.Check(invoice, sourceText);
        }
        catch (Exception ex)
        {
            return new RuleResult(rule.Id, RuleStatus.Fail, $"Rule threw {ex.GetType().Name}: {ex.Message}");
        }

        if (result is null)
        {
            return new RuleResult(rule.Id, RuleStatus.Fail, "Rule returned no result.");
        }

        if (!string.Equals(result.RuleId, rule.Id, StringComparison.Ordinal))
        {
            return new RuleResult(rule.Id, RuleStatus.Fail, $"Rule returned a result for a different rule id '{result.RuleId}'.");
        }

        return result;
    }
}
