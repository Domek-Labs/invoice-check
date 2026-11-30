using System.Text;

namespace InvoiceCheck.Validation.Rules;

/// <summary>Outcome of an identifier check for one party.</summary>
internal enum PartyOutcome
{
    /// <summary>No value: null, empty, whitespace-only, or nothing left after normalisation.</summary>
    Missing,

    /// <summary>The value was checked and holds.</summary>
    Pass,

    /// <summary>The value was checked and does not hold.</summary>
    Fail,

    /// <summary>A value is present, but the rule has no check for it.</summary>
    NotApplicable,
}

/// <summary>
/// The outcome for one party and its detail text. The detail never contains the raw extracted
/// value or its source quote; it may contain parts of the normalised identifier (the country code).
/// </summary>
internal readonly record struct PartyCheck(PartyOutcome Outcome, string Detail)
{
    public static PartyCheck Missing { get; } = new(PartyOutcome.Missing, "missing");

    public static PartyCheck Passed(string detail) => new(PartyOutcome.Pass, detail);

    public static PartyCheck Failed(string detail) => new(PartyOutcome.Fail, detail);

    public static PartyCheck NotApplicable(string detail) => new(PartyOutcome.NotApplicable, detail);
}

/// <summary>
/// Shared by <see cref="VatIdRule"/> and <see cref="IbanRule"/>: normalisation of an extracted
/// identifier, and the combination of the supplier's and the recipient's outcome into one
/// <see cref="RuleResult"/>.
/// Decision: docs/adr/0005-identifier-rules.md,
/// docs/adr/0007-model-proposes-code-decides.md (<c>Fields</c>)
/// </summary>
internal static class IdentifierCheck
{
    /// <summary>
    /// Removes all whitespace (including non-breaking spaces), <c>-</c> and <c>.</c>, and
    /// upper-cases letters (invariant culture). Returns <c>null</c> for a missing value: null,
    /// empty, whitespace-only, or empty after the removal.
    /// </summary>
    public static string? Normalise(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c) || c == '-' || c == '.')
            {
                continue;
            }

            builder.Append(char.ToUpperInvariant(c));
        }

        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>
    /// Any party fails → Fail: the reason and <c>Fields</c> list every failing party, <c>Field</c>
    /// names the first one (supplier before recipient). Otherwise at least one party passed → Pass: the reason
    /// lists every party. Otherwise (missing or not applicable only) → NotApplicable: the reason
    /// lists every party.
    /// </summary>
    public static RuleResult Combine(string ruleId, (string Field, PartyCheck Check) supplier, (string Field, PartyCheck Check) recipient)
    {
        (string Field, PartyCheck Check)[] parties = [supplier, recipient];

        var failures = parties.Where(p => p.Check.Outcome == PartyOutcome.Fail).ToArray();
        if (failures.Length > 0)
        {
            return RuleResult.ForFields(ruleId, RuleStatus.Fail, Describe(failures), [.. failures.Select(p => p.Field)]);
        }

        return parties.Any(p => p.Check.Outcome == PartyOutcome.Pass)
            ? new RuleResult(ruleId, RuleStatus.Pass, Describe(parties))
            : new RuleResult(ruleId, RuleStatus.NotApplicable, Describe(parties));
    }

    private static string Describe(IEnumerable<(string Field, PartyCheck Check)> parties) =>
        string.Join("; ", parties.Select(p => $"{p.Field}: {p.Check.Detail}")) + ".";
}
