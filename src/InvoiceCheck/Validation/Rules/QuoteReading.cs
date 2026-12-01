using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// Reads a normalised quote the way <see cref="SourceQuoteRule"/> matches values against it:
/// every number it can be read as, every date it contains, whether it names a currency, and an
/// identifier comparison without whitespace. Pure functions, no state.
/// Decision: docs/adr/0007-model-proposes-code-decides.md (accepted number, date and currency
/// forms), docs/adr/0014-quote-scope.md (<see cref="MaxJoinedGroups"/>)
/// </summary>
internal static class QuoteReading
{
    /// <summary>
    /// Most space-separated parts <see cref="NumbersIn"/> joins into one reading (ADR 0014,
    /// length before match). A space-grouped amount has a first group of 1–3 digits and further
    /// groups of exactly 3 digits; the decimal group is attached to the last part by <c>,</c> or
    /// <c>.</c> (a space is never a decimal point), so it adds no part: <c>12 345 678,90</c> is 4
    /// digit groups in 3 parts. Six parts cover every amount below 10^18 with its decimals, far
    /// above any invoice amount.
    /// </summary>
    public const int MaxJoinedGroups = 6;

    /// <summary>
    /// Printed currency forms and the ISO 4217 code each stands for. A currency value that is one
    /// of these forms also matches a quote containing any other form of the same code (value
    /// <c>EUR</c>, quote <c>€ 120,00</c>). Currency names are in <see cref="CurrencyNames"/>.
    /// </summary>
    public static IReadOnlyList<(string Printed, string Iso)> CurrencyForms { get; } =
    [
        ("€", "EUR"),
        ("EUR", "EUR"),
        ("$", "USD"),
        ("USD", "USD"),
        ("£", "GBP"),
        ("GBP", "GBP"),
        ("Fr.", "CHF"),
        ("CHF", "CHF"),
    ];

