using System.Globalization;
using System.Numerics;
using System.Text;
using InvoiceCheck.Domain;
using InvoiceCheck.Validation;
using InvoiceCheck.Validation.Rules;

namespace InvoiceCheck.Tests.Validation;

// Tests for the VAT ID and IBAN rules. No identifier is written out as a literal: every VAT ID
// and IBAN is generated here from invented digits, with check digits computed by the published
// algorithms (Austrian VAT ID check digit, ISO 13616 mod-97). The country codes of the
// "outside the table" cases are user-assigned ISO 3166 codes, which no country has.
// Decision: docs/adr/0005-identifier-rules.md
public class IdentifierRuleTests
{
    private const string Nbsp = " ";

    // ---- generators ----------------------------------------------------------------------

    // Cross sum of 2 × digit, for digit 0-9.
    private static readonly int[] DoubledCrossSum = [0, 2, 4, 6, 8, 1, 3, 5, 7, 9];

    /// <summary>Invented digits: a deterministic sequence that depends on the seed.</summary>
    private static string Digits(int count, int seed)
    {
        var builder = new StringBuilder(count);
        for (var i = 0; i < count; i++)
        {
            builder.Append((char)('0' + (((seed * 7) + (i * 3) + (i * i)) % 10)));
        }

        return builder.ToString();
    }

