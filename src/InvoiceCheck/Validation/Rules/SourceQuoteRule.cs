using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The model proposes, code decides: every extracted value must carry a quote that occurs in the
/// source text and from which the value can be derived. Values are walked in a fixed order
/// (<c>Number</c>, <c>IssueDate</c>, <c>Supplier.*</c>, <c>Recipient.*</c>, <c>Currency</c>,
/// <c>LineItems[i].*</c>, <c>TaxBreakdown[i].*</c>, <c>NetTotal</c>, <c>TaxTotal</c>,
/// <c>GrossTotal</c>; indices 1-based). A value that is null, or a text value that is empty or
/// whitespace-only, is missing and skipped. Per value, in this order: no usable quote →
/// <see cref="QuoteMissing"/>; quote not in the normalised source text →
/// <see cref="QuoteNotFound"/>; value not derivable from the quote → <see cref="ValueMismatch"/>.
/// One result: <c>Fail</c> lists every offending path with its reason, in <c>Field</c> (first)
/// and <c>Fields</c> (all); otherwise <c>Pass</c> when a value was checked, else
/// <c>NotApplicable</c>.
/// Decision: docs/adr/0007-model-proposes-code-decides.md
/// </summary>
public sealed class SourceQuoteRule : IValidationRule
{
    /// <summary>Reason for a value whose quote is null, empty or blank after normalisation.</summary>
    public const string QuoteMissing = "quote missing";

    /// <summary>Reason for a value whose normalised quote does not occur in the normalised source text.</summary>
    public const string QuoteNotFound = "quote not found in document";

    /// <summary>Reason for a value that cannot be derived from its quote.</summary>
    public const string ValueMismatch = "value does not match its quote";

    // Printed currency forms and the ISO 4217 code each stands for. A currency value that is one
    // of these forms also matches a quote containing any other form of the same code
    // (value EUR, quote "€ 120,00"). Anything else must occur in the quote literally.
    private static readonly (string Printed, string Iso)[] CurrencyForms =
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

    /// <inheritdoc />
    public string Id => RuleIds.SourceQuote;

    /// <inheritdoc />
    public string Description => "Every extracted value carries a quote that occurs in the invoice text and matches the value.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        ArgumentNullException.ThrowIfNull(sourceText);

        var walk = new Walk(TextNormalizer.Normalize(sourceText));

        walk.Text("Number", invoice.Number);
        walk.Date("IssueDate", invoice.IssueDate);
        WalkParty(walk, "Supplier", invoice.Supplier);
        WalkParty(walk, "Recipient", invoice.Recipient);
        walk.Currency("Currency", invoice.Currency);

        for (var i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            var path = $"LineItems[{(i + 1).ToString(CultureInfo.InvariantCulture)}]";
            walk.Text($"{path}.Description", line.Description);
            walk.Number($"{path}.Quantity", line.Quantity);
            walk.Number($"{path}.UnitPrice", line.UnitPrice);
            walk.Number($"{path}.NetAmount", line.NetAmount);
            walk.Number($"{path}.TaxRate", line.TaxRate);
        }

        for (var i = 0; i < invoice.TaxBreakdown.Count; i++)
        {
            var line = invoice.TaxBreakdown[i];
            var path = $"TaxBreakdown[{(i + 1).ToString(CultureInfo.InvariantCulture)}]";
            walk.Number($"{path}.Rate", line.Rate);
            walk.Number($"{path}.Net", line.Net);
            walk.Number($"{path}.Tax", line.Tax);
        }

        walk.Number("NetTotal", invoice.NetTotal);
        walk.Number("TaxTotal", invoice.TaxTotal);
        walk.Number("GrossTotal", invoice.GrossTotal);

