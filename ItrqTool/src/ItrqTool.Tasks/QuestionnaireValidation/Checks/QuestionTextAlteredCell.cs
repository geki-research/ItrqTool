namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Shared;   // WhitespaceGlyphs

// ── QuestionTextAlteredCell<T> — the response changed an auditor text (RLQ, GD) ──
//
// static-cell.reference-text-altered (FrozenValue, Warning; user decision 2026-12-21): the question text is the
// auditor's, so a response text that differs from the empty template's is reported. Same id, severity and first
// sentence as CLQ's baseline check (ClqBaselineChecks), which also covers guidance, chapter and section; this one
// quotes both texts, with whitespace shown as glyphs.
//
// The comparison is the aligner's (AlignedQuestion.TextMismatched: exact, Ordinal). Only questions the template has
// (JoinedByXrefId) are compared; last year's wording plays no role.
//
// One finding per TEXT CELL: a GD text cell may cover several question ids, so mismatches are grouped by the
// template's text row and reported at the first affected question.
//
// Emptied cell: the GD parsers carry the text above down to rows without one, so a question whose own text cell was
// emptied shows its neighbour's text. The text row reveals that: the finding then says "(empty)" and names the
// question by the template's text.
//
// Further auditor texts (user decision 2026-12-28): with auditorColumns and auditorRowsSelector the check also
// compares question number, guidance, requested format and requested explanation, row by row (AuditorRowView.Key) and
// cell by cell: one finding per changed cell, same id. A cell in a row only one workbook has counts as changed when it
// holds a text; it is addressed in that workbook's row. The question is named by the template, because GD carries the
// number above down to a question whose own number was emptied.

public sealed class QuestionTextAlteredCell<T> : IExtensionCheck<T> where T : class, IAlignmentIdentity
{
    private const string AlteredId = "static-cell.reference-text-altered";

    private readonly Func<T, int?> _textRow;
    private readonly Func<T, string?> _providedBy;
    private readonly Func<T, string?>? _requestedData;
    private readonly string _column;
    private readonly IReadOnlyList<AuditorColumn> _auditorColumns;
    private readonly Func<T, IEnumerable<AuditorRowView>>? _auditorRows;

    /// <param name="textRowSelector">
    /// Row of the cell the question's text was read from; null when there is none. RLQ: the question's first row.
    /// </param>
    /// <param name="providedBySelector">Provided-by of the question.</param>
    /// <param name="column">The question text column.</param>
    /// <param name="requestedDataSelector">Requested type of the question; null = not applicable.</param>
    /// <param name="auditorColumns">Optional: further columns of auditor texts to compare.</param>
    /// <param name="auditorRowsSelector">The question's rows with the texts of these columns.</param>
    public QuestionTextAlteredCell(
        Func<T, int?> textRowSelector,
        Func<T, string?> providedBySelector,
        string column,
        Func<T, string?>? requestedDataSelector = null,
        IReadOnlyList<AuditorColumn>? auditorColumns = null,
        Func<T, IEnumerable<AuditorRowView>>? auditorRowsSelector = null)
    {
        _textRow = textRowSelector ?? throw new ArgumentNullException(nameof(textRowSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        _requestedData = requestedDataSelector;
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        if ((auditorColumns is null) != (auditorRowsSelector is null))
            throw new ArgumentException("auditorColumns and auditorRowsSelector belong together.", nameof(auditorColumns));
        _auditorColumns = auditorColumns ?? [];
        _auditorRows = auditorRowsSelector;
    }

    public IReadOnlyList<FindingDescriptor> Descriptors { get; } =
    [
        new(AlteredId, FindingEvaluation.Warning, ValidationCheck.FrozenValue,
            "A text of the auditor differs from the empty template; it is supplied by the auditor and should not be edited by the responder."),
    ];

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var joined = alignment.Aligned.Where(aq => aq.WithinYear == WithinYearJoin.JoinedByXrefId).ToList();
        return joined
            .Where(aq => aq.TextMismatched)
            .GroupBy(aq => TemplateTextRow(aq.TemplateMatch!))
            .Select(sameTextCell => Finding(sameTextCell.First(), emitter))
            .Concat(joined.SelectMany(aq => AuditorTextFindings(aq, emitter)))
            .ToList();
    }

    private IEnumerable<ValidationFinding> AuditorTextFindings(AlignedQuestion<T> aq, FindingEmitter emitter)
    {
        if (_auditorRows is null) yield break;

        var template = _auditorRows(aq.TemplateMatch!).ToList();
        var current  = _auditorRows(aq.Current).ToList();
        var answers  = template.Select(r => r.AnswerKey).Intersect(current.Select(r => r.AnswerKey), StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);
        var currentByKey = current.ToLookup(r => r.Key, StringComparer.Ordinal);
        var templateKeys = template.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

        var pairs = template.Select(t => (Template: (AuditorRowView?)t, Current: currentByKey[t.Key].FirstOrDefault()))
            .Concat(current.Where(c => !templateKeys.Contains(c.Key)).Select(c => (Template: (AuditorRowView?)null, Current: (AuditorRowView?)c)));
        foreach (var (tmpl, cur) in pairs)
        {
            var present = (cur ?? tmpl)!;
            if (!answers.Contains(present.AnswerKey)) continue;

            for (var i = 0; i < _auditorColumns.Count; i++)
            {
                var (expected, actual) = (tmpl?.Texts[i], cur?.Texts[i]);
                if (SameText(expected, actual)) continue;

                yield return emitter.Emit(AlteredId,
                    $"{_auditorColumns[i].Column}{present.RowNumber}", aq.TemplateMatch!.QuestionNumber, aq.TemplateMatch.QuestionText,
                    requestedData: present.RequestedType, providedBy: cur?.ProvidedBy ?? _providedBy(aq.Current),
                    $"Frozen reference text differs from the template in: {_auditorColumns[i].Name}." +
                    $"\nExpected (template): {(tmpl is null ? "(no such row)" : Visible(expected))}" +
                    $"\nActual (response): {(cur is null ? $"(row missing; template row {present.RowNumber})" : Visible(actual))}");
            }
        }
    }

    private static bool SameText(string? a, string? b) =>
        string.Equals(a, b, StringComparison.Ordinal) || (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b));

    private ValidationFinding Finding(AlignedQuestion<T> aq, FindingEmitter emitter)
    {
        var cur  = aq.Current;
        var tmpl = aq.TemplateMatch!; // non-null IFF JoinedByXrefId

        // Where the question's text cell should be in the response: as far above the question as in the template.
        // A text from further up is a neighbour's (the cell was emptied); one from further down was typed there.
        int row = cur.RowNumber - (tmpl.RowNumber - TemplateTextRow(tmpl));
        bool emptied = string.IsNullOrWhiteSpace(cur.OriginalText) || _textRow(cur) is not { } textRow || textRow < row;
        if (!emptied)
            row = _textRow(cur)!.Value;

        return emitter.Emit(AlteredId,
            $"{_column}{row}", cur.QuestionNumber, emptied ? tmpl.QuestionText : cur.QuestionText,
            requestedData: RequestedDataText.Resolve(_requestedData, cur, emitter), providedBy: _providedBy(cur),
            "Frozen reference text differs from the template in: question text." +
            $"\nExpected (template): {Visible(tmpl.OriginalText)}" +
            $"\nActual (response): {(emptied ? Visible(null) : Visible(cur.OriginalText))}");
    }

    private int TemplateTextRow(T template) => _textRow(template) ?? template.RowNumber;

    private static string Visible(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "(empty)" : WhitespaceGlyphs.Show(text);
}
