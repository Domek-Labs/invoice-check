using System.Globalization;

namespace InvoiceCheck.Validation.Rules;

/// <summary>
/// The arithmetic shared by every arithmetic rule: one rounding point, one tolerance, one
/// culture-independent format.
/// Decision: docs/adr/0004-arithmetic-rules.md
/// </summary>
internal static class Amounts
{
    /// <summary>Largest absolute difference between a computed and a found amount that still passes.</summary>
    public const decimal Tolerance = 0.01m;

    /// <summary>Rounds a computed amount to two decimals, midpoints away from zero.</summary>
    public static decimal Round(decimal computed) => Math.Round(computed, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// <c>true</c> when the rounded computed amount and the found amount differ by at most
    /// <see cref="Tolerance"/>. The found amount is compared as printed, never rounded.
    /// </summary>
    public static bool Matches(decimal computed, decimal found) => Math.Abs(Round(computed) - found) <= Tolerance;

    /// <summary>Formats an amount with two decimals and a dot, whatever the current culture.</summary>
    public static string Format(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"expected 120.00, found 121.00" — the expected value is the rounded computed one.</summary>
    public static string ExpectedFound(decimal computed, decimal found) => $"expected {Format(Round(computed))}, found {Format(found)}";

    /// <summary>"1 line" / "3 lines".</summary>
    public static string Count(int n, string singular) => n == 1 ? $"1 {singular}" : $"{n} {singular}s";

    /// <summary>Joins missing input names: "quantity", "quantity and unit price", "a, b and c".</summary>
    public static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        0 => string.Empty,
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
