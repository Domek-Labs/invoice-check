using System.Globalization;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Rules 1 and 2 of ADR 0014 for a value that passed <see cref="QuoteMatchCheck"/>: a quote
/// longer than <see cref="QuoteScope.MaxQuoteLength"/> characters is too long; a quote none of
/// whose occurrences lies within <see cref="QuoteScope.MaxQuoteLines"/> raw lines spans too many
/// lines. The occurrences within the span are the admissible ones every later check uses.
/// Decision: docs/adr/0014-quote-scope.md
/// </summary>
internal static class QuoteSpanCheck
{
    /// <summary>Reason for a quote longer than <see cref="QuoteScope.MaxQuoteLength"/> characters (rule 1).</summary>
    public static string QuoteTooLong(int length) =>
        string.Create(CultureInfo.InvariantCulture, $"quote too long ({length} characters, at most {QuoteScope.MaxQuoteLength})");

    /// <summary>The occurrences that span at most <see cref="QuoteScope.MaxQuoteLines"/> raw lines.</summary>
    public static IReadOnlyList<SourceOccurrence> Admissible(IReadOnlyList<SourceOccurrence> occurrences) =>
        [.. occurrences.Where(o => o.LineSpan <= QuoteScope.MaxQuoteLines)];

    /// <summary>The reason of rule 1, else of rule 2, else null.</summary>
    public static string? Reason(string quote, IReadOnlyList<SourceOccurrence> admissible)
    {
        if (quote.Length > QuoteScope.MaxQuoteLength)
        {
            return QuoteTooLong(quote.Length);
        }

        return admissible.Count == 0 ? SourceQuoteRule.QuoteSpansTooManyLines : null;
    }
}
