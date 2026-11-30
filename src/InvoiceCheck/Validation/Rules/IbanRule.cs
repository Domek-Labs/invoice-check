using System.Collections.Frozen;
using System.Text.RegularExpressions;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// IBANs of supplier and recipient: ISO 13616 structure, length 15–34 and mod-97 = 1; for EU/EEA
/// countries the length must also match the country table, for other country codes the reason
/// says the length was not checked. National BBAN check digits are not checked. One result for
/// both parties; <c>Field</c> of a Fail is <c>Supplier.Iban</c> or <c>Recipient.Iban</c>.
/// Decision: docs/adr/0005-identifier-rules.md
/// </summary>
public sealed class IbanRule : IValidationRule
{
    private const int MinLength = 15;
    private const int MaxLength = 34;

    private static readonly string SupplierField = $"{nameof(Invoice.Supplier)}.{nameof(Party.Iban)}";
    private static readonly string RecipientField = $"{nameof(Invoice.Recipient)}.{nameof(Party.Iban)}";

    private static readonly Regex Structure = new(@"^[A-Z]{2}[0-9]{2}[A-Z0-9]+\z", RegexOptions.CultureInvariant);

    // IBAN length per EU/EEA country. Source: the IBAN registry of the ISO 13616 registration
    // authority (see ADR 0005).
    private static readonly FrozenDictionary<string, int> Lengths = new Dictionary<string, int>
    {
        ["AT"] = 20,
        ["BE"] = 16,
        ["BG"] = 22,
        ["CY"] = 28,
        ["CZ"] = 24,
        ["DE"] = 22,
        ["DK"] = 18,
        ["EE"] = 20,
        ["ES"] = 24,
        ["FI"] = 18,
        ["FR"] = 27,
        ["GR"] = 27,
        ["HR"] = 21,
        ["HU"] = 28,
        ["IE"] = 22,
        ["IS"] = 26,
        ["IT"] = 27,
        ["LI"] = 21,
        ["LT"] = 20,
        ["LU"] = 20,
        ["LV"] = 21,
        ["MT"] = 31,
        ["NL"] = 18,
        ["NO"] = 15,
        ["PL"] = 28,
        ["PT"] = 25,
        ["RO"] = 24,
        ["SE"] = 24,
        ["SI"] = 19,
        ["SK"] = 24,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Id => RuleIds.Iban;

    /// <inheritdoc />
    public string Description => "Supplier and recipient IBANs have a correct checksum and, for EU/EEA countries, the correct length.";

    /// <inheritdoc />
    public RuleResult Check(Invoice invoice, string sourceText)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        return IdentifierCheck.Combine(
            Id,
            (SupplierField, CheckOne(invoice.Supplier.Iban.Value)),
            (RecipientField, CheckOne(invoice.Recipient.Iban.Value)));
    }

    internal static PartyCheck CheckOne(string? value)
    {
        var iban = IdentifierCheck.Normalise(value);
        if (iban is null)
        {
            return PartyCheck.Missing;
        }

        if (!Structure.IsMatch(iban))
        {
            return PartyCheck.Failed("not an IBAN (expected a 2-letter country code, 2 check digits and letters or digits)");
        }

        if (iban.Length is < MinLength or > MaxLength)
        {
            return PartyCheck.Failed($"length {iban.Length} outside {MinLength} to {MaxLength}");
        }

        var country = iban[..2];
        if (Lengths.TryGetValue(country, out var length))
        {
            if (iban.Length != length)
            {
                return PartyCheck.Failed($"length {iban.Length} wrong for {country} (expected {length})");
            }

            return Mod97(iban) == 1
                ? PartyCheck.Passed("checksum and length correct")
                : PartyCheck.Failed("checksum wrong");
        }

        return Mod97(iban) == 1
            ? PartyCheck.Passed($"checksum correct, length not checked for {country}")
            : PartyCheck.Failed("checksum wrong");
    }

    /// <summary>
    /// ISO 13616 mod-97 of the rearranged IBAN: the first four characters moved to the end,
    /// letters replaced by 10–35. Expects upper-case letters and digits only.
    /// </summary>
    internal static int Mod97(string iban)
    {
        var remainder = 0;
        for (var i = 0; i < iban.Length; i++)
        {
            var c = iban[(i + 4) % iban.Length];
            remainder = c is >= '0' and <= '9'
                ? ((remainder * 10) + (c - '0')) % 97
                : ((remainder * 100) + (c - 'A' + 10)) % 97;
        }

        return remainder;
    }
}
