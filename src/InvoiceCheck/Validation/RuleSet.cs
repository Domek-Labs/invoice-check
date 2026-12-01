using InvoiceCheck.Domain;
using Microsoft.Extensions.Logging;

namespace InvoiceCheck.Validation;

/// <summary>
/// Runs a fixed list of rules against an invoice and returns one result per rule, ordered by
/// rule id with ordinal comparison. Rule ids must be unique and non-empty; the constructor
/// rejects duplicates. A rule that throws yields a <see cref="RuleStatus.Fail"/> result with the
/// fixed reason <see cref="InternalErrorReason"/>, never the exception type or message; the
/// exception is logged once at <see cref="LogLevel.Error"/> with the rule id, and the run
/// continues with the next rule. A rule returns a non-null result under its own id; that is
/// part of the rule contract and checked by tests, not at run time.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md,
/// docs/adr/0015-rule-error-reason.md
/// </summary>
public sealed class RuleSet
{
    /// <summary>The reason of the <see cref="RuleStatus.Fail"/> result for a rule that threw.</summary>
    public const string InternalErrorReason = "The rule could not be completed (internal error).";

    private readonly ILogger<RuleSet> _logger;

    /// <summary>
    /// Creates a rule set that logs a throwing rule to <paramref name="logger"/>. Throws
    /// <see cref="ArgumentException"/> on a null rule, an empty id or a duplicate id: the rule
    /// list is configuration, and these checks cost nothing once per start.
    /// </summary>
    public RuleSet(IEnumerable<IValidationRule> rules, ILogger<RuleSet> logger)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;

        var list = rules.ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in list)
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
        }

        Rules = list.OrderBy(r => r.Id, StringComparer.Ordinal).ToList().AsReadOnly();
    }

    /// <summary>The rules in the order they run: by id, ordinal. Read-only; a cast cannot write into the set.</summary>
    public IReadOnlyList<IValidationRule> Rules { get; }

    /// <summary>Runs every rule exactly once and returns the results ordered by rule id.</summary>
    public IReadOnlyList<RuleResult> Run(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(sourceText);

        return [.. Rules.Select(rule => RunOne(rule, invoice, sourceText))];
    }

    private RuleResult RunOne(IValidationRule rule, Invoice invoice, string sourceText)
    {
        try
        {
            return rule.Check(invoice, sourceText);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rule {RuleId} threw and was reported as failed", rule.Id);
            return new RuleResult(rule.Id, RuleStatus.Fail, InternalErrorReason);
        }
    }
}
