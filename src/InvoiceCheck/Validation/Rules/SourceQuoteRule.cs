using System.Globalization;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The model proposes, code decides: every extracted value must carry a quote that occurs in the
/// source text, from which the value can be derived, and that supports exactly its own field.
/// Values are walked in the fixed order of <see cref="InvoiceValues.Walk"/>, shared with the
/// check report: <c>Number</c>, <c>IssueDate</c>, <c>Supplier.*</c>, <c>Recipient.*</c>,
/// <c>Currency</c>, <c>TaxExemptionNote</c>, <c>LineItems[i].*</c> (with <c>Unit</c> after
/// <c>Quantity</c>), <c>TaxBreakdown[i].*</c>, <c>NetTotal</c>, <c>TaxTotal</c>,
/// <c>GrossTotal</c>; indices 1-based. A value that is null, or a text value that is empty or
/// whitespace-only, is missing and skipped. Per value, the first failing check gives its one
/// reason, in this order:
/// <list type="number">
/// <item><see cref="QuoteMatchCheck"/>: quote missing, not found, or value not derivable from it
/// (ADR 0007); a number or date value with a too-long quote gets the rule 1 reason here.</item>
/// <item><see cref="QuoteSpanCheck"/>: rule 1 (quote too long) and rule 2 (no occurrence within
/// <see cref="QuoteScope.MaxQuoteLines"/> raw lines) of ADR 0014.</item>
/// <item><see cref="AddressPartsCheck"/>: every further part of an address value near its quote.</item>
/// <item><see cref="QuoteSharingCheck"/>: rule 3, two party values of the same kind sharing a quote;
/// two addresses that both passed the part check are compared by their found parts.</item>
/// <item><see cref="LineItemLocalityCheck"/>: rule 4, a line item's numbers on the line of its
/// description; it does not fail, its paths are reported in <see cref="RuleResult.Unplaced"/>.</item>
/// </list>
/// A value that passed step 1 takes part in rules 3 and 4 with its admissible occurrences, also
/// when it failed step 2 or 3 (it then keeps that reason but still counts as a partner in rule 3).
/// One result: <c>Fail</c> lists every offending path with its reason, in <c>Field</c> (first)
/// and <c>Fields</c> (all, walk order); otherwise <c>Pass</c> when a value was checked, else
/// <c>NotApplicable</c>. Unplaced paths are in <c>Unplaced</c> (walk order) and appended to the
/// reason as <c>unplaced: &lt;path&gt; (quote not on the line of item &lt;i&gt;)</c>, after the
/// failing paths of a <c>Fail</c> and after the checked-values sentence of a <c>Pass</c>.
/// Decision: docs/adr/0007-model-proposes-code-decides.md,
/// docs/adr/0011-extraction-pipeline.md (shared walk), docs/adr/0014-quote-scope.md (quote scope)
/// </summary>
public sealed class SourceQuoteRule : IValidationRule
{
    /// <summary>Reason for a value whose quote is null, empty or blank after normalisation.</summary>
    public const string QuoteMissing = "quote missing";

    /// <summary>Reason for a value whose normalised quote does not occur in the normalised source text.</summary>
    public const string QuoteNotFound = "quote not found in document";

    /// <summary>Reason for a value that cannot be derived from its quote.</summary>
    public const string ValueMismatch = "value does not match its quote";

    /// <summary>Reason for a value none of whose quote occurrences lies within <see cref="QuoteScope.MaxQuoteLines"/> lines.</summary>
    public static readonly string QuoteSpansTooManyLines =
        string.Create(CultureInfo.InvariantCulture, $"quote spans more than {QuoteScope.MaxQuoteLines} lines");

    /// <inheritdoc />
    public string Id => RuleIds.SourceQuote;

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(sourceText);

        var walk = new Walk(new SourceLines(sourceText));
        foreach (var value in InvoiceValues.Walk(invoice))
        {
            walk.Check(value);
        }

        return walk.Result(Id);
    }

    /// <summary>
    /// Walks the values of one invoice, collects one reason per offending path and reports them
    /// in walk order. Rules 3 and 4 need every value first, so reasons are kept per path and
    /// emitted only at the end.
    /// </summary>
    private sealed class Walk(SourceLines lines)
    {
        private readonly List<string> _order = [];
        private readonly Dictionary<string, string> _reasons = new(StringComparer.Ordinal);
        private readonly List<QuoteCandidate> _candidates = [];
        private int _checked;

        // A missing value (null, or text that is empty or whitespace-only) is skipped: an empty
        // text would be trivially contained in any quote. InvoiceValue.IsMissing is the one
        // definition, shared with the check report.
        public void Check(InvoiceValue value)
        {
            if (value.IsMissing)
            {
                return;
            }

            _checked++;
            _order.Add(value.Path);
            var parts = AddressPartsCheck.PartsOf(value);
            var match = QuoteMatchCheck.Check(value, lines, parts);
            if (match.Reason is not null)
            {
                _reasons[value.Path] = match.Reason;
                return;
            }

            var admissible = QuoteSpanCheck.Admissible(match.Occurrences);
            var reason = QuoteSpanCheck.Reason(match.Quote, admissible)
                ?? (parts is null ? null : AddressPartsCheck.Reason(lines, parts, admissible));
            if (reason is not null)
            {
                _reasons[value.Path] = reason;
            }

            // Only an address without a reason has placements; rule 3 compares any other value,
            // and an address with a reason, through its admissible quote occurrences.
            var placements = parts is not null && reason is null ? AddressPartsCheck.Placements(lines, parts, admissible) : null;
            _candidates.Add(new QuoteCandidate(value, admissible, placements));
        }

        public RuleResult Result(string ruleId)
        {
            foreach (var (path, partner) in QuoteSharingCheck.Shared(_candidates, _reasons.ContainsKey))
            {
                _reasons[path] = QuoteSharingCheck.QuoteSharedWith(partner);
            }

            var unplacedPaths = LineItemLocalityCheck.Unplaced(_candidates, _reasons.ContainsKey).ToHashSet(StringComparer.Ordinal);
            var paths = _order.Where(_reasons.ContainsKey).ToList();
            var unplaced = _order.Where(unplacedPaths.Contains).ToList();
            var unplacedEntries = unplaced.Select(p => $"unplaced: {p} ({QuoteScope.UnplacedReason(p)})");
            if (paths.Count > 0)
            {
                var offences = paths.Select(p => $"{p}: {_reasons[p]}").Concat(unplacedEntries);
                var failed = RuleResult.ForFields(ruleId, RuleStatus.Fail, string.Join("; ", offences), paths);

                // Left at the shared empty default when nothing is unplaced, so record equality holds.
                return unplaced.Count == 0 ? failed : failed with { Unplaced = unplaced };
            }

            if (_checked == 0)
            {
                return new RuleResult(ruleId, RuleStatus.NotApplicable, "no extracted values");
            }

            var summary = $"{Amounts.Count(_checked, "value")} checked; every quote found in the document and matching its value";
            return unplaced.Count == 0
                ? new RuleResult(ruleId, RuleStatus.Pass, summary + ".")
                : new RuleResult(ruleId, RuleStatus.Pass, string.Join("; ", unplacedEntries.Prepend(summary)) + ".") { Unplaced = unplaced };
        }
    }
}