    // A run of digit groups joined by single separators: "1.234,56", "1 234", "19". The separator
    // must sit between two digits. A '-' or '+' directly before the run is its sign unless it
    // follows a letter or digit (as in "INV-12" or "2026-01-15"). [0-9] rather than \d, so only
    // ASCII digits count.
    private static readonly Regex NumberRun = new(
        @"(?<sign>(?<![\p{L}0-9])[-+])?(?<run>[0-9]+(?:[., ][0-9]+)*)",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    private static readonly Regex[] DatePatterns =
    [
        // d.M.yyyy
        new(@"(?<![0-9])(?<d>[0-9]{1,2})\.(?<m>[0-9]{1,2})\.(?<y>[0-9]{4})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture),
        // yyyy-MM-dd
        new(@"(?<![0-9])(?<y>[0-9]{4})-(?<m>[0-9]{2})-(?<d>[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture),
        // d/M/yyyy
        new(@"(?<![0-9])(?<d>[0-9]{1,2})/(?<m>[0-9]{1,2})/(?<y>[0-9]{4})(?![0-9])", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture),
    ];

    /// <summary>Every number the quote can be read as; see ADR 0007 for the accepted forms.</summary>
    public static HashSet<decimal> NumbersIn(string quote)
    {
        var numbers = new HashSet<decimal>();
        foreach (Match match in NumberRun.Matches(quote))
        {
            var negative = match.Groups["sign"].Value == "-";
            var parts = match.Groups["run"].Value.Split(' ');

            // With a space as thousands separator the run may join neighbouring numbers
            // ("2 10,00"), so every contiguous sequence of at most MaxJoinedGroups
            // space-separated parts is a candidate. The bound keeps a long run linear.
            for (var start = 0; start < parts.Length; start++)
            {
                var stop = Math.Min(parts.Length, start + MaxJoinedGroups);
                for (var end = start; end < stop; end++)
                {
                    var text = string.Join(' ', parts, start, end - start + 1);
                    foreach (var number in Readings(text))
                    {
                        numbers.Add(negative && start == 0 ? -number : number);
                    }
                }
            }
        }

        return numbers;
    }

    /// <summary>Every date in the quote in the forms <c>d.M.yyyy</c>, <c>yyyy-MM-dd</c> and <c>d/M/yyyy</c>.</summary>
    public static HashSet<DateOnly> DatesIn(string quote)
    {
        var dates = new HashSet<DateOnly>();
        foreach (var pattern in DatePatterns)
        {
            foreach (Match match in pattern.Matches(quote))
            {
                var year = int.Parse(match.Groups["y"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
                var month = int.Parse(match.Groups["m"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
                var day = int.Parse(match.Groups["d"].Value, NumberStyles.None, CultureInfo.InvariantCulture);
                if (year >= 1 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
                {
                    dates.Add(new DateOnly(year, month, day));
                }
            }
        }

        return dates;
    }

    /// <summary>
    /// <c>true</c> when the quote contains the currency value literally, or the value is a printed
    /// form or a name of a code and the quote contains any printed form of that code or any of its
    /// names as a whole word.
    /// </summary>
    public static bool CurrencyMatches(string value, string quote)
    {
        if (quote.Contains(value, StringComparison.Ordinal))
        {
            return true;
        }

        var iso = CurrencyForms.FirstOrDefault(f => string.Equals(f.Printed, value, StringComparison.Ordinal)).Iso
            ?? CurrencyNames.IsoOf(value);
        return iso is not null
            && (CurrencyForms.Any(f => f.Iso == iso && quote.Contains(f.Printed, StringComparison.Ordinal))
                || CurrencyNames.All.Any(n => n.Iso == iso && ContainsWholeWord(quote, n.Name)));
    }

    /// <summary>The text with every whitespace character removed.</summary>
    public static string RemoveWhitespace(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (!char.IsWhiteSpace(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Readings of digits and separators: with the last separator as decimal point (<c>.</c> or
    /// <c>,</c>) and any earlier ones as thousands separators, and as an integer with thousands
    /// separators only. A thousands-separated number uses one separator character throughout,
    /// different from the decimal point, with a first group of 1–3 digits not starting with 0 and
    /// further groups of exactly 3 digits. "1,234" yields both 1.234 and 1234.
    /// </summary>
    private static IEnumerable<decimal> Readings(string text)
    {
        var last = text.LastIndexOfAny(['.', ',', ' ']);
        if (last < 0)
        {
            if (TryParse(text, string.Empty, out var whole))
            {
                yield return whole;
            }

            yield break;
        }

        if (text[last] != ' ' && IsGrouped(text[..last], text[last], out var integerPart)
            && TryParse(integerPart, text[(last + 1)..], out var withDecimals))
        {
            yield return withDecimals;
        }

        if (IsGrouped(text, null, out var grouped) && TryParse(grouped, string.Empty, out var integer))
        {
            yield return integer;
        }
    }

    /// <summary>
    /// <c>true</c> when <paramref name="text"/> is an integer, optionally with one thousands
    /// separator character other than <paramref name="decimalPoint"/>; returns its digits.
    /// </summary>
    private static bool IsGrouped(string text, char? decimalPoint, out string digits)
    {
        digits = string.Empty;
        var separatorIndex = text.IndexOfAny(['.', ',', ' ']);
        if (separatorIndex < 0)
        {
            digits = text;
            return text.Length > 0;
        }

        var separator = text[separatorIndex];
        if (separator == decimalPoint)
        {
            return false;
        }

        var groups = text.Split(separator);
        if (groups[0].Length is < 1 or > 3 || groups[0][0] == '0')
        {
            return false;
        }

        for (var i = 1; i < groups.Length; i++)
        {
            if (groups[i].Length != 3 || !groups[i].All(char.IsAsciiDigit))
            {
                return false;
            }
        }

        if (!groups[0].All(char.IsAsciiDigit))
        {
            return false;
        }

        digits = string.Concat(groups);
        return true;
    }

    private static bool TryParse(string integerDigits, string fractionDigits, out decimal value)
    {
        value = 0m;
        if (integerDigits.Length == 0 || !integerDigits.All(char.IsAsciiDigit) || !fractionDigits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var text = fractionDigits.Length == 0 ? integerDigits : $"{integerDigits}.{fractionDigits}";
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// <c>true</c> when <paramref name="word"/> occurs in <paramref name="text"/>, ignoring case,
    /// with no letter directly before or after it.
    /// </summary>
    private static bool ContainsWholeWord(string text, string word)
    {
        var start = 0;
        while (start <= text.Length - word.Length)
        {
            var index = text.IndexOf(word, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return false;
            }

            var end = index + word.Length;
            if ((index == 0 || !char.IsLetter(text[index - 1])) && (end == text.Length || !char.IsLetter(text[end])))
            {
                return true;
            }

            start = index + 1;
        }

        return false;
    }
}
