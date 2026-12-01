using InvoiceCheck.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace InvoiceCheck.Validation;

/// <summary>
/// Runs a fixed list of rules against an invoice and returns one result per rule, ordered by
/// rule id with ordinal comparison. Rule ids must be unique and non-empty; the constructor
/// rejects duplicates. A rule that throws yields a <see cref="RuleStatus.Fail"/> result with the
/// fixed reason <see cref="InternalErrorReason"/>, never the exception type or message; the
/// exception is logged once at <see cref="LogLevel.Error"/> with the rule id, and the run
/// continues with the next rule.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md,
/// docs/adr/0015-rule-error-reason.md
/// </summary>
public sealed class RuleSet
{
    /// <summary>The reason of the <see cref="RuleStatus.Fail"/> result for a rule that threw.</summary>
    public const string InternalErrorReason = "The rule could not be completed (internal error).";

    private readonly IValidationRule[] _rules;
    private readonly IReadOnlyList<IValidationRule> _readOnlyRules;
    private readonly ILogger<RuleSet> _logger;

    /// <summary>Creates a rule set that does not log. Throws <see cref="ArgumentException"/> on a null rule, an empty id or a duplicate id.</summary>
    public RuleSet(IEnumerable<IValidationRule> rules)
        : this(rules, NullLogger<RuleSet>.Instance)
    {
    }

    /// <summary>Creates a rule set that logs a throwing rule to <paramref name="logger"/>. Throws <see cref="ArgumentException"/> on a null rule, an empty id or a duplicate id.</summary>
    public RuleSet(IEnumerable<IValidationRule> rules, ILogger<RuleSet> logger)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;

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
        _readOnlyRules = Array.AsReadOnly(_rules);
    }

    /// <summary>The rules in the order they run: by id, ordinal. A read-only view; a cast cannot write into the set.</summary>
    public IReadOnlyList<IValidationRule> Rules => _readOnlyRules;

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

    private RuleResult RunOne(IValidationRule rule, Invoice invoice, string sourceText)
    {
        RuleResult? result;
        try
        {
            result = rule.Check(invoice, sourceText);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rule {RuleId} threw and was reported as failed", rule.Id);
            return new RuleResult(rule.Id, RuleStatus.Fail, InternalErrorReason);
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
