namespace ItrqTool.Application.Editing;

/// <summary>Computes the edit that inserts a picked path into a JSON text.</summary>
public static class PathInsertion
{
    /// <summary>
    /// With a selection: the selection is replaced (inside one string's content: by the escaped path; otherwise by a
    /// quoted string). With the caret inside a string literal (value, not a property name): that string's content is
    /// replaced. Otherwise a quoted string is inserted at the caret. Backslash and quote are JSON-escaped.
    /// With the caret or the selection in or at a property name: null (nothing is inserted).
    /// </summary>
    public static TextEdit? Compute(string text, int selectionStart, int selectionLength, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        selectionLength = Math.Clamp(selectionLength, 0, text.Length - selectionStart);

        var escaped = JsonStringAtCaret.Escape(path);
        var quoted = "\"" + escaped + "\"";

        if (selectionLength > 0)
        {
            var selectionEnd = selectionStart + selectionLength;
            if (JsonStringAtCaret.Scan(text).Any(h => h.IsPropertyName && selectionStart <= h.End && selectionEnd >= h.Start))
            {
                return null;
            }

            var inside = JsonStringAtCaret.Scan(text).FirstOrDefault(h =>
                !h.IsPropertyName && selectionStart > h.Start && selectionEnd < h.End);
            return new TextEdit(selectionStart, selectionLength, inside is null ? quoted : escaped);
        }

        var hit = JsonStringAtCaret.Find(text, selectionStart);
        if (hit is { IsPropertyName: true })
        {
            return null;
        }

        if (hit is not null)
        {
            return new TextEdit(hit.Start + 1, hit.Length - 2, escaped);
        }

        return new TextEdit(selectionStart, 0, quoted);
    }
}
