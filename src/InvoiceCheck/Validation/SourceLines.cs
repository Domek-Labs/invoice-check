using System.Text;

namespace InvoiceCheck.Validation;

/// <summary>
/// One occurrence of a normalised quote in the normalised source text.
/// <see cref="Start"/> and <see cref="Length"/> are positions in <see cref="SourceLines.Text"/>;
/// <see cref="FirstLine"/> and <see cref="LastLine"/> are the 1-based raw source lines the
/// occurrence starts and ends on.
/// </summary>
/// <param name="Start">Index of the first character in the normalised text.</param>
/// <param name="Length">Number of characters in the normalised text.</param>
/// <param name="FirstLine">Raw source line (1-based) holding the first character.</param>
/// <param name="LastLine">Raw source line (1-based) holding the last character.</param>
public sealed record SourceOccurrence(int Start, int Length, int FirstLine, int LastLine)
{
    /// <summary>Number of raw source lines from <see cref="FirstLine"/> to <see cref="LastLine"/>, blank lines included.</summary>
    public int LineSpan => LastLine - FirstLine + 1;

    /// <summary><c>true</c> when the two occurrences share at least one character of the normalised text.</summary>
    public bool Overlaps(SourceOccurrence other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Start < other.Start + other.Length && other.Start < Start + Length;
    }

    /// <summary><c>true</c> when the two occurrences have at least one raw source line in common.</summary>
    public bool SharesALineWith(SourceOccurrence other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return FirstLine <= other.LastLine && other.FirstLine <= LastLine;
    }
}

/// <summary>
/// The raw lines of a source text and the way back from the normalised text to them.
/// The raw text is split at <c>\r\n</c>, <c>\n</c>, <c>\r</c> and <c>\f</c> (the page break of
/// ADR 0008); every piece between two line ends is a line, blank lines included, numbered from 1
/// by position. Each line is normalised on its own with <see cref="TextNormalizer"/>; the lines
/// that are not empty after normalisation are joined with exactly one space into
/// <see cref="Text"/>, which equals <c>TextNormalizer.Normalize(sourceText)</c>. A blank line
/// keeps its number but adds nothing to the text. So the occurrences <see cref="Find"/> returns
/// are exactly the matches of the quote in the normalised source text that the
/// <c>quote not found in document</c> check searches, each mapped to its first and last raw line.
/// <see cref="TextNormalizer"/> itself is unchanged.
/// Decision: docs/adr/0014-quote-scope.md
/// </summary>
public sealed class SourceLines
{
    private readonly List<(int Line, int Start, int End)> _segments = [];

    /// <summary>Splits and normalises <paramref name="sourceText"/>.</summary>
    public SourceLines(string sourceText)
    {
        ArgumentNullException.ThrowIfNull(sourceText);

        var text = new StringBuilder(sourceText.Length);
        var lines = Split(sourceText);
        for (var i = 0; i < lines.Count; i++)
        {
            var normalised = TextNormalizer.Normalize(lines[i]);
            if (normalised.Length == 0)
            {
                continue;
            }

            if (text.Length > 0)
            {
                text.Append(' ');
            }

            _segments.Add((i + 1, text.Length, text.Length + normalised.Length));
            text.Append(normalised);
        }

        LineCount = lines.Count;
        Text = text.ToString();
    }

    /// <summary>Number of raw lines, blank lines included; an empty text has one (blank) line.</summary>
    public int LineCount { get; }

    /// <summary>The normalised lines joined with one space; equal to <c>TextNormalizer.Normalize(sourceText)</c>.</summary>
    public string Text { get; }

    /// <summary>
    /// Every occurrence of <paramref name="normalisedQuote"/> in <see cref="Text"/> (ordinal,
    /// overlapping occurrences included), in order of position. The quote must already be
    /// normalised; an empty quote has no occurrence.
    /// </summary>
    public IReadOnlyList<SourceOccurrence> Find(string normalisedQuote)
    {
        ArgumentNullException.ThrowIfNull(normalisedQuote);

        var found = new List<SourceOccurrence>();
        if (normalisedQuote.Length == 0)
        {
            return found;
        }

        var start = Text.IndexOf(normalisedQuote, StringComparison.Ordinal);
        while (start >= 0)
        {
            var last = start + normalisedQuote.Length - 1;
            found.Add(new SourceOccurrence(start, normalisedQuote.Length, LineAt(start), LineAt(last)));
            start = start + 1 < Text.Length ? Text.IndexOf(normalisedQuote, start + 1, StringComparison.Ordinal) : -1;
        }

        return found;
    }

    /// <summary>
    /// The raw lines of <paramref name="sourceText"/>, split at <c>\r\n</c>, <c>\n</c>,
    /// <c>\r</c> and <c>\f</c>; blank lines are kept.
    /// </summary>
    public static IReadOnlyList<string> Split(string sourceText)
    {
        ArgumentNullException.ThrowIfNull(sourceText);

        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < sourceText.Length; i++)
        {
            var c = sourceText[i];
            if (c is not ('\n' or '\r' or '\f'))
            {
                continue;
            }

            lines.Add(sourceText[start..i]);
            if (c == '\r' && i + 1 < sourceText.Length && sourceText[i + 1] == '\n')
            {
                i++;
            }

            start = i + 1;
        }

        lines.Add(sourceText[start..]);
        return lines;
    }

    // A normalised quote is trimmed, so its first and last character never fall on a joining
    // space; they always lie inside a segment.
    private int LineAt(int index)
    {
        var low = 0;
        var high = _segments.Count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (_segments[mid].Start <= index)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return _segments[low].Line;
    }
}
