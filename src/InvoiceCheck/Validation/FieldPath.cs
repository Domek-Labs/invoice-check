using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace InvoiceCheck.Validation;

/// <summary>
/// One field path of an invoice, typed: a top-level value (<c>Number</c>), a party field
/// (<c>Supplier.Name</c>), a line-item field (<c>LineItems[2].NetAmount</c>) or a tax-line field
/// (<c>TaxBreakdown[1].Rate</c>), indices 1-based. Two further shapes name a requirement rather
/// than a value, and only the mandatory-fields rule reports them: a bare collection
/// (<c>LineItems</c>, <c>TaxBreakdown</c>) and <c>TaxRate</c>. This type is the one place that
/// builds and takes apart the string form; <see cref="ToString"/> gives exactly that form, and
/// the string form stays the public contract (<see cref="InvoiceValue.Path"/>,
/// <see cref="RuleResult.Field"/>, the JSON and CSV downloads).
/// Decision: docs/adr/0019-typed-field-path.md, docs/adr/0007-model-proposes-code-decides.md
/// (path notation)
/// </summary>
public sealed record FieldPath
{
    /// <summary>Top-level name of the supplier's fields.</summary>
    public const string SupplierName = "Supplier";

    /// <summary>Top-level name of the recipient's fields.</summary>
    public const string RecipientName = "Recipient";

    /// <summary>Top-level name of the line items.</summary>
    public const string LineItemsName = "LineItems";

    /// <summary>Top-level name of the tax lines.</summary>
    public const string TaxBreakdownName = "TaxBreakdown";

    /// <summary>The small-invoice "tax rate" requirement, met by any tax-line rate or line-item tax rate.</summary>
    public const string TaxRateName = "TaxRate";

    private static readonly string[] ValueNames =
        ["Number", "IssueDate", "Currency", "TaxExemptionNote", "NetTotal", "TaxTotal", "GrossTotal"];

    private static readonly string[] PartyFields = ["Name", "Address", "VatId", "Iban"];

    private static readonly string[] LineItemFields = ["Description", "Quantity", "Unit", "UnitPrice", "NetAmount", "TaxRate"];

    private static readonly string[] TaxLineFields = ["Rate", "Net", "Tax"];

    private FieldPath(string section, int? index, string? field)
    {
        Section = section;
        Index = index;
        Field = field;
    }

    /// <summary>The top-level name: <c>Number</c>, <c>Supplier</c>, <c>LineItems</c>, ….</summary>
    public string Section { get; }

    /// <summary>The 1-based index of a line item or tax line, or <c>null</c>.</summary>
    public int? Index { get; }

    /// <summary>The field after the dot (<c>Name</c>, <c>NetAmount</c>, …), or <c>null</c>.</summary>
    public string? Field { get; }

    /// <summary>The bare line-item collection, <c>LineItems</c>: no line item at all.</summary>
    public static FieldPath LineItems { get; } = new(LineItemsName, null, null);

    /// <summary>The bare tax-line collection, <c>TaxBreakdown</c>: no tax line at all.</summary>
    public static FieldPath TaxBreakdown { get; } = new(TaxBreakdownName, null, null);

    /// <summary>The small-invoice tax rate requirement, <c>TaxRate</c>.</summary>
    public static FieldPath TaxRate { get; } = new(TaxRateName, null, null);

    /// <summary><c>true</c> for a <c>Supplier.*</c> or <c>Recipient.*</c> path.</summary>
    public bool IsParty => Section is SupplierName or RecipientName;

    /// <summary><c>true</c> for a <c>LineItems[i].*</c> path.</summary>
    public bool IsLineItem => Section == LineItemsName && Index is not null;

    /// <summary><c>true</c> for a <c>TaxBreakdown[i].*</c> path.</summary>
    public bool IsTaxLine => Section == TaxBreakdownName && Index is not null;

    /// <summary>
    /// A top-level value: <c>Number</c>, <c>IssueDate</c>, <c>Currency</c>,
    /// <c>TaxExemptionNote</c>, <c>NetTotal</c>, <c>TaxTotal</c> or <c>GrossTotal</c>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="name"/> is none of these.</exception>
    public static FieldPath Value(string name) =>
        ValueNames.Contains(name, StringComparer.Ordinal)
            ? new(name, null, null)
            : throw new ArgumentException($"Unknown top-level value {name}.", nameof(name));

    /// <summary>A supplier field, <c>Supplier.&lt;field&gt;</c>.</summary>
    public static FieldPath Supplier(string field) => Party(SupplierName, field);

