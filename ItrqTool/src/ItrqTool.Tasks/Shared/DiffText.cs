namespace ItrqTool.Tasks.Shared;

/// <summary>
/// Equality of auditor texts in the question diffs: exact, including case and spacing. Only the style of the
/// line breaks (CR LF, CR, LF) is ignored (user decision 2026-12-28).
/// </summary>
public static class DiffText
{
    public static bool Same(string? a, string? b)
        => string.Equals(NormalizeLineBreaks(a), NormalizeLineBreaks(b), StringComparison.Ordinal);

    public static string NormalizeLineBreaks(string? text)
        => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
}
