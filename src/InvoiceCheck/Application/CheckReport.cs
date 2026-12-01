using System.Globalization;
using InvoiceCheck.Domain;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Application;

/// <summary>Overall verdict of a checked invoice.</summary>
public enum ReportStatus
{
    /// <summary>
    /// No rule failed and every present value is <c>Pass</c> or <c>Unplaced</c>; none is
    /// <c>Unchecked</c>. An <c>Unplaced</c> value passed the quote and arithmetic checks, only its
    /// line was not confirmed (docs/adr/0011-extraction-pipeline.md, amendment of 2026-12-01).
    /// </summary>
    Valid,

    /// <summary>A rule failed, or a value failed or could not be checked.</summary>
    NotValid,

    /// <summary>The model answer did not match the schema; nothing was checked.</summary>
    Unreadable,
}

/// <summary>Verdict for one extracted value.</summary>
public enum ValueStatus
{
    /// <summary>A rule positively checked the value and no rule failed it.</summary>
    Pass,

    /// <summary>A failed rule names the value.</summary>
    Fail,

    /// <summary>No value: <c>null</c>, or text that is empty or whitespace-only.</summary>
    Missing,

    /// <summary>The source-quote check did not run to a verdict, so the value cannot be confirmed.</summary>
    Unchecked,

    /// <summary>
    /// The quote was found and the value matches it, but code could not confirm that it is
    /// printed on the line of its item (ADR 0014 rule 4); no rule failed the value.
    /// </summary>
    Unplaced,
}

/// <summary>The verdict for one extracted value, in the walk order of <see cref="InvoiceValues"/>.</summary>
/// <param name="Path">Field path, e.g. <c>LineItems[1].NetAmount</c> (1-based).</param>
/// <param name="Value">
/// The value formatted with the invariant culture: money with at least two decimals and never
/// rounded, quantities and rates without trailing zeros, dates <c>yyyy-MM-dd</c>, text as
/// extracted; <c>null</c> when there is none.
/// </param>
/// <param name="SourceQuote">The quote the model gave, or <c>null</c>.</param>
/// <param name="Status">Pass, fail, missing, unchecked or unplaced.</param>
/// <param name="Reasons">Why the value is not <c>Pass</c>, in rule-set order; empty for pass and missing.</param>
public sealed record ValueVerdict(string Path, string? Value, string? SourceQuote, ValueStatus Status, IReadOnlyList<string> Reasons);

/// <summary>
/// The result of checking one invoice: the model's proposal, the text it came from, every rule
/// result and one verdict per extracted value. Contains no timestamps, random ids or machine data,
/// so the same input gives the same report; equality is byte-identical
/// <see cref="CheckReportJson.Serialize"/> output, not record equality (lists compare by reference).
/// Decision: docs/adr/0011-extraction-pipeline.md
/// </summary>
public sealed record CheckReport
{
    private CheckReport(
        ReportStatus status,
        Invoice? invoice,
        string sourceText,
        IReadOnlyList<RuleResult> results,
        string? unreadableReason,
        IReadOnlyList<ValueVerdict> values)
    {
        Status = status;
        Invoice = invoice;
        SourceText = sourceText;
        Results = results;
        UnreadableReason = unreadableReason;
        Values = values;
    }

    /// <summary>Valid, not valid or unreadable.</summary>
    public ReportStatus Status { get; }

    /// <summary>The model's proposal, or <c>null</c> when the answer was unreadable.</summary>
    public Invoice? Invoice { get; }

    /// <summary>The invoice text the model and the rules saw.</summary>
    public string SourceText { get; }

    /// <summary>One result per rule, in <see cref="RuleSet"/> order; empty when unreadable.</summary>
    public IReadOnlyList<RuleResult> Results { get; }

    /// <summary>The first schema violation of the model answer, or <c>null</c>.</summary>
    public string? UnreadableReason { get; }

    /// <summary>One verdict per extracted field path; empty when unreadable.</summary>
    public IReadOnlyList<ValueVerdict> Values { get; }

