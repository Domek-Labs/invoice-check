using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The checks of ADR 0007 for one value: the quote is present after normalisation
/// (<see cref="SourceQuoteRule.QuoteMissing"/>), occurs in the source text
/// (<see cref="SourceQuoteRule.QuoteNotFound"/>) and the value can be derived from it
/// (<see cref="SourceQuoteRule.ValueMismatch"/>). A number or date value whose quote is longer
/// than <see cref="QuoteScope.MaxQuoteLength"/> gets the length reason of
/// <see cref="QuoteSpanCheck"/> before the value match and is never read for numbers or dates
/// (ADR 0014, length before match). An address value matches when its quote contains its first
/// part (<see cref="AddressPartsCheck"/>).
/// Decision: docs/adr/0007-model-proposes-code-decides.md, docs/adr/0014-quote-scope.md
/// </summary>
internal static class QuoteMatchCheck
{
    /// <summary>The outcome for one value: a reason when it failed, else its normalised quote and every occurrence of it.</summary>
    internal sealed record Outcome(string? Reason, string Quote, IReadOnlyList<SourceOccurrence> Occurrences);

    /// <summary>
    /// Checks <paramref name="value"/> against <paramref name="lines"/>; <paramref name="parts"/>
    /// are the parts of an address value, or null for any other value.
    /// </summary>
    public static Outcome Check(InvoiceValue value, SourceLines lines, IReadOnlyList<string>? parts)
    {
        var quote = value.SourceQuote is null ? string.Empty : TextNormalizer.Normalize(value.SourceQuote);
        if (quote.Length == 0)
        {
            return new Outcome(SourceQuoteRule.QuoteMissing, quote, []);
        }

        var occurrences = lines.Find(quote);
        if (occurrences.Count == 0)
        {
            return new Outcome(SourceQuoteRule.QuoteNotFound, quote, occurrences);
        }

        // A text value keeps the cheap containment match first and stays a candidate when it
        // matches; a number or date is never read from a too-long quote.
        if (quote.Length > QuoteScope.MaxQuoteLength && value.Value is decimal or DateOnly)
        {
            return new Outcome(QuoteSpanCheck.QuoteTooLong(quote.Length), quote, occurrences);
        }

        return Matches(value, quote, parts)
            ? new Outcome(null, quote, occurrences)
            : new Outcome(SourceQuoteRule.ValueMismatch, quote, occurrences);
    }

    /// <summary><c>true</c> when <paramref name="value"/> can be derived from the normalised <paramref name="quote"/>.</summary>
    public static bool Matches(InvoiceValue value, string quote, IReadOnlyList<string>? parts) => value.Value switch
    {
        string when parts is not null => quote.Contains(parts[0], StringComparison.Ordinal),
        string text when value.Kind == ValueKind.Identifier =>
            QuoteReading.RemoveWhitespace(quote).Contains(QuoteReading.RemoveWhitespace(TextNormalizer.Normalize(text)), StringComparison.Ordinal),
        string text when value.Kind == ValueKind.Currency => QuoteReading.CurrencyMatches(TextNormalizer.Normalize(text), quote),
        string text => quote.Contains(TextNormalizer.Normalize(text), StringComparison.Ordinal),
        decimal number => QuoteReading.NumbersIn(quote).Contains(number),
        DateOnly date => QuoteReading.DatesIn(quote).Contains(date),
        _ => throw new InvalidOperationException($"Unsupported value type at {value.Path}."),
    };
}
