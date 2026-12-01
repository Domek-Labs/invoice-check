using InvoiceCheck.Domain;

namespace InvoiceCheck.Tests.Fixtures;

/// <summary>
/// An invented one-item invoice text whose net amount is printed two lines below the item's
/// description, with a line between that holds only a short code (no item description, so ADR
/// 0007's blocking rule plays no part). Every quote occurs in the text and matches its value, so
/// the source-quote rule reaches rule 4 of ADR 0014 for the net amount and nothing else. The code
/// uses the user-assigned prefix QZ, as in <see cref="SampleInvoice"/>.
/// Decision: docs/adr/0014-quote-scope.md (amendment of 2026-12-01, unplaced values)
/// </summary>
public static class UnplacedInvoice
{
    /// <summary>The path the source-quote rule reports as unplaced.</summary>
    public const string NetAmountPath = "LineItems[1].NetAmount";

    /// <summary>The value reason the report gives for <see cref="NetAmountPath"/>.</summary>
    public const string NetAmountReason = "source-quote: quote not on the line of item 1";

    /// <summary>The source text: description, short code line, numbers line.</summary>
    public const string Source = "Handling surcharge\nQZ-117\n1 x 3,00 = 3,00";

    /// <summary>The correct extraction of <see cref="Source"/>: the description and the net amount.</summary>
    public static Invoice Invoice() => new(
    [
        new LineItem
        {
            Description = new("Handling surcharge", "Handling surcharge"),
            NetAmount = new(3.00m, "= 3,00"),
        },
    ]);
}
