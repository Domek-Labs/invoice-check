namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Combines the per-line outcomes of <see cref="LineItemAmountRule"/> and
/// <see cref="TaxPerRateRule"/> into one <see cref="RuleResult"/>: any failing line → Fail
/// (every failing line in the reason and in <c>Fields</c>, the first one in <c>Field</c>);
/// otherwise at least one checked line → Pass; no checked line → NotApplicable. Line numbers are
/// 1-based in the reason, <c>Field</c> and <c>Fields</c>. A failing line may carry a label after
/// its number in the reason (<c>line 2 (percent)</c>); <c>Field</c> and <c>Fields</c> stay the same.
/// Decision: docs/adr/0004-arithmetic-rules.md (line label: amendment of 2026-12-01, unit),
/// docs/adr/0007-model-proposes-code-decides.md (<c>Fields</c>)
/// </summary>
internal sealed class PerLineCheck(string ruleId, string lineNoun, Func<int, FieldPath> fieldOf)
{
    private readonly List<string> _failures = [];
    private readonly List<string> _skipped = [];
    private readonly List<string> _failingFields = [];
    private int _checked;

    /// <summary>Records a line that could not be checked because the named inputs are missing.</summary>
    public void Skip(int index, IReadOnlyList<string> missing) =>
        _skipped.Add($"{Amounts.JoinNames(missing)} missing ({lineNoun} {index + 1})");

    /// <summary>
    /// Records a checked line; <paramref name="index"/> is 0-based. <paramref name="label"/>,
    /// when given, is shown in parentheses after the line number of a failing line.
    /// </summary>
    public void Check(int index, decimal computed, decimal found, string? label = null)
    {
        _checked++;
        if (Amounts.Matches(computed, found))
        {
            return;
        }

        _failingFields.Add(fieldOf(index + 1).ToString());
        var name = label is null ? $"{lineNoun} {index + 1}" : $"{lineNoun} {index + 1} ({label})";
        _failures.Add($"{name}: {Amounts.ExpectedFound(computed, found)}");
    }

    /// <summary>The combined result.</summary>
    public RuleResult Result(int lineCount)
    {
        var skippedNote = _skipped.Count == 0
            ? string.Empty
            : $", {_skipped.Count} skipped: {string.Join("; ", _skipped)}";

        if (_failures.Count > 0)
        {
            return RuleResult.ForFields(
                ruleId,
                RuleStatus.Fail,
                $"{_failures.Count} of {Amounts.Count(_checked, lineNoun)} checked wrong{skippedNote}. {string.Join("; ", _failures)}",
                _failingFields);
        }

        if (_checked > 0)
        {
            return new RuleResult(ruleId, RuleStatus.Pass, $"{Amounts.Count(_checked, lineNoun)} checked{skippedNote}.");
        }

        return lineCount == 0
            ? new RuleResult(ruleId, RuleStatus.NotApplicable, $"No {lineNoun}s.")
            : new RuleResult(ruleId, RuleStatus.NotApplicable, $"No {lineNoun} could be checked: {string.Join("; ", _skipped)}.");
    }
}
