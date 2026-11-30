namespace InvoiceCheck.Domain;

/// <summary>
/// A value extracted from the invoice text, together with the passage it came from.
/// The type argument is always the nullable form (<c>Extracted&lt;string?&gt;</c>,
/// <c>Extracted&lt;decimal?&gt;</c>, <c>Extracted&lt;DateOnly?&gt;</c>), so a missing value is
/// <c>null</c> for reference and value types alike.
/// Decision: docs/adr/0003-invoice-model-and-rule-contract.md
/// </summary>
/// <param name="Value">The extracted value, or <c>null</c> when nothing was extracted.</param>
/// <param name="SourceQuote">The passage of the invoice text the value came from, or <c>null</c>.</param>
public sealed record Extracted<T>(T? Value, string? SourceQuote)
{
    /// <summary>A value that was not extracted: no value, no quote.</summary>
    public static Extracted<T> Missing { get; } = new(default, null);

    /// <summary><c>true</c> when a value was extracted.</summary>
    public bool HasValue => Value is not null;
}
