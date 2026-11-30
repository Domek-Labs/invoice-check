using System.Text;

namespace InvoiceCheck.Validation;

/// <summary>
/// Normalises invoice text and quotes so that a quote can be found in the text it came from
/// despite layout differences: Unicode NFKC (ligatures, non-breaking spaces), every run of
/// whitespace including line breaks and form feeds becomes one space, the result is trimmed, the
/// dashes U+2010–U+2015 and the minus sign U+2212 become <c>-</c>, typographic single quotes
/// become <c>'</c>, and typographic double quotes and guillemets (<c>«»</c>) become <c>"</c>.
/// Case is preserved. Culture-independent.
/// Decision: docs/adr/0007-model-proposes-code-decides.md
/// </summary>
public static class TextNormalizer
{
    /// <summary>Returns the normalised form of <paramref name="text"/>.</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var composed = text.Normalize(NormalizationForm.FormKC);
        var builder = new StringBuilder(composed.Length);
        var pendingSpace = false;
        foreach (var c in composed)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(Map(c));
        }

        return builder.ToString();
    }

    private static char Map(char c) => c switch
    {
        >= '‐' and <= '―' or '−' => '-',
        >= '‘' and <= '‛' => '\'',
        >= '“' and <= '‟' or '«' or '»' => '"',
        _ => c,
    };
}
