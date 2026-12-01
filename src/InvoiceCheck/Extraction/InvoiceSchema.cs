using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using InvoiceCheck.Domain;

namespace InvoiceCheck.Extraction;

/// <summary>
/// Outcome of mapping a model answer to an <see cref="Invoice"/>: either the invoice or the
/// reason the answer is unreadable, never both.
/// </summary>
/// <param name="Invoice">The mapped invoice, or <c>null</c> when the answer is unreadable.</param>
/// <param name="UnreadableReason">The first schema violation (JSON path and what was expected), or <c>null</c>.</param>
public sealed record InvoiceParseResult(Invoice? Invoice, string? UnreadableReason);

/// <summary>
/// The JSON schema the model answers in, built from the domain records (ADR 0003), and the
/// mapping of an answer back to an <see cref="Invoice"/>.
/// <para>
/// Schema: every <see cref="Extracted{T}"/> is an object
/// <c>{ "value": &lt;T or null&gt;, "sourceQuote": &lt;string or null&gt; }</c> that may itself be
/// <c>null</c>; a party is an object or <c>null</c>; money, quantities and rates are JSON numbers, the issue date is a string
/// <c>yyyy-MM-dd</c>, lists are arrays (or <c>null</c>). Every property is required and
/// nullable, and every object has <c>additionalProperties: false</c> (strict structured output).
/// Property names are the camel-cased C# property names.
/// </para>
/// <para>
/// Mapping: an absent property, an unknown property, a duplicate property, a wrong type, a date
/// not in <c>yyyy-MM-dd</c> or a number outside the <see cref="decimal"/> range makes the answer
/// unreadable; the reason names the first problem with its JSON path (indices 0-based) and never
/// contains model content. A <c>null</c> object becomes <see cref="Extracted{T}.Missing"/> (a
/// <c>null</c> party <see cref="Party.Empty"/>), a
/// <c>null</c> value a <c>null</c> <see cref="Extracted{T}.Value"/>, a <c>null</c> list an empty
/// list. Problems are reported in schema order; within one object the declared properties come
/// first, then unknown ones. Culture-independent.
/// </para>
/// Decision: docs/adr/0011-extraction-pipeline.md, docs/adr/0003-invoice-model-and-rule-contract.md
/// (amendments of 2026-12-01: tax exemption note, unit)
/// </summary>
public static class InvoiceSchema
{
    private const string ValueProperty = "value";
    private const string QuoteProperty = "sourceQuote";
    private const string DateFormat = "yyyy-MM-dd";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    // Names of the JSON properties, derived from the domain records' property names.
    private static readonly string[] PartyProperties =
        [Name(nameof(Party.Name)), Name(nameof(Party.Address)), Name(nameof(Party.VatId)), Name(nameof(Party.Iban))];

    private static readonly string[] LineItemProperties =
    [
        Name(nameof(LineItem.Description)), Name(nameof(LineItem.Quantity)), Name(nameof(LineItem.Unit)),
        Name(nameof(LineItem.UnitPrice)),
        Name(nameof(LineItem.NetAmount)), Name(nameof(LineItem.TaxRate)),
    ];

    private static readonly string[] TaxLineProperties =
        [Name(nameof(TaxLine.Rate)), Name(nameof(TaxLine.Net)), Name(nameof(TaxLine.Tax))];

    private static readonly string[] InvoiceProperties =
    [
        Name(nameof(Invoice.Number)), Name(nameof(Invoice.IssueDate)), Name(nameof(Invoice.Supplier)),
        Name(nameof(Invoice.Recipient)), Name(nameof(Invoice.Currency)), Name(nameof(Invoice.TaxExemptionNote)),
        Name(nameof(Invoice.LineItems)),
        Name(nameof(Invoice.TaxBreakdown)), Name(nameof(Invoice.NetTotal)), Name(nameof(Invoice.TaxTotal)),
        Name(nameof(Invoice.GrossTotal)),
    ];

    private static readonly Lazy<string> Cached = new(Build);

    /// <summary>The schema, built once per process; equal to <see cref="Build"/>.</summary>
    public static string Json => Cached.Value;

    /// <summary>
    /// Builds the schema as compact JSON. Deterministic: every call returns the same string.
    /// </summary>
    public static string Build()
    {
        var party = StrictObject(PartyProperties, [Text(), Text(), Text(), Text()], nullable: true);
        var lineItem = StrictObject(LineItemProperties, [Text(), Number(), Text(), Number(), Number(), Number()]);
        var taxLine = StrictObject(TaxLineProperties, [Number(), Number(), Number()]);

        var root = StrictObject(
            InvoiceProperties,
            [
                Text(), Date(), party.DeepClone(), party.DeepClone(), Text(), Text(),
                NullableArray(lineItem), NullableArray(taxLine), Number(), Number(), Number(),
            ]);
        return root.ToJsonString(Compact);
    }

