using System.Collections.Frozen;
using System.Text.RegularExpressions;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// VAT IDs of supplier and recipient. Austrian VAT IDs (<c>ATU</c> + 8 digits) are verified with
/// the official check-digit algorithm; VAT IDs of the other EU member states are checked for
/// format only (prefix and pattern), and the reason says so. A two-letter prefix that is not an
/// EU member state prefix (including <c>GR</c> and <c>XI</c>) is not applicable; a value without
/// a two-letter prefix fails. One result for both parties; <c>Field</c> of a Fail is
/// <c>Supplier.VatId</c> or <c>Recipient.VatId</c>.
/// Decision: docs/adr/0005-identifier-rules.md
/// </summary>
public sealed class VatIdRule : IValidationRule
{
    private static readonly string SupplierField = $"{nameof(Invoice.Supplier)}.{nameof(Party.VatId)}";
    private static readonly string RecipientField = $"{nameof(Invoice.Recipient)}.{nameof(Party.VatId)}";

    private static readonly Regex AustrianPattern = new(@"^ATU[0-9]{8}\z", RegexOptions.CultureInvariant);

    // Format of the part after the prefix, per EU member state except Austria. Greece uses EL.
    // Source: the VAT number structure list the European Commission publishes for its VAT
    // number validation service (see ADR 0005).
    private static readonly FrozenDictionary<string, Regex> EuFormats = new Dictionary<string, string>
    {
        ["BE"] = "[01][0-9]{9}",
        ["BG"] = "[0-9]{9,10}",
        ["CY"] = "[0-9]{8}[A-Z]",
        ["CZ"] = "[0-9]{8,10}",
        ["DE"] = "[0-9]{9}",
        ["DK"] = "[0-9]{8}",
        ["EE"] = "[0-9]{9}",
        ["EL"] = "[0-9]{9}",
        ["ES"] = "[0-9A-Z][0-9]{7}[0-9A-Z]",
        ["FI"] = "[0-9]{8}",
        ["FR"] = "[0-9A-HJ-NP-Z]{2}[0-9]{9}",
        ["HR"] = "[0-9]{11}",
        ["HU"] = "[0-9]{8}",
        ["IE"] = "[0-9]{7}[A-W][A-I]?|[0-9][A-Z+*][0-9]{5}[A-W]",
        ["IT"] = "[0-9]{11}",
        ["LT"] = "[0-9]{9}|[0-9]{12}",
        ["LU"] = "[0-9]{8}",
        ["LV"] = "[0-9]{11}",
        ["MT"] = "[0-9]{8}",
        ["NL"] = "[0-9]{9}B[0-9]{2}",
        ["PL"] = "[0-9]{10}",
        ["PT"] = "[0-9]{9}",
        ["RO"] = "[0-9]{2,10}",
        ["SE"] = "[0-9]{12}",
        ["SI"] = "[0-9]{8}",
        ["SK"] = "[0-9]{10}",
    }.ToFrozenDictionary(
        kv => kv.Key,
        kv => new Regex($"^(?:{kv.Value})\\z", RegexOptions.CultureInvariant),
        StringComparer.Ordinal);

    /// <inheritdoc />
    public string Id => RuleIds.VatId;

    /// <inheritdoc />
    public string Description => "Supplier and recipient VAT IDs have a valid format; Austrian VAT IDs also a correct check digit.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        return IdentifierCheck.Combine(
            Id,
            (SupplierField, CheckOne(invoice.Supplier.VatId.Value)),
            (RecipientField, CheckOne(invoice.Recipient.VatId.Value)));
    }

    internal static PartyCheck CheckOne(string? value)
    {
        var id = IdentifierCheck.Normalise(value);
        if (id is null)
        {
            return PartyCheck.Missing;
        }

        if (id.Length < 2 || !char.IsAsciiLetterUpper(id[0]) || !char.IsAsciiLetterUpper(id[1]))
        {
            return PartyCheck.Failed("no country prefix");
        }

        var prefix = id[..2];
        if (prefix == "AT")
        {
            return CheckAustrian(id);
        }

        if (EuFormats.TryGetValue(prefix, out var format))
        {
            return format.IsMatch(id[2..])
                ? PartyCheck.Passed($"{prefix} format checked only")
                : PartyCheck.Failed($"does not match the {prefix} format");
        }

        return PartyCheck.NotApplicable($"VAT ID format of {prefix} not checked");
    }

    private static PartyCheck CheckAustrian(string id)
    {
        if (!AustrianPattern.IsMatch(id))
        {
            return PartyCheck.Failed("does not match the AT format (ATU and 8 digits)");
        }

        return id[10] - '0' == AustrianCheckDigit(id.AsSpan(3, 7))
            ? PartyCheck.Passed("AT check digit correct")
            : PartyCheck.Failed("check digit wrong");
    }

    /// <summary>
    /// Check digit of an Austrian VAT ID from the 7 digits after <c>ATU</c>: digits at odd
    /// positions count as they are, digits at even positions are doubled and their cross sum
    /// counts; the check digit is <c>(10 - (sum + 4) mod 10) mod 10</c>.
    /// </summary>
    internal static int AustrianCheckDigit(ReadOnlySpan<char> sevenDigits)
    {
        if (sevenDigits.Length != 7)
        {
            throw new ArgumentException("Exactly 7 digits are required.", nameof(sevenDigits));
        }

        var sum = 0;
        for (var i = 0; i < 7; i++)
        {
            var digit = sevenDigits[i] - '0';
            if (digit is < 0 or > 9)
            {
                throw new ArgumentException("Only the digits 0-9 are allowed.", nameof(sevenDigits));
            }

            if (i % 2 == 0)
            {
                sum += digit;
            }
            else
            {
                var doubled = digit * 2;
                sum += (doubled / 10) + (doubled % 10);
            }
        }

        return (10 - ((sum + 4) % 10)) % 10;
    }
}