    /// <summary>A report for a model answer that did not match the schema: nothing checked, nothing shown as valid.</summary>
    public static CheckReport Unreadable(string sourceText, string reason)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new CheckReport(ReportStatus.Unreadable, null, sourceText, [], reason, []);
    }

    /// <summary>
    /// A report for a checked invoice. Report status: any <c>Fail</c> result, or any value with
    /// status <c>Fail</c> or <c>Unchecked</c> → <c>NotValid</c>; otherwise <c>Valid</c>, so every
    /// present value is <c>Pass</c> or <c>Unplaced</c>.
    /// <c>NotApplicable</c> results, missing values and unplaced values do not fail a report by
    /// themselves (the mandatory-fields rule decides which values are required).
    /// Decision: docs/adr/0011-extraction-pipeline.md (amendment of 2026-12-01: <c>Unplaced</c>)
    /// </summary>
    public static CheckReport Checked(Invoice invoice, string sourceText, IReadOnlyList<RuleResult> results)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentNullException.ThrowIfNull(results);

        var values = InvoiceValues.Walk(invoice).Select(v => Verdict(v, results)).ToArray();
        var notValid = results.Any(r => r.Status == RuleStatus.Fail)
            || values.Any(v => v.Status is ValueStatus.Fail or ValueStatus.Unchecked);

        return new CheckReport(
            notValid ? ReportStatus.NotValid : ReportStatus.Valid,
            invoice,
            sourceText,
            [.. results],
            null,
            values);
    }

    /// <summary>
    /// The verdict for one value. Hard gate: nothing is <c>Pass</c> that no rule positively
    /// checked. The five steps run in this order and the first that applies wins:
    /// <list type="number">
    /// <item><c>Missing</c> — the value is null, or text that is empty or whitespace-only
    /// (<see cref="InvoiceValue.IsMissing"/>, the values the source-quote rule skips).</item>
    /// <item><c>Fail</c> — a <c>Fail</c> result names the path in <c>Field</c> or <c>Fields</c>;
    /// <c>Reasons</c> holds those results' reasons.</item>
    /// <item><c>Unplaced</c> — the <c>source-quote</c> result lists the path in
    /// <see cref="RuleResult.Unplaced"/>, whatever that result's status; <c>Reasons</c> is exactly
    /// <c>source-quote: quote not on the line of item &lt;i&gt;</c>.</item>
    /// <item><c>Unchecked</c> — the <c>source-quote</c> result is neither <c>Pass</c> nor a
    /// <c>Fail</c> that names fields (it threw, returned nothing, is not applicable or is absent);
    /// <c>Reasons</c> names that result.</item>
    /// <item><c>Pass</c> — otherwise: the source-quote rule checked the value and no rule failed it.</item>
    /// </list>
    /// Paths that are no value path (e.g. <c>TaxRate</c> of <c>mandatory-fields</c>) match no value.
    /// </summary>
    private static ValueVerdict Verdict(InvoiceValue value, IReadOnlyList<RuleResult> results)
    {
        var shown = Format(value);

        // 1. Missing
        if (value.IsMissing)
        {
            return new ValueVerdict(value.Path, shown, value.SourceQuote, ValueStatus.Missing, []);
        }

        // 2. Fail
        var failures = results.Where(r => r.Status == RuleStatus.Fail && Names(r, value.Path)).Select(r => r.Reason).ToArray();
        if (failures.Length > 0)
        {
            return new ValueVerdict(value.Path, shown, value.SourceQuote, ValueStatus.Fail, failures);
        }

        // 3. Unplaced: reads only the Unplaced list, not the source-quote status.
        var sourceQuote = results.FirstOrDefault(r => string.Equals(r.RuleId, RuleIds.SourceQuote, StringComparison.Ordinal));
        if (sourceQuote is not null && sourceQuote.Unplaced.Contains(value.Path, StringComparer.Ordinal))
        {
            var reason = $"{RuleIds.SourceQuote}: {SourceQuoteRule.UnplacedReason(value.Path)}";
            return new ValueVerdict(value.Path, shown, value.SourceQuote, ValueStatus.Unplaced, [reason]);
        }

        // 4. Unchecked
        if (!SourceQuoteConfirms(sourceQuote))
        {
            var reason = sourceQuote is null
                ? $"{RuleIds.SourceQuote}: no result, the value was not checked against the document"
                : $"{RuleIds.SourceQuote}: {sourceQuote.Status}: {sourceQuote.Reason}";
            return new ValueVerdict(value.Path, shown, value.SourceQuote, ValueStatus.Unchecked, [reason]);
        }

        // 5. Pass
        return new ValueVerdict(value.Path, shown, value.SourceQuote, ValueStatus.Pass, []);
    }

    /// <summary>
    /// <c>true</c> when the source-quote rule ran to a verdict over every value: <c>Pass</c>, or a
    /// <c>Fail</c> that names the offending fields (so every value it does not name was found).
    /// </summary>
    private static bool SourceQuoteConfirms(RuleResult? result) =>
        result is not null
        && (result.Status == RuleStatus.Pass || (result.Status == RuleStatus.Fail && result.Field is not null));

    private static bool Names(RuleResult result, string path) =>
        string.Equals(result.Field, path, StringComparison.Ordinal)
        || result.Fields.Contains(path, StringComparer.Ordinal);

    private static string? Format(InvoiceValue value) => value.Value switch
    {
        null => null,
        string text => text,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal money when value.Kind == ValueKind.Money => money.ToString(MoneyFormat, CultureInfo.InvariantCulture),
        decimal number => number.ToString(NumberFormat, CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"Unsupported value type at {value.Path}."),
    };

    // decimal has at most 28 decimal places: '#' up to that keeps every digit, so nothing is
    // rounded; money shows at least two decimals, other numbers drop trailing zeros.
    private static readonly string MoneyFormat = "0.00" + new string('#', 26);
    private static readonly string NumberFormat = "0." + new string('#', 28);
}