    /// <summary>
    /// Maps a model answer to an <see cref="Invoice"/>. Never throws for a malformed answer;
    /// returns its reason instead.
    /// </summary>
    public static InvoiceParseResult Parse(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(answer);
        }
        catch (JsonException)
        {
            return new InvoiceParseResult(null, "$: the answer is not valid JSON");
        }

        using (document)
        {
            try
            {
                return new InvoiceParseResult(ReadInvoice(document.RootElement), null);
            }
            catch (SchemaViolation violation)
            {
                return new InvoiceParseResult(null, violation.Message);
            }
        }
    }

    private static string Name(string clrName) => JsonNamingPolicy.CamelCase.ConvertName(clrName);

    // ---- schema ------------------------------------------------------------------------------

    private static JsonObject StrictObject(string[] names, JsonNode[] schemas, bool nullable = false)
    {
        var properties = new JsonObject();
        for (var i = 0; i < names.Length; i++)
        {
            properties[names[i]] = schemas[i];
        }

        return new JsonObject
        {
            ["type"] = nullable ? new JsonArray("object", "null") : "object",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. names.Select(n => JsonValue.Create(n))]),
            ["additionalProperties"] = false,
        };
    }

    /// <summary>An <see cref="Extracted{T}"/>: a nullable object with a nullable value and quote.</summary>
    private static JsonObject ExtractedOf(JsonObject valueSchema) =>
        StrictObject(
            [ValueProperty, QuoteProperty],
            [valueSchema, new JsonObject { ["type"] = new JsonArray("string", "null") }],
            nullable: true);

    private static JsonObject Text() =>
        ExtractedOf(new JsonObject { ["type"] = new JsonArray("string", "null") });

    private static JsonObject Number() =>
        ExtractedOf(new JsonObject { ["type"] = new JsonArray("number", "null") });

    private static JsonObject Date() =>
        ExtractedOf(new JsonObject
        {
            ["type"] = new JsonArray("string", "null"),
            ["description"] = "Issue date as yyyy-MM-dd.",
        });

    private static JsonObject NullableArray(JsonObject items) =>
        new() { ["type"] = new JsonArray("array", "null"), ["items"] = items };

    // ---- mapping -----------------------------------------------------------------------------

    // Each reader reads the declared properties into locals in schema order, so the first
    // problem reported is the first in schema order, and then rejects unknown properties.
    private static Invoice ReadInvoice(JsonElement root)
    {
        var o = new ObjectReader(root, "$", InvoiceProperties);
        var number = ReadText(o, nameof(Invoice.Number));
        var issueDate = ReadDate(o, nameof(Invoice.IssueDate));
        var supplier = ReadParty(o, nameof(Invoice.Supplier));
        var recipient = ReadParty(o, nameof(Invoice.Recipient));
        var currency = ReadText(o, nameof(Invoice.Currency));
        var taxExemptionNote = ReadText(o, nameof(Invoice.TaxExemptionNote));
        var lineItems = ReadList(o, nameof(Invoice.LineItems), LineItemProperties, ReadLineItem);
        var taxBreakdown = ReadList(o, nameof(Invoice.TaxBreakdown), TaxLineProperties, ReadTaxLine);
        var netTotal = ReadNumber(o, nameof(Invoice.NetTotal));
        var taxTotal = ReadNumber(o, nameof(Invoice.TaxTotal));
        var grossTotal = ReadNumber(o, nameof(Invoice.GrossTotal));
        o.RejectUnknown();

        return new Invoice(lineItems)
        {
            Number = number,
            IssueDate = issueDate,
            Supplier = supplier,
            Recipient = recipient,
            Currency = currency,
            TaxExemptionNote = taxExemptionNote,
            TaxBreakdown = taxBreakdown,
            NetTotal = netTotal,
            TaxTotal = taxTotal,
            GrossTotal = grossTotal,
        };
    }

    private static Party ReadParty(ObjectReader parent, string clrName)
    {
        var (element, path) = parent.Get(Name(clrName));
        if (element.ValueKind == JsonValueKind.Null)
        {
            return Party.Empty;
        }

        var o = new ObjectReader(element, path, PartyProperties);
        var name = ReadText(o, nameof(Party.Name));
        var address = ReadText(o, nameof(Party.Address));
        var vatId = ReadText(o, nameof(Party.VatId));
        var iban = ReadText(o, nameof(Party.Iban));
        o.RejectUnknown();
        return new Party { Name = name, Address = address, VatId = vatId, Iban = iban };
    }

    private static LineItem ReadLineItem(ObjectReader o)
    {
        var description = ReadText(o, nameof(LineItem.Description));
        var quantity = ReadNumber(o, nameof(LineItem.Quantity));
        var unit = ReadText(o, nameof(LineItem.Unit));
        var unitPrice = ReadNumber(o, nameof(LineItem.UnitPrice));
        var netAmount = ReadNumber(o, nameof(LineItem.NetAmount));
        var taxRate = ReadNumber(o, nameof(LineItem.TaxRate));
        o.RejectUnknown();
        return new LineItem
        {
            Description = description,
            Quantity = quantity,
            Unit = unit,
            UnitPrice = unitPrice,
            NetAmount = netAmount,
            TaxRate = taxRate,
        };
    }

    private static TaxLine ReadTaxLine(ObjectReader o)
    {
        var rate = ReadNumber(o, nameof(TaxLine.Rate));
        var net = ReadNumber(o, nameof(TaxLine.Net));
        var tax = ReadNumber(o, nameof(TaxLine.Tax));
        o.RejectUnknown();
        return new TaxLine { Rate = rate, Net = net, Tax = tax };
    }

    private static IReadOnlyList<T> ReadList<T>(ObjectReader parent, string clrName, string[] itemProperties, Func<ObjectReader, T> readItem)
    {
        var (element, path) = parent.Get(Name(clrName));
        if (element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new SchemaViolation(path, "expected an array or null");
        }

        var items = new List<T>();
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            var itemPath = $"{path}[{index.ToString(CultureInfo.InvariantCulture)}]";
            items.Add(readItem(new ObjectReader(item, itemPath, itemProperties)));
            index++;
        }

        return items;
    }

    private static Extracted<string?> ReadText(ObjectReader parent, string clrName) =>
        ReadExtracted(parent, clrName, static (value, path) => value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw new SchemaViolation(path, "expected a string or null"));

    private static Extracted<decimal?> ReadNumber(ObjectReader parent, string clrName) =>
        ReadExtracted<decimal?>(parent, clrName, static (value, path) =>
        {
            if (value.ValueKind != JsonValueKind.Number)
            {
                throw new SchemaViolation(path, "expected a number or null");
            }

            return value.TryGetDecimal(out var number)
                ? number
                : throw new SchemaViolation(path, "number out of range");
        });

    private static Extracted<DateOnly?> ReadDate(ObjectReader parent, string clrName) =>
        ReadExtracted<DateOnly?>(parent, clrName, static (value, path) =>
            value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new SchemaViolation(path, $"expected a date as {DateFormat} or null"));

    private static Extracted<T?> ReadExtracted<T>(ObjectReader parent, string clrName, Func<JsonElement, string, T?> readValue)
    {
        var (element, path) = parent.Get(Name(clrName));
        if (element.ValueKind == JsonValueKind.Null)
        {
            return Extracted<T?>.Missing;
        }

        var o = new ObjectReader(element, path, [ValueProperty, QuoteProperty]);
        var (value, valuePath) = o.Get(ValueProperty);
        var parsed = value.ValueKind == JsonValueKind.Null ? default : readValue(value, valuePath);

        var (quote, quotePath) = o.Get(QuoteProperty);
        var quoteText = quote.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => quote.GetString(),
            _ => throw new SchemaViolation(quotePath, "expected a string or null"),
        };

        o.RejectUnknown();
        return new Extracted<T?>(parsed, quoteText);
    }

    /// <summary>Reads the declared properties of one JSON object, tracking its path.</summary>
    private sealed class ObjectReader
    {
        private readonly JsonElement _element;
        private readonly string _path;
        private readonly string[] _declared;

        public ObjectReader(JsonElement element, string path, string[] declared)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new SchemaViolation(path, "expected an object");
            }

            _element = element;
            _path = path;
            _declared = declared;
        }

        /// <summary>The declared property <paramref name="name"/>; absent or duplicate is a violation.</summary>
        public (JsonElement Element, string Path) Get(string name)
        {
            var path = $"{_path}.{name}";
            JsonElement? found = null;
            foreach (var property in _element.EnumerateObject())
            {
                if (!string.Equals(property.Name, name, StringComparison.Ordinal))
                {
                    continue;
                }

                if (found is not null)
                {
                    throw new SchemaViolation(path, "duplicate property");
                }

                found = property.Value;
            }

            return found is { } value ? (value, path) : throw new SchemaViolation(path, "required property missing");
        }

        /// <summary>The first property that is not declared is a violation (additionalProperties: false).</summary>
        public void RejectUnknown()
        {
            foreach (var property in _element.EnumerateObject())
            {
                if (!_declared.Contains(property.Name, StringComparer.Ordinal))
                {
                    throw new SchemaViolation($"{_path}.{UnknownName(property.Name)}", "unknown property");
                }
            }
        }

        // The name of an unknown property comes from the model; it is shown only when it is a
        // short plain identifier, otherwise replaced, so no model content reaches the reason.
        private static string UnknownName(string name) =>
            name.Length is > 0 and <= 64 && name.All(char.IsAsciiLetterOrDigit) ? name : "<unknown>";
    }

    /// <summary>The first schema violation of an answer; its message is the unreadable reason.</summary>
    private sealed class SchemaViolation(string path, string expected) : Exception($"{path}: {expected}");
}