    /// <summary>A recipient field, <c>Recipient.&lt;field&gt;</c>.</summary>
    public static FieldPath Recipient(string field) => Party(RecipientName, field);

    /// <summary>A party field, <c>&lt;party&gt;.&lt;field&gt;</c>; the party is <c>Supplier</c> or <c>Recipient</c>.</summary>
    /// <exception cref="ArgumentException">Unknown party or field.</exception>
    public static FieldPath Party(string party, string field)
    {
        if (party is not (SupplierName or RecipientName))
        {
            throw new ArgumentException($"Unknown party {party}.", nameof(party));
        }

        return PartyFields.Contains(field, StringComparer.Ordinal)
            ? new(party, null, field)
            : throw new ArgumentException($"Unknown party field {field}.", nameof(field));
    }

    /// <summary>A line-item field, <c>LineItems[&lt;index&gt;].&lt;field&gt;</c>, 1-based.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is below 1.</exception>
    /// <exception cref="ArgumentException">Unknown field.</exception>
    public static FieldPath LineItem(int index, string field) => Indexed(LineItemsName, LineItemFields, index, field);

    /// <summary>A tax-line field, <c>TaxBreakdown[&lt;index&gt;].&lt;field&gt;</c>, 1-based.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is below 1.</exception>
    /// <exception cref="ArgumentException">Unknown field.</exception>
    public static FieldPath TaxLine(int index, string field) => Indexed(TaxBreakdownName, TaxLineFields, index, field);

    private static FieldPath Indexed(string section, string[] fields, int index, string field)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(index, 1);
        return fields.Contains(field, StringComparer.Ordinal)
            ? new(section, index, field)
            : throw new ArgumentException($"Unknown {section} field {field}.", nameof(field));
    }

    /// <summary>
    /// The string form: <c>Number</c>, <c>Supplier.Name</c>, <c>LineItems[2].NetAmount</c>,
    /// <c>TaxBreakdown[1].Rate</c>, <c>LineItems</c>, <c>TaxBreakdown</c> or <c>TaxRate</c>.
    /// The index is written in invariant culture.
    /// </summary>
    public override string ToString() => (Index, Field) switch
    {
        (null, null) => Section,
        (null, { } field) => $"{Section}.{field}",
        ({ } index, { } field) => $"{Section}[{index.ToString(CultureInfo.InvariantCulture)}].{field}",
        _ => throw new InvalidOperationException("An indexed path always has a field."),
    };

    /// <summary>
    /// Reads the string form exactly as <see cref="ToString"/> writes it. Rejected: <c>null</c>,
    /// an unknown top-level name or field, an index of 0, with a leading zero, a sign or
    /// non-ASCII digits, a missing bracket, dot or field, and any whitespace. A rejected string
    /// never throws.
    /// </summary>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out FieldPath? path)
    {
        path = text is null ? null : Read(text);
        return path is not null;
    }

    /// <summary>Like <see cref="TryParse"/>, but throws for a rejected string.</summary>
    /// <exception cref="FormatException"><paramref name="text"/> is not a field path.</exception>
    public static FieldPath Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Read(text) ?? throw new FormatException($"Not a field path: {text}.");
    }

    private static FieldPath? Read(string text)
    {
        if (text is LineItemsName)
        {
            return LineItems;
        }

        if (text is TaxBreakdownName)
        {
            return TaxBreakdown;
        }

        if (text is TaxRateName)
        {
            return TaxRate;
        }

        if (ValueNames.Contains(text, StringComparer.Ordinal))
        {
            return new(text, null, null);
        }

        var bracket = text.IndexOf('[', StringComparison.Ordinal);
        if (bracket < 0)
        {
            var dot = text.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0)
            {
                return null;
            }

            var party = text[..dot];
            var field = text[(dot + 1)..];
            return party is SupplierName or RecipientName && PartyFields.Contains(field, StringComparer.Ordinal)
                ? new(party, null, field)
                : null;
        }

        var section = text[..bracket];
        var fields = section switch
        {
            LineItemsName => LineItemFields,
            TaxBreakdownName => TaxLineFields,
            _ => null,
        };
        var close = text.IndexOf("].", bracket, StringComparison.Ordinal);
        if (fields is null || close < 0)
        {
            return null;
        }

        var digits = text[(bracket + 1)..close];
        var indexField = text[(close + 2)..];
        if (digits.Length == 0
            || digits[0] == '0'
            || !digits.All(char.IsAsciiDigit)
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || !fields.Contains(indexField, StringComparer.Ordinal))
        {
            return null;
        }

        return new(section, index, indexField);
    }
}
