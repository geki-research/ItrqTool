using System.Text;

namespace ItrqTool.Tasks.GeneralData;

/// <summary>
/// Makes the whitespace in a text visible, for findings that print two texts the reader must
/// compare. Every glyph is in Calibri (the feedback checklist's font), so Excel shows it without
/// switching fonts:
/// <list type="bullet">
/// <item>space U+0020 → <c>·</c> U+00B7</item>
/// <item>tab U+0009 → <c>→</c> U+2192</item>
/// <item>line break (CRLF, CR, LF, U+0085, U+2028, U+2029) → <c>¬</c> U+00AC; CRLF counts once</item>
/// <item>non-breaking space U+00A0 → <c>°</c> U+00B0</item>
/// <item>any other whitespace (thin, en/em, narrow no-break, ideographic, vertical tab, …) → <c>¤</c> U+00A4</item>
/// </list>
/// Zero-width characters are not whitespace in .NET and are left as they are.
/// </summary>
public static class GdWhitespaceGlyphs
{
    public const char Space = '·';
    public const char Tab = '→';
    public const char LineBreak = '¬';
    public const char NoBreakSpace = '°';
    public const char OtherWhitespace = '¤';

    public static string Show(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            switch (c)
            {
                case ' ':      sb.Append(Space); break;
                case '\t':     sb.Append(Tab); break;
                case '\u00A0': sb.Append(NoBreakSpace); break;
                case '\r':
                    sb.Append(LineBreak);
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;   // CRLF is one break
                    break;
                case '\n' or '\u0085' or '\u2028' or '\u2029':
                    sb.Append(LineBreak); break;
                default:
                    sb.Append(char.IsWhiteSpace(c) ? OtherWhitespace : c); break;
            }
        }
        return sb.ToString();
    }
}
