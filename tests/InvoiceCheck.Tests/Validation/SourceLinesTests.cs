using InvoiceCheck.Validation;

namespace InvoiceCheck.Tests.Validation;

// Tests for the raw line split and the occurrence → line mapping of the quote-scope rules.
// All text is invented.
// Decision: docs/adr/0014-quote-scope.md
public class SourceLinesTests
{
    // ---- line ends ------------------------------------------------------------------------

    [Theory]
    [InlineData("first\r\nsecond")]
    [InlineData("first\nsecond")]
    [InlineData("first\rsecond")]
    [InlineData("first\fsecond")]
    public void EachLineEndSeparatesTwoLines(string source)
    {
        var lines = new SourceLines(source);

        Assert.Equal(["first", "second"], SourceLines.Split(source));
        Assert.Equal(2, lines.LineCount);
        var occurrence = Assert.Single(lines.Find("second"));
        Assert.Equal(2, occurrence.FirstLine);
        Assert.Equal(2, occurrence.LastLine);
    }

    [Fact]
    public void CarriageReturnLineFeedIsOneLineEndButLineFeedCarriageReturnIsTwo()
    {
        Assert.Equal(["a", "b"], SourceLines.Split("a\r\nb"));
        Assert.Equal(["a", string.Empty, "b"], SourceLines.Split("a\n\rb"));
    }

    [Fact]
    public void BlankAndWhitespaceOnlyLinesCount()
    {
        const string source = "Name\n\n \t \nStreet";

        var lines = new SourceLines(source);

        Assert.Equal(4, lines.LineCount);
        Assert.Equal("Name Street", lines.Text);
        Assert.Equal(4, Assert.Single(lines.Find("Street")).FirstLine);
    }

    [Fact]
    public void ABlankLineInsideAQuotedSpanCountsTowardsItsLines()
    {
        var lines = new SourceLines("1 Sample Street\n\n1010 Sampletown");

        var occurrence = Assert.Single(lines.Find("1 Sample Street 1010 Sampletown"));

        Assert.Equal(1, occurrence.FirstLine);
        Assert.Equal(3, occurrence.LastLine);
        Assert.Equal(3, occurrence.LineSpan);
    }

    [Fact]
    public void AnOccurrenceOverLinesThreeAndFourMapsToFirstLineThreeAndLastLineFour()
    {
        var lines = new SourceLines("Invoice INV-7\nSample Supplier Ltd\n1 Sample Street,\n1010 Sampletown\nThank you");

        var occurrence = Assert.Single(lines.Find("Street, 1010"));

        Assert.Equal(3, occurrence.FirstLine);
        Assert.Equal(4, occurrence.LastLine);
        Assert.Equal(2, occurrence.LineSpan);
    }

    [Fact]
    public void EmptyTextHasOneBlankLineAndNoOccurrence()
    {
        var lines = new SourceLines(string.Empty);

        Assert.Equal(1, lines.LineCount);
        Assert.Equal(string.Empty, lines.Text);
        Assert.Empty(lines.Find("x"));
    }

    [Fact]
    public void AnEmptyQuoteHasNoOccurrence()
    {
        Assert.Empty(new SourceLines("text").Find(string.Empty));
    }

    // ---- the same text as the quote-not-found check ---------------------------------------

    public static TheoryData<string> Sources => new()
    {
        "Invoice INV-7\nTotal EUR 120,00",
        "\n\n  leading blank lines\r\n\r\ntrailing\f",
        "Total EUR 120,00\r\nNo. 2026–0042\fPage two  with   spaces",
        "aa\naa\n\naa",
        " \t ",
    };

    [Theory]
    [MemberData(nameof(Sources))]
    public void TheJoinedTextEqualsTheGloballyNormalisedText(string source)
    {
        Assert.Equal(TextNormalizer.Normalize(source), new SourceLines(source).Text);
    }

    [Theory]
    [InlineData("aa\naa\n\naa", "aa")]
    [InlineData("aa\naa\n\naa", "a a")]
    [InlineData("aa\naa\n\naa", "aa aa")]
    [InlineData("Invoice INV-7\nTotal EUR 120,00", "INV-7 Total")]
    [InlineData("Total EUR 120,00\r\nNo. 2026–0042", "120,00 No. 2026-0042")]
    public void TheOccurrencesAreExactlyTheMatchesInTheGloballyNormalisedText(string source, string quote)
    {
        var normalised = TextNormalizer.Normalize(source);
        var expected = new List<int>();
        for (var i = normalised.IndexOf(quote, StringComparison.Ordinal); i >= 0; i = normalised.IndexOf(quote, i + 1, StringComparison.Ordinal))
        {
            expected.Add(i);
        }

        var occurrences = new SourceLines(source).Find(quote);

        Assert.NotEmpty(expected);
        Assert.Equal(expected, occurrences.Select(o => o.Start));
        Assert.All(occurrences, o => Assert.Equal(quote.Length, o.Length));
    }

    [Fact]
    public void OverlappingOccurrencesAreAllFound()
    {
        var occurrences = new SourceLines("aaa").Find("aa");

        Assert.Equal([0, 1], occurrences.Select(o => o.Start));
    }

    // ---- overlap and shared lines ---------------------------------------------------------

    [Fact]
    public void OccurrencesOverlapWhenTheyShareACharacter()
    {
        var a = new SourceOccurrence(0, 5, 1, 1);
        var touching = new SourceOccurrence(5, 3, 1, 1);
        var overlapping = new SourceOccurrence(4, 3, 1, 1);

        Assert.False(a.Overlaps(touching));
        Assert.True(a.Overlaps(overlapping));
        Assert.True(overlapping.Overlaps(a));
    }

    [Fact]
    public void OccurrencesShareALineWhenTheirLineRangesIntersect()
    {
        var linesOneToTwo = new SourceOccurrence(0, 10, 1, 2);

        Assert.True(linesOneToTwo.SharesALineWith(new SourceOccurrence(20, 3, 2, 2)));
        Assert.False(linesOneToTwo.SharesALineWith(new SourceOccurrence(20, 3, 3, 3)));
    }
}
