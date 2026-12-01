using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The model proposes, code decides: every extracted value must carry a quote that occurs in the
/// source text, from which the value can be derived, and that supports exactly its own field.
/// Values are walked in a fixed order (<c>Number</c>, <c>IssueDate</c>, <c>Supplier.*</c>,
/// <c>Recipient.*</c>, <c>Currency</c>, <c>LineItems[i].*</c>, <c>TaxBreakdown[i].*</c>,
/// <c>NetTotal</c>, <c>TaxTotal</c>, <c>GrossTotal</c>; indices 1-based). A value that is null,
/// or a text value that is empty or whitespace-only, is missing and skipped. Per value, the first
/// failing check gives its one reason: no usable quote → <see cref="QuoteMissing"/>; quote not in
/// the normalised source text → <see cref="QuoteNotFound"/>; value not derivable from the quote →
/// <see cref="ValueMismatch"/> (ADR 0007; for an address value the quote must contain the first
/// of its parts, see below; a number, money or date value whose quote is too long gets the rule 1
/// reason before this match, ADR 0014, amendment of 2026-12-01, length before match); then the
/// quote scope rules of ADR 0014: (1) quote
/// longer than <see cref="MaxQuoteLength"/> characters → <c>quote too long</c>; (2) no
/// occurrence within <see cref="MaxQuoteLines"/> raw source lines →
/// <see cref="QuoteSpansTooManyLines"/>; (3) two party values of the same kind (name, address,
/// VAT ID, IBAN) without a pair of non-overlapping occurrences → <c>quote shared with</c> the
/// other path; (4) a line item's quantity, unit price or net amount with no occurrence on a line
/// of its confirmed description → <c>quote not on the line of item</c>; an occurrence on the raw
/// line directly after the last line of an admissible description occurrence also counts, unless
/// that line holds an admissible occurrence of another item's description (ADR 0014, amendment
/// of 2026-12-01, description above its numbers). Rule 4 does not fail: its paths are reported
/// as unplaced in <see cref="RuleResult.Unplaced"/> (ADR 0014, amendment of 2026-12-01, unplaced
/// values). Rules 3 and 4 use only the occurrences within the line span (<see cref="SourceLines"/>).
/// Address values (<c>Supplier.Address</c>, <c>Recipient.Address</c>) are matched part by part
/// (ADR 0014, amendment #41): the raw value is split at line breaks and <c>,</c>, each part
/// normalised and trimmed, empty parts dropped. After rules 1 and 2 passed, every further part
/// must occur within <see cref="MaxQuoteLines"/> raw lines from the first line of at least one
/// admissible quote occurrence; otherwise <c>address part &lt;n&gt; not found near its quote</c>,
/// <c>n</c> being the first failing part of the first admissible occurrence in text order. Such a
/// value still counts as a partner in rule 3.
/// One result: <c>Fail</c> lists every offending path with its reason, in <c>Field</c> (first)
/// and <c>Fields</c> (all, walk order); otherwise <c>Pass</c> when a value was checked, else
/// <c>NotApplicable</c>. Unplaced paths are in <c>Unplaced</c> (walk order) and appended to the
/// reason as <c>unplaced: &lt;path&gt; (quote not on the line of item &lt;i&gt;)</c>, after the
/// failing paths of a <c>Fail</c> and after the checked-values sentence of a <c>Pass</c>.
/// The walk is <see cref="InvoiceValues.Walk"/>, shared with the check report.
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

    /// <summary>
    /// Longest accepted quote, in characters after normalisation (rule 1, ADR 0014). The
    /// extraction prompt asks the model for this limit (<c>ExtractionPrompts</c>).
    /// </summary>
    public const int MaxQuoteLength = 160;

    /// <summary>
    /// Most raw source lines an accepted occurrence may span, blank lines included (rule 2,
    /// ADR 0014). The extraction prompt asks the model for this limit (<c>ExtractionPrompts</c>).
    /// </summary>
    public const int MaxQuoteLines = 3;

    /// <summary>Reason for a value none of whose quote occurrences lies within <see cref="MaxQuoteLines"/> lines.</summary>
    public static readonly string QuoteSpansTooManyLines =
        string.Create(CultureInfo.InvariantCulture, $"quote spans more than {MaxQuoteLines} lines");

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

    // Currency names and the ISO 4217 code each stands for (amendment of 2026-12-01 in ADR 0007).
    // Matched case-insensitively and as whole words: not preceded or followed by a letter, so
    // "Eurozone" does not contain "Euro". A plain "Dollar", "Pound" or "Franc" names more than one
    // currency and is deliberately absent. MandatoryFieldsRule reads the EUR names from here.
    private static readonly (string Name, string Iso)[] CurrencyNames =
    [
        ("Euro", "EUR"),
        ("Euros", "EUR"),
        ("US-Dollar", "USD"),
        ("US Dollar", "USD"),
        ("US dollars", "USD"),
        ("Pound sterling", "GBP"),
        ("Pfund Sterling", "GBP"),
        ("Swiss franc", "CHF"),
        ("Swiss francs", "CHF"),
        ("Schweizer Franken", "CHF"),
    ];

    // A run of digit groups joined by single separators: "1.234,56", "1 234", "19". The separator
    // must sit between two digits. A '-' or '+' directly before the run is its sign unless it
    // follows a letter or digit (as in "INV-12" or "2026-01-15"). [0-9] rather than \d, so only
    // ASCII digits count.
    private static readonly Regex NumberRun = new(
        @"(?<sign>(?<![\p{L}0-9])[-+])?(?<run>[0-9]+(?:[., ][0-9]+)*)",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);

    private static readonly Regex LineItemPath = new(
        @"^LineItems\[(?<item>[0-9]+)\]\.(?<field>[A-Za-z]+)$",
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

        var walk = new Walk(new SourceLines(sourceText));
        foreach (var value in InvoiceValues.Walk(invoice))
        {
            walk.Check(value);
        }

        return walk.Result(Id);
    }

    /// <summary>Reason for a quote longer than <see cref="MaxQuoteLength"/> characters (rule 1).</summary>
    internal static string QuoteTooLong(int length) =>
        string.Create(CultureInfo.InvariantCulture, $"quote too long ({length} characters, at most {MaxQuoteLength})");

    /// <summary>Reason for a party value whose quote shares every occurrence with <paramref name="otherPath"/> (rule 3).</summary>
    internal static string QuoteSharedWith(string otherPath) => $"quote shared with {otherPath}";

    /// <summary>
    /// Reason for an address value whose part <paramref name="part"/> (1-based position in the
    /// value) has no occurrence within <see cref="MaxQuoteLines"/> lines of its quote (ADR 0014,
    /// amendment #41). Names a position, never the part's text.
    /// </summary>
    internal static string AddressPartNotFound(int part) =>
        string.Create(CultureInfo.InvariantCulture, $"address part {part} not found near its quote");

    /// <summary>
    /// The parts of an address value: the raw value split at <c>\r\n</c>, <c>\n</c>, <c>\r</c>
    /// and <c>,</c>, each normalised with <see cref="TextNormalizer"/> (which trims), empty parts
    /// dropped. Split before normalising, because normalising turns line breaks into spaces. A
    /// value with no non-empty part yields its whole normalised form as its one part.
    /// </summary>
    internal static IReadOnlyList<string> AddressParts(string value)
    {
        var parts = value
            .Split(["\r\n", "\n", "\r", ","], StringSplitOptions.None)
            .Select(TextNormalizer.Normalize)
            .Where(p => p.Length > 0)
            .ToList();
        return parts.Count > 0 ? parts : [TextNormalizer.Normalize(value)];
    }

    private static bool IsAddress(string path) => path is "Supplier.Address" or "Recipient.Address";

    /// <summary>Reason for a line-item value quoted off the line of item <paramref name="item"/> (rule 4, 1-based).</summary>
    internal static string QuoteNotOnItemLine(string item) => $"quote not on the line of item {item}";

    /// <summary>
    /// The reason for an unplaced path: <see cref="QuoteNotOnItemLine"/> with the item number of a
    /// <c>LineItems[i].Field</c> path. Rule 4 reports only such paths; any other path gets
    /// <c>quote not on the line of its item</c>.
    /// </summary>
    internal static string UnplacedReason(string path)
    {
        var (item, _) = LineItemField(path);
        return item is null ? "quote not on the line of its item" : QuoteNotOnItemLine(item);
    }

    /// <summary>The 1-based item index and field name of a <c>LineItems[i].Field</c> path, or nulls.</summary>
    private static (string? Item, string? Field) LineItemField(string path)
    {
        var match = LineItemPath.Match(path);
        return match.Success ? (match.Groups["item"].Value, match.Groups["field"].Value) : (null, null);
    }

    /// <summary>
    /// Most space-separated parts <see cref="NumbersIn"/> joins into one reading (ADR 0014,
    /// amendment of 2026-12-01, length before match). A space-grouped amount has a first group
    /// of 1–3 digits and further groups of exactly 3 digits; the decimal group is attached to the
    /// last part by <c>,</c> or <c>.</c> (a space is never a decimal point), so it adds no part:
    /// <c>12 345 678,90</c> is 4 digit groups in 3 parts. Six parts cover every amount below
    /// 10^18 with its decimals, far above any invoice amount.
    /// </summary>
    public const int MaxJoinedGroups = 6;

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

    /// <summary>
    /// The ISO 4217 code a currency name stands for (<c>Euro</c> → <c>EUR</c>), compared
    /// case-insensitively against the whole value, or null when the value is not one of the
    /// accepted names. Symbols and codes are not names. Decision:
    /// docs/adr/0007-model-proposes-code-decides.md (amendment of 2026-12-01)
    /// </summary>
    internal static string? IsoOfCurrencyName(string value) =>
        CurrencyNames.FirstOrDefault(n => string.Equals(n.Name, value, StringComparison.OrdinalIgnoreCase)).Iso;

    private static bool CurrencyMatches(string value, string quote)
    {
        if (quote.Contains(value, StringComparison.Ordinal))
        {
            return true;
        }

        var iso = CurrencyForms.FirstOrDefault(f => string.Equals(f.Printed, value, StringComparison.Ordinal)).Iso
            ?? IsoOfCurrencyName(value);
        return iso is not null
            && (CurrencyForms.Any(f => f.Iso == iso && quote.Contains(f.Printed, StringComparison.Ordinal))
                || CurrencyNames.Any(n => n.Iso == iso && ContainsWholeWord(quote, n.Name)));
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

    private static string? PartyKind(string path)
    {
        var dot = path.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0 || path[..dot] is not ("Supplier" or "Recipient"))
        {
            return null;
        }

        var field = path[(dot + 1)..];
        return field is "Name" or "Address" or "VatId" or "Iban" ? field : null;
    }

    /// <summary>
    /// <c>true</c> when one occurrence of each list exists such that the two do not overlap.
    /// </summary>
    private static bool HasSeparateOccurrences(IReadOnlyList<SourceOccurrence> first, IReadOnlyList<SourceOccurrence> second) =>
        first.Any(a => second.Any(b => !a.Overlaps(b)));

    /// <summary>A value that passed the checks of ADR 0007, with its occurrences within the line span.</summary>
    private sealed record Candidate(InvoiceValue Value, IReadOnlyList<SourceOccurrence> Admissible);

    /// <summary>
    /// Walks the values of one invoice, collects one reason per offending path and reports them
    /// in walk order. Rules 3 and 4 need every value first, so reasons are kept per path and
    /// emitted only at the end.
    /// </summary>
    private sealed class Walk(SourceLines lines)
    {
        private readonly List<string> _order = [];
        private readonly Dictionary<string, string> _reasons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _unplaced = new(StringComparer.Ordinal);
        private readonly List<Candidate> _candidates = [];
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

            IReadOnlyList<string>? parts = value.Value is string address && IsAddress(value.Path)
                ? AddressParts(address)
                : null;
            Func<string, bool> matches = value.Value switch
            {
                string when parts is not null =>
                    quote => quote.Contains(parts[0], StringComparison.Ordinal),
                string text when value.Kind == ValueKind.Identifier =>
                    quote => RemoveWhitespace(quote).Contains(RemoveWhitespace(TextNormalizer.Normalize(text)), StringComparison.Ordinal),
                string text when value.Kind == ValueKind.Currency =>
                    quote => CurrencyMatches(TextNormalizer.Normalize(text), quote),
                string text =>
                    quote => quote.Contains(TextNormalizer.Normalize(text), StringComparison.Ordinal),
                decimal number => quote => NumbersIn(quote).Contains(number),
                DateOnly date => quote => DatesIn(quote).Contains(date),
                _ => throw new InvalidOperationException($"Unsupported value type at {value.Path}."),
            };

            CheckOne(value, matches, parts);
        }

        public RuleResult Result(string ruleId)
        {
            ApplySharing();
            ApplyLineItemLocality();

            var paths = _order.Where(_reasons.ContainsKey).ToList();
            var unplaced = _order.Where(_unplaced.ContainsKey).ToList();
            var unplacedEntries = unplaced.Select(p => $"unplaced: {p} ({_unplaced[p]})");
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

        // ADR 0007 checks first, then rule 1 (length), rule 2 (line span) and, for an address,
        // the part check. A value that passes the ADR 0007 checks becomes a candidate for rules
        // 3 and 4, also when it failed rule 1, rule 2 or the part check (it then keeps that
        // reason but still counts as a partner in rule 3). Exception: a number or date value
        // with a too-long quote gets the rule 1 reason before the value match and is no candidate.
        private void CheckOne(InvoiceValue value, Func<string, bool> matches, IReadOnlyList<string>? parts)
        {
            _checked++;
            _order.Add(value.Path);
            var quote = value.SourceQuote is null ? string.Empty : TextNormalizer.Normalize(value.SourceQuote);
            if (quote.Length == 0)
            {
                _reasons[value.Path] = QuoteMissing;
                return;
            }

            var occurrences = lines.Find(quote);
            if (occurrences.Count == 0)
            {
                _reasons[value.Path] = QuoteNotFound;
                return;
            }

            // Rule 1 before the value match for numbers and dates (ADR 0014, amendment of
            // 2026-12-01, length before match): a too-long quote is never read for numbers or
            // dates, and such a value is no candidate for rules 3 and 4. A text value keeps the
            // cheap containment match first and stays a candidate when it matches.
            if (quote.Length > MaxQuoteLength && value.Value is decimal or DateOnly)
            {
                _reasons[value.Path] = QuoteTooLong(quote.Length);
                return;
            }

            if (!matches(quote))
            {
                _reasons[value.Path] = ValueMismatch;
                return;
            }

            var admissible = occurrences.Where(o => o.LineSpan <= MaxQuoteLines).ToList();
            _candidates.Add(new Candidate(value, admissible));
            if (quote.Length > MaxQuoteLength)
            {
                _reasons[value.Path] = QuoteTooLong(quote.Length);
            }
            else if (admissible.Count == 0)
            {
                _reasons[value.Path] = QuoteSpansTooManyLines;
            }
            else if (parts is { Count: > 1 } && MissingAddressPart(parts, admissible) is { } missing)
            {
                _reasons[value.Path] = AddressPartNotFound(missing);
            }
        }

        // Part check for an address (ADR 0014, amendment #41). Each admissible occurrence of the
        // quote is an anchor; its window is the raw lines f .. f + MaxQuoteLines - 1, f being the
        // anchor's first line. An anchor works when every part after the first has an occurrence
        // whose first and last raw line lie inside the window. Returns null when at least one
        // anchor works, otherwise the 1-based position of the first failing part of the first
        // anchor in text order.
        private int? MissingAddressPart(IReadOnlyList<string> parts, IReadOnlyList<SourceOccurrence> anchors)
        {
            var partOccurrences = parts.Skip(1).Select(lines.Find).ToList();
            int? firstAnchorMissing = null;
            foreach (var anchor in anchors)
            {
                var first = anchor.FirstLine;
                var last = anchor.FirstLine + MaxQuoteLines - 1;
                var failing = partOccurrences.FindIndex(found => !found.Any(o => o.FirstLine >= first && o.LastLine <= last));
                if (failing < 0)
                {
                    return null;
                }

                // Index 0 of partOccurrences is the value's second part.
                firstAnchorMissing ??= failing + 2;
            }

            return firstAnchorMissing;
        }

        // Rule 3: two values of the same party kind fail when no pair of non-overlapping
        // admissible occurrences exists, one for each quote. Pairwise; the reason names the
        // first such partner in walk order. A partner without admissible occurrences (it
        // failed rule 2) cannot share an occurrence and makes no value fail.
        private void ApplySharing()
        {
            var shared = new List<(string Path, string Partner)>();
            foreach (var value in _candidates)
            {
                var kind = PartyKind(value.Value.Path);
                if (kind is null || _reasons.ContainsKey(value.Value.Path))
                {
                    continue;
                }

                var partner = _candidates.FirstOrDefault(other =>
                    !ReferenceEquals(other, value)
                    && PartyKind(other.Value.Path) == kind
                    && other.Admissible.Count > 0
                    && !HasSeparateOccurrences(value.Admissible, other.Admissible));
                if (partner is not null)
                {
                    shared.Add((value.Value.Path, partner.Value.Path));
                }
            }

            // Decided on the state after rules 1 and 2 for every value, then recorded, so the
            // outcome does not depend on the order the pairs are visited in.
            foreach (var (path, partner) in shared)
            {
                _reasons[path] = QuoteSharedWith(partner);
            }
        }

        // Rule 4: Quantity, UnitPrice and NetAmount of an item must have an admissible
        // occurrence sharing a raw line with an admissible occurrence of the item's Description,
        // or lying on the raw line directly after the last line of such a Description occurrence
        // when that line holds no admissible occurrence of another item's Description (ADR 0014,
        // amendment of 2026-12-01). One line only: two lines down is reported as unplaced (ADR 0014,
        // amendment of 2026-12-01, unplaced values), not confirmed. Applies only when
        // the Description passed ADR 0007 and rules 1 and 2. Every Description that passed
        // ADR 0007 counts as another item's Description, whatever its own later reason, so a
        // doubtful description still blocks the line below it.
        private void ApplyLineItemLocality()
        {
            var descriptions = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            var allDescriptions = new List<(string Item, SourceOccurrence Occurrence)>();
            foreach (var candidate in _candidates)
            {
                var (item, field) = LineItemField(candidate.Value.Path);
                if (field != "Description")
                {
                    continue;
                }

                allDescriptions.AddRange(candidate.Admissible.Select(o => (item!, o)));
                if (!_reasons.ContainsKey(candidate.Value.Path))
                {
                    descriptions[item!] = candidate;
                }
            }

            foreach (var candidate in _candidates)
            {
                var (item, field) = LineItemField(candidate.Value.Path);
                if (field is not ("Quantity" or "UnitPrice" or "NetAmount")
                    || _reasons.ContainsKey(candidate.Value.Path)
                    || !descriptions.TryGetValue(item!, out var description))
                {
                    continue;
                }

                var onItsLine = candidate.Admissible.Any(o => description.Admissible.Any(o.SharesALineWith));
                var onTheLineBelow = !onItsLine && candidate.Admissible.Any(o =>
                    description.Admissible.Any(d => IsOnTheFreeLineBelow(o, d, item!, allDescriptions)));
                if (!onItsLine && !onTheLineBelow)
                {
                    // Rule 4 does not fail: the value is reported as unplaced (ADR 0014,
                    // amendment of 2026-12-01, unplaced values).
                    _unplaced[candidate.Value.Path] = UnplacedReason(candidate.Value.Path);
                }
            }
        }

        // True when occurrence lies wholly on the raw line directly after the last line of the
        // description occurrence, and no admissible occurrence of another item's description
        // touches that line.
        private static bool IsOnTheFreeLineBelow(
            SourceOccurrence occurrence,
            SourceOccurrence description,
            string item,
            IReadOnlyList<(string Item, SourceOccurrence Occurrence)> allDescriptions)
        {
            var below = description.LastLine + 1;
            if (occurrence.FirstLine != below || occurrence.LastLine != below)
            {
                return false;
            }

            return !allDescriptions.Any(d =>
                !string.Equals(d.Item, item, StringComparison.Ordinal)
                && d.Occurrence.FirstLine <= below
                && below <= d.Occurrence.LastLine);
        }
    }
}
