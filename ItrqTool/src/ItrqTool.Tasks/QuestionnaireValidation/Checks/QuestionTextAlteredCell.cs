namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Shared;   // WhitespaceGlyphs

// ── QuestionTextAlteredCell<T> — the response changed a question text (RLQ, GD) ──
//
// static-cell.reference-text-altered (FrozenValue, Warning; user decision 2026-12-21): the question text is the
// auditor's, so a response text that differs from the empty template's is reported. Same id, severity and first
// sentence as CLQ's baseline check (ClqBaselineChecks), which also covers guidance, chapter and section; this one
// covers the question text only and quotes both texts, with whitespace shown as glyphs.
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

public sealed class QuestionTextAlteredCell<T> : IExtensionCheck<T> where T : class, IAlignmentIdentity
{
    private const string AlteredId = "static-cell.reference-text-altered";

    private readonly Func<T, int?> _textRow;
    private readonly Func<T, string?> _providedBy;
    private readonly Func<T, string?>? _requestedData;
    private readonly string _column;

    /// <param name="textRowSelector">
    /// Row of the cell the question's text was read from; null when there is none. RLQ: the question's first row.
    /// </param>
    /// <param name="providedBySelector">Provided-by of the question.</param>
    /// <param name="column">The question text column.</param>
    /// <param name="requestedDataSelector">Requested type of the question; null = not applicable.</param>
    public QuestionTextAlteredCell(
        Func<T, int?> textRowSelector,
        Func<T, string?> providedBySelector,
        string column,
        Func<T, string?>? requestedDataSelector = null)
    {
        _textRow = textRowSelector ?? throw new ArgumentNullException(nameof(textRowSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        _requestedData = requestedDataSelector;
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
    }

    public IReadOnlyList<FindingDescriptor> Descriptors { get; } =
    [
        new(AlteredId, FindingEvaluation.Warning, ValidationCheck.FrozenValue,
            "The question text differs from the empty template; it is supplied by the auditor and should not be edited by the responder."),
    ];

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        return alignment.Aligned
            .Where(aq => aq.WithinYear == WithinYearJoin.JoinedByXrefId && aq.TextMismatched)
            .GroupBy(aq => TemplateTextRow(aq.TemplateMatch!))
            .Select(sameTextCell => Finding(sameTextCell.First(), emitter))
            .ToList();
    }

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
