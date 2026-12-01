namespace InvoiceCheck.Validation;

/// <summary>
/// Currency names and the ISO 4217 code each stands for (amendment of 2026-12-01 in ADR 0007),
/// shared by the source-quote rule (matching a value against its quote) and the mandatory-fields
/// rule (recognising EUR). A plain "Dollar", "Pound" or "Franc" names more than one currency and
/// is deliberately absent. In a quote a name matches only as a whole word, so "Eurozone" does
/// not contain "Euro"; that matching stays in the source-quote rule.
/// Decision: docs/adr/0007-model-proposes-code-decides.md (amendment of 2026-12-01),
/// docs/adr/0019-typed-field-path.md (dependency direction)
/// </summary>
public static class CurrencyNames
{
    /// <summary>Every accepted name with its ISO code, in a fixed order.</summary>
    public static IReadOnlyList<(string Name, string Iso)> All { get; } =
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

    /// <summary>
    /// The ISO 4217 code a currency name stands for (<c>Euro</c> → <c>EUR</c>), compared
    /// case-insensitively against the whole value, or null when the value is not one of the
    /// accepted names. Symbols and codes are not names.
    /// </summary>
    public static string? IsoOf(string value) =>
        All.FirstOrDefault(n => string.Equals(n.Name, value, StringComparison.OrdinalIgnoreCase)).Iso;
}
