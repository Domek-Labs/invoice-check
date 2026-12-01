namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The shared check of <see cref="NetTotalRule"/> and <see cref="TaxTotalRule"/>: the sum of the
/// parts equals the total. Not applicable when the total is missing, there are no parts, or any
/// part misses its amount (a missing amount is not zero). <c>Field</c> is the total's path.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
/// <param name="TotalName">The total in a reason, lower case: <c>net total</c>.</param>
/// <param name="PartsName">The list of parts when it is empty: <c>line items</c>.</param>
/// <param name="PartNoun">One part, counted in a reason: <c>line</c>, <c>tax line</c>.</param>
/// <param name="AmountName">The amount of one part: <c>net amount</c>, <c>tax</c>.</param>
internal sealed record SumOfParts(string TotalName, string PartsName, string PartNoun, string AmountName)
{
    /// <summary>The result of the check for <paramref name="total"/> and the amounts of the parts in order.</summary>
    public RuleResult Check(string ruleId, string field, decimal? total, IReadOnlyList<decimal?> parts)
    {
        var missing = new List<string>();
        if (total is null)
        {
            missing.Add(TotalName);
        }

        if (parts.Count == 0)
        {
            missing.Add(PartsName);
        }

        var partsWithoutAmount = parts
            .Select((amount, i) => (amount, number: i + 1))
            .Where(x => x.amount is null)
            .Select(x => x.number)
            .ToList();
        if (partsWithoutAmount.Count > 0)
        {
            var noun = partsWithoutAmount.Count == 1 ? PartNoun : PartNoun + "s";
            missing.Add($"{AmountName} of {noun} {string.Join(", ", partsWithoutAmount)}");
        }

        if (missing.Count > 0)
        {
            return new RuleResult(ruleId, RuleStatus.NotApplicable, $"Missing: {Amounts.JoinNames(missing)}.", field);
        }

        var computed = parts.Sum(amount => amount!.Value);
        var found = total!.Value;
        var label = char.ToUpperInvariant(TotalName[0]) + TotalName[1..];
        var basis = $"sum of {Amounts.Count(parts.Count, PartNoun)}";
        return Amounts.Matches(computed, found)
            ? new RuleResult(ruleId, RuleStatus.Pass, $"{label} matches the {basis}.", field)
            : new RuleResult(ruleId, RuleStatus.Fail, $"{label}: {Amounts.ExpectedFound(computed, found)} ({basis}).", field);
    }
}