        return walk.Result(Id);
    }

    private static void WalkParty(Walk walk, string party, Party value)
    {
        walk.Text($"{party}.Name", value.Name);
        walk.Text($"{party}.Address", value.Address);
        walk.Identifier($"{party}.VatId", value.VatId);
        walk.Identifier($"{party}.Iban", value.Iban);
    }

    /// <summary>Every number the quote can be read as; see ADR 0007 for the accepted forms.</summary>
    internal static HashSet<decimal> NumbersIn(string quote)
    {
        var numbers = new HashSet<decimal>();
        foreach (Match match in NumberRun.Matches(quote))
        {
            var negative = match.Groups["sign"].Value == "-";
            var parts = match.Groups["run"].Value.Split(' ');

            // With a space as thousands separator the run may join neighbouring numbers
            // ("2 10,00"), so every contiguous sequence of space-separated parts is a candidate.
            for (var start = 0; start < parts.Length; start++)
            {
                for (var end = start; end < parts.Length; end++)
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

    /// <summary>Every date in the quote in the forms <c>d.M.yyyy</c>, <c>yyyy-MM-dd</c> and <c>d/M/yyyy</c>.</summary>
    internal static HashSet<DateOnly> DatesIn(string quote)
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

    private static string RemoveWhitespace(string text)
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

    private static bool CurrencyMatches(string value, string quote)
    {
        if (quote.Contains(value, StringComparison.Ordinal))
        {
            return true;
        }

        var iso = CurrencyForms.FirstOrDefault(f => string.Equals(f.Printed, value, StringComparison.Ordinal)).Iso;
        return iso is not null
            && CurrencyForms.Any(f => f.Iso == iso && quote.Contains(f.Printed, StringComparison.Ordinal));
    }

    /// <summary>Walks the values of one invoice and collects the offending paths in walk order.</summary>
    private sealed class Walk(string source)
    {
        private readonly List<string> _paths = [];
        private readonly List<string> _offences = [];
        private int _checked;

        public void Text(string path, Extracted<string?> value) =>
            CheckString(path, value, quote => quote.Contains(TextNormalizer.Normalize(value.Value!), StringComparison.Ordinal));

        public void Identifier(string path, Extracted<string?> value) =>
            CheckString(path, value, quote => RemoveWhitespace(quote).Contains(RemoveWhitespace(TextNormalizer.Normalize(value.Value!)), StringComparison.Ordinal));

        public void Currency(string path, Extracted<string?> value) =>
            CheckString(path, value, quote => CurrencyMatches(TextNormalizer.Normalize(value.Value!), quote));

        public void Number(string path, Extracted<decimal?> value)
        {
            if (value.Value is { } number)
            {
                CheckOne(path, value.SourceQuote, quote => NumbersIn(quote).Contains(number));
            }
        }

        public void Date(string path, Extracted<DateOnly?> value)
        {
            if (value.Value is { } date)
            {
                CheckOne(path, value.SourceQuote, quote => DatesIn(quote).Contains(date));
            }
        }

        public RuleResult Result(string ruleId)
        {
            if (_paths.Count > 0)
            {
                return RuleResult.ForFields(ruleId, RuleStatus.Fail, string.Join("; ", _offences), _paths);
            }

            return _checked > 0
                ? new RuleResult(ruleId, RuleStatus.Pass, $"{Amounts.Count(_checked, "value")} checked; every quote found in the document and matching its value.")
                : new RuleResult(ruleId, RuleStatus.NotApplicable, "no extracted values");
        }

        // An empty or whitespace-only text value counts as missing, like a null value: it would
        // be trivially contained in any quote.
        private void CheckString(string path, Extracted<string?> value, Func<string, bool> matches)
        {
            if (!string.IsNullOrWhiteSpace(value.Value))
            {
                CheckOne(path, value.SourceQuote, matches);
            }
        }

        private void CheckOne(string path, string? rawQuote, Func<string, bool> matches)
        {
            _checked++;
            var quote = rawQuote is null ? string.Empty : TextNormalizer.Normalize(rawQuote);
            var offence = quote.Length == 0 ? QuoteMissing
                : !source.Contains(quote, StringComparison.Ordinal) ? QuoteNotFound
                : !matches(quote) ? ValueMismatch
                : null;

            if (offence is not null)
            {
                _paths.Add(path);
                _offences.Add($"{path}: {offence}");
            }
        }
    }
}