    /// <summary>"ATU" + the stem + the check digit computed by the published algorithm.</summary>
    private static string AustrianVatId(string stem)
    {
        Assert.Equal(7, stem.Length);
        var sum = 0;
        for (var i = 0; i < 7; i++)
        {
            var digit = stem[i] - '0';
            sum += i % 2 == 0 ? digit : DoubledCrossSum[digit];
        }

        var check = (10 - ((sum + 4) % 10)) % 10;
        return "ATU" + stem + check.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Replaces the digit at <paramref name="index"/> by another digit.</summary>
    private static string ChangeDigit(string value, int index)
    {
        var chars = value.ToCharArray();
        chars[index] = (char)('0' + ((chars[index] - '0' + 3) % 10));
        return new string(chars);
    }

    /// <summary>Country code + check digits computed with mod-97 + the BBAN.</summary>
    private static string Iban(string country, string bban)
    {
        var numeric = new StringBuilder();
        foreach (var c in bban + country + "00")
        {
            numeric.Append(char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(CultureInfo.InvariantCulture));
        }

        var remainder = (int)(BigInteger.Parse(numeric.ToString(), CultureInfo.InvariantCulture) % 97);
        return country + (98 - remainder).ToString("00", CultureInfo.InvariantCulture) + bban;
    }

    /// <summary>An IBAN of the given total length with an invented numeric BBAN.</summary>
    private static string Iban(string country, int length, int seed) => Iban(country, Digits(length - 4, seed));

    private static Extracted<string?> V(string? value, string? quote = null) => new(value, quote);

    private static Invoice WithVatIds(Extracted<string?> supplier, Extracted<string?> recipient) => new([])
    {
        Supplier = new Party { VatId = supplier },
        Recipient = new Party { VatId = recipient },
    };

    private static Invoice WithIbans(Extracted<string?> supplier, Extracted<string?> recipient) => new([])
    {
        Supplier = new Party { Iban = supplier },
        Recipient = new Party { Iban = recipient },
    };

    private static RuleResult VatSupplierOnly(string? value) =>
        new VatIdRule().Check(WithVatIds(V(value), Extracted<string?>.Missing), string.Empty);

    private static RuleResult IbanSupplierOnly(string? value) =>
        new IbanRule().Check(WithIbans(V(value), Extracted<string?>.Missing), string.Empty);

    // ---- rule ids ------------------------------------------------------------------------

    [Fact]
    public void EachRuleIdEqualsItsConstant()
    {
        Assert.Equal(RuleIds.VatId, new VatIdRule().Id);
        Assert.Equal(RuleIds.Iban, new IbanRule().Id);
        Assert.Equal("vat-id", RuleIds.VatId);
        Assert.Equal("iban", RuleIds.Iban);
    }

    [Fact]
    public void ResultsCarryTheRuleId()
    {
        var invoice = new Invoice([]);

        Assert.Equal(RuleIds.VatId, new VatIdRule().Check(invoice, string.Empty).RuleId);
        Assert.Equal(RuleIds.Iban, new IbanRule().Check(invoice, string.Empty).RuleId);
    }

    // ---- Austrian VAT IDs ----------------------------------------------------------------

    // Invented 7-digit stems; the check digit is computed in the test.
    public static TheoryData<string> AustrianStems => ["1029384", "5647382", "9081726", "3141592", "7000001", "2468013"];

    [Theory]
    [MemberData(nameof(AustrianStems))]
    public void AustrianVatIdWithCorrectCheckDigitPasses(string stem)
    {
        var result = VatSupplierOnly(AustrianVatId(stem));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Contains("Supplier.VatId: AT check digit correct", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("format checked only", result.Reason, StringComparison.Ordinal);
    }

    // One digit changed: positions 3-9 are the stem (odd and even positions), 10 the check digit.
    public static TheoryData<string, int> AustrianOneDigitChanged => new()
    {
        { "1029384", 3 },
        { "5647382", 4 },
        { "9081726", 5 },
        { "3141592", 6 },
        { "7000001", 9 },
        { "2468013", 10 },
    };

    [Theory]
    [MemberData(nameof(AustrianOneDigitChanged))]
    public void AustrianVatIdWithOneDigitChangedFails(string stem, int index)
    {
        var invalid = ChangeDigit(AustrianVatId(stem), index);

        var result = VatSupplierOnly(invalid);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.VatId: check digit wrong.", result.Reason);
        Assert.Equal("Supplier.VatId", result.Field);
    }

    public static TheoryData<string> AustrianWrongPattern => new()
    {
        "ATU" + Digits(7, 1),        // one digit short
        "ATU" + Digits(9, 2),        // one digit too many
        "AT" + Digits(8, 3),         // AT without U is a failed Austrian pattern, not a missing prefix
        "ATX" + Digits(8, 4),
        "ATU" + Digits(4, 5) + "A" + Digits(3, 6),
    };

    [Theory]
    [MemberData(nameof(AustrianWrongPattern))]
    public void AustrianVatIdWithWrongPatternFails(string value)
    {
        var result = VatSupplierOnly(value);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Contains("does not match the AT format", result.Reason, StringComparison.Ordinal);
    }

    // ---- other EU VAT IDs ----------------------------------------------------------------

    public static TheoryData<string> OtherEuVatIds => new()
    {
        "DE" + Digits(9, 1),
        "EL" + Digits(9, 2),
        "NL" + Digits(9, 3) + "B" + Digits(2, 4),
        "FR" + Digits(11, 5),
        "IE" + Digits(7, 6) + "W",
        "BE0" + Digits(9, 7),
        "ES" + "X" + Digits(7, 8) + "Z",
    };

    [Theory]
    [MemberData(nameof(OtherEuVatIds))]
    public void OtherEuVatIdWithCorrectFormatPassesFormatCheckedOnly(string value)
    {
        var result = VatSupplierOnly(value);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Contains($"{value[..2]} format checked only", result.Reason, StringComparison.Ordinal);
    }

    public static TheoryData<string> OtherEuVatIdsWithWrongFormat => new()
    {
        "DE" + Digits(8, 1),
        "EL" + Digits(10, 2),
        "NL" + Digits(9, 3) + "X" + Digits(2, 4),
        "BE2" + Digits(9, 5),
    };

    [Theory]
    [MemberData(nameof(OtherEuVatIdsWithWrongFormat))]
    public void OtherEuVatIdWithWrongFormatFails(string value)
    {
        var result = VatSupplierOnly(value);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal($"Supplier.VatId: does not match the {value[..2]} format.", result.Reason);
    }

    // ---- prefixes outside the EU and missing prefixes ------------------------------------

    [Theory]
    [InlineData("CH")] // not an EU member state
    [InlineData("GR")] // Greece prints EL; GR is not a VAT ID prefix
    [InlineData("XI")] // not an EU member state prefix
    [InlineData("QZ")] // user-assigned code, no country
    public void NonEuPrefixIsNotApplicableAndNamesThePrefix(string prefix)
    {
        var result = VatSupplierOnly(prefix + Digits(9, 4));

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Contains($"VAT ID format of {prefix} not checked", result.Reason, StringComparison.Ordinal);
        Assert.Null(result.Field);
    }

    public static TheoryData<string> WithoutLetterPrefix => new()
    {
        Digits(9, 1),
        "U" + Digits(8, 2),
        "1A" + Digits(8, 3),
        "A",
    };

    [Theory]
    [MemberData(nameof(WithoutLetterPrefix))]
    public void VatIdWithoutLetterPrefixFails(string value)
    {
        var result = VatSupplierOnly(value);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.VatId: no country prefix.", result.Reason);
        Assert.Equal("Supplier.VatId", result.Field);
    }

    // ---- IBAN ----------------------------------------------------------------------------

    public static TheoryData<string> ValidIbans => new()
    {
        Iban("AT", 20, 1),
        Iban("DE", 22, 2),
        Iban("FR", 27, 3),
        Iban("NO", 15, 4),
        Iban("MT", 31, 5),
        Iban("NL", "QZXW" + Digits(10, 6)),
        Iban("GR", 27, 7),
    };

    [Theory]
    [MemberData(nameof(ValidIbans))]
    public void IbanOfTableCountryWithCorrectChecksumAndLengthPasses(string iban)
    {
        var result = IbanSupplierOnly(iban);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Contains("Supplier.Iban: checksum and length correct", result.Reason, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> InvalidIbans => new()
    {
        { ChangeDigit(Iban("AT", 20, 1), 10), "checksum wrong" },
        { ChangeDigit(Iban("DE", 22, 2), 21), "checksum wrong" },
        { ChangeDigit(Iban("FR", 27, 3), 2), "checksum wrong" },
        { Iban("DE", 21, 4), "length 21 wrong for DE (expected 22)" },
        { Iban("NL", 19, 5), "length 19 wrong for NL (expected 18)" },
        { Iban("QZ", 14, 6), "length 14 outside 15 to 34" },
        { Iban("QZ", 35, 7), "length 35 outside 15 to 34" },
        { "DEAB" + Digits(18, 8), "not an IBAN" },
        { Digits(22, 9), "not an IBAN" },
        { ChangeDigit(Iban("QZ", 24, 10), 12), "checksum wrong" },
    };

    [Theory]
    [MemberData(nameof(InvalidIbans))]
    public void InvalidIbanFails(string iban, string expected)
    {
        var result = IbanSupplierOnly(iban);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.StartsWith("Supplier.Iban: " + expected, result.Reason, StringComparison.Ordinal);
        Assert.Equal("Supplier.Iban", result.Field);
    }

    [Theory]
    [InlineData("QZ", 24)]
    [InlineData("XA", 15)]
    [InlineData("XZ", 34)]
    public void IbanOfCountryOutsideTablePassesOnMod97WithLengthNotChecked(string country, int length)
    {
        var result = IbanSupplierOnly(Iban(country, length, length));

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Contains($"checksum correct, length not checked for {country}", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void EuIbanOfWrongLengthFailsEvenWithCorrectChecksum()
    {
        var iban = Iban("AT", 21, 3);

        var result = IbanSupplierOnly(iban);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Supplier.Iban: length 21 wrong for AT (expected 20).", result.Reason);
    }

    // ---- normalisation (both rules) ------------------------------------------------------

    /// <summary>Lower-case, with a space, a non-breaking space, a hyphen and a dot.</summary>
    private static string Scramble(string value) =>
        (value[..4] + " " + value[4..7] + Nbsp + value[7..9] + "-" + value[9..10] + "." + value[10..]).ToLowerInvariant();

    [Fact]
    public void VatIdWithSpacesLowerCaseAndNonBreakingSpaceIsNormalised()
    {
        var raw = Scramble(AustrianVatId("5647382"));
        Assert.Contains(Nbsp, raw, StringComparison.Ordinal);
        Assert.Contains("atu", raw, StringComparison.Ordinal);

        var result = VatSupplierOnly(raw);

        Assert.Equal(RuleStatus.Pass, result.Status);
    }

    [Fact]
    public void IbanWithSpacesLowerCaseAndNonBreakingSpaceIsNormalised()
    {
        var raw = Scramble(Iban("NL", "QZXW" + Digits(10, 6)));
        Assert.Contains(Nbsp, raw, StringComparison.Ordinal);
        Assert.Contains("nl", raw, StringComparison.Ordinal);

        var result = IbanSupplierOnly(raw);

        Assert.Equal(RuleStatus.Pass, result.Status);
    }

    // ---- two parties, one result ---------------------------------------------------------

    [Fact]
    public void VatIdSupplierValidRecipientInvalidFailsNamingOnlyTheRecipient()
    {
        var invoice = WithVatIds(V(AustrianVatId("1029384")), V(ChangeDigit(AustrianVatId("9081726"), 6)));

        var result = new VatIdRule().Check(invoice, string.Empty);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Recipient.VatId", result.Field);
        Assert.Equal(["Recipient.VatId"], result.Fields);
        Assert.Equal("Recipient.VatId: check digit wrong.", result.Reason);
        Assert.DoesNotContain("Supplier", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void IbanSupplierValidRecipientInvalidFailsNamingOnlyTheRecipient()
    {
        var invoice = WithIbans(V(Iban("DE", 22, 2)), V(ChangeDigit(Iban("AT", 20, 1), 8)));

        var result = new IbanRule().Check(invoice, string.Empty);

        Assert.Equal(RuleStatus.Fail, result.Status);
        Assert.Equal("Recipient.Iban", result.Field);
        Assert.Equal(["Recipient.Iban"], result.Fields);
        Assert.Equal("Recipient.Iban: checksum wrong.", result.Reason);
        Assert.DoesNotContain("Supplier", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void BothPartiesFailingAreNamedAndFieldIsTheSupplier()
    {
        var vat = new VatIdRule().Check(WithVatIds(V(Digits(9, 1)), V("DE" + Digits(8, 2))), string.Empty);
        var iban = new IbanRule().Check(WithIbans(V(Iban("DE", 21, 1)), V(Digits(20, 2))), string.Empty);

        Assert.Equal(RuleStatus.Fail, vat.Status);
        Assert.Equal("Supplier.VatId", vat.Field);
        Assert.Equal(["Supplier.VatId", "Recipient.VatId"], vat.Fields);
        Assert.Equal("Supplier.VatId: no country prefix; Recipient.VatId: does not match the DE format.", vat.Reason);
        Assert.Equal(RuleStatus.Fail, iban.Status);
        Assert.Equal("Supplier.Iban", iban.Field);
        Assert.Equal(["Supplier.Iban", "Recipient.Iban"], iban.Fields);
        Assert.Contains("Recipient.Iban: not an IBAN", iban.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void PassReasonNamesWhatWasCheckedPerParty()
    {
        var vat = new VatIdRule().Check(WithVatIds(V(AustrianVatId("3141592")), V("DE" + Digits(9, 3))), string.Empty);
        var iban = new IbanRule().Check(WithIbans(V(Iban("AT", 20, 3)), V(Iban("QZ", 20, 4))), string.Empty);

        Assert.Equal(RuleStatus.Pass, vat.Status);
        Assert.Equal("Supplier.VatId: AT check digit correct; Recipient.VatId: DE format checked only.", vat.Reason);
        Assert.Null(vat.Field);
        Assert.Empty(vat.Fields);
        Assert.Equal(RuleStatus.Pass, iban.Status);
        Assert.Equal("Supplier.Iban: checksum and length correct; Recipient.Iban: checksum correct, length not checked for QZ.", iban.Reason);
        Assert.Empty(iban.Fields);
    }

    [Fact]
    public void VatIdPassingAndNotApplicablePartyPasses()
    {
        var result = new VatIdRule().Check(WithVatIds(V("CH" + Digits(9, 1)), V(AustrianVatId("7000001"))), string.Empty);

        Assert.Equal(RuleStatus.Pass, result.Status);
        Assert.Equal("Supplier.VatId: VAT ID format of CH not checked; Recipient.VatId: AT check digit correct.", result.Reason);
    }

    // ---- missing values ------------------------------------------------------------------

    // Missing forms: Extracted.Missing, a null value with a quote, empty, whitespace-only
    // (including a non-breaking space), and only characters that normalisation removes.
    public static TheoryData<int> MissingForms => [0, 1, 2, 3, 4];

    private static Extracted<string?> MissingForm(int form) => form switch
    {
        0 => Extracted<string?>.Missing,
        1 => V(null, "a quote without a value"),
        2 => V(string.Empty),
        3 => V("  \t" + Nbsp + " "),
        _ => V(" - . "),
    };

    [Theory]
    [MemberData(nameof(MissingForms))]
    public void BothMissingIsNotApplicable(int form)
    {
        var vat = new VatIdRule().Check(WithVatIds(MissingForm(form), MissingForm(form)), string.Empty);
        var iban = new IbanRule().Check(WithIbans(MissingForm(form), MissingForm(form)), string.Empty);

        Assert.Equal(RuleStatus.NotApplicable, vat.Status);
        Assert.Equal("Supplier.VatId: missing; Recipient.VatId: missing.", vat.Reason);
        Assert.Null(vat.Field);
        Assert.Equal(RuleStatus.NotApplicable, iban.Status);
        Assert.Equal("Supplier.Iban: missing; Recipient.Iban: missing.", iban.Reason);
        Assert.Null(iban.Field);
    }

    [Theory]
    [MemberData(nameof(MissingForms))]
    public void OneMissingAndTheOtherValidPasses(int form)
    {
        var vatSupplierMissing = new VatIdRule().Check(WithVatIds(MissingForm(form), V(AustrianVatId("2468013"))), string.Empty);
        var vatRecipientMissing = new VatIdRule().Check(WithVatIds(V("DE" + Digits(9, 5)), MissingForm(form)), string.Empty);
        var ibanSupplierMissing = new IbanRule().Check(WithIbans(MissingForm(form), V(Iban("DE", 22, 5))), string.Empty);
        var ibanRecipientMissing = new IbanRule().Check(WithIbans(V(Iban("AT", 20, 6)), MissingForm(form)), string.Empty);

        Assert.Equal(RuleStatus.Pass, vatSupplierMissing.Status);
        Assert.Contains("Supplier.VatId: missing", vatSupplierMissing.Reason, StringComparison.Ordinal);
        Assert.Equal(RuleStatus.Pass, vatRecipientMissing.Status);
        Assert.Equal(RuleStatus.Pass, ibanSupplierMissing.Status);
        Assert.Equal(RuleStatus.Pass, ibanRecipientMissing.Status);
        Assert.Contains("Recipient.Iban: missing", ibanRecipientMissing.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingAndNonEuPrefixIsNotApplicable()
    {
        var result = new VatIdRule().Check(WithVatIds(Extracted<string?>.Missing, V("CH" + Digits(9, 1))), string.Empty);

        Assert.Equal(RuleStatus.NotApplicable, result.Status);
        Assert.Equal("Supplier.VatId: missing; Recipient.VatId: VAT ID format of CH not checked.", result.Reason);
    }

    // ---- reasons carry no raw value and no quote -----------------------------------------

    [Fact]
    public void ReasonsNeverContainTheRawValueOrTheQuote()
    {
        const string Quote = "quoted passage from the invoice";
        string[] vatValues = [Scramble(AustrianVatId("1029384")), Scramble(ChangeDigit(AustrianVatId("1029384"), 4)), "de " + Digits(8, 1), "ch " + Digits(9, 1), "#"];
        string[] ibanValues = [Scramble(Iban("DE", 22, 1)), Scramble(Iban("DE", 21, 1)), Scramble(ChangeDigit(Iban("QZ", 22, 2), 9)), "abc"];

        var reasons = vatValues
            .Select(v => (v, new VatIdRule().Check(WithVatIds(V(v, Quote), V(v, Quote)), string.Empty).Reason))
            .Concat(ibanValues.Select(v => (v, new IbanRule().Check(WithIbans(V(v, Quote), V(v, Quote)), string.Empty).Reason)));

        Assert.All(reasons, x =>
        {
            Assert.DoesNotContain(x.v, x.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain(Quote, x.Reason, StringComparison.Ordinal);
        });
    }

    // ---- culture -------------------------------------------------------------------------

    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")] // upper-casing "i" must not produce a dotted capital I
    public void ResultsAreCultureIndependent(string cultureName)
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);

            var irish = VatSupplierOnly(("IE" + Digits(7, 3) + "W").ToLowerInvariant());
            var iban = IbanSupplierOnly(Iban("IT", "Q" + Digits(22, 4)).ToLowerInvariant());
            var wrongLength = IbanSupplierOnly(Iban("DE", 21, 4));

            Assert.Equal(RuleStatus.Pass, irish.Status);
            Assert.Equal("Supplier.VatId: IE format checked only; Recipient.VatId: missing.", irish.Reason);
            Assert.Equal(RuleStatus.Pass, iban.Status);
            Assert.Equal("Supplier.Iban: length 21 wrong for DE (expected 22).", wrongLength.Reason);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }
}
