using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GeneralDataValidationV01;

// ── GdAnswerTextDivergedCell — cross-year text-diverged signal at QID grain ──
//
// Surfaces the SameXrefIdTextDiverged cross-year outcome of GdV01Aligner: the identity key matches a
// previous-year question, but the response's question text differs from last year's and is not the
// empty template's either — so last year's answer is not compared. Either the response changed the
// text, or the question is not in the template at all. (A question the auditor reworded is Agree.)
// Fires once per question (not per answer).
//
// Finding id + Check reused from ClqBaselineFindings (lesson 107):
//   cross-year.same-xrefid-text-diverged — ValidationCheck.Structure, Warning default.
//
// Message: what happened, then one line each for the expected text (the template's; last year's when
// the question is not in the template) and the response's, whitespace shown as glyphs (WhitespaceGlyphs).
//
// Emit at {column}{aq.Current.RowNumber} (the XrefId column at the question's anchor row).
// providedBySelector: typically q => q.Answers.FirstOrDefault()?.ProvidedBy (wired in C2b).

public sealed class GdAnswerTextDivergedCell : IExtensionCheck<GdV01Question>
{
    private readonly Func<GdV01Question, string?> _providedBy;
    private readonly string _column;
    private readonly string _divergedId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdAnswerTextDivergedCell(
        Func<GdV01Question, string?> providedBySelector,
        string column,
        FindingEvaluation divergedDefault = FindingEvaluation.Warning)
    {
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column     = column;
        _divergedId = "cross-year.same-xrefid-text-diverged";
        _descriptors = new[]
        {
            new FindingDescriptor(_divergedId, divergedDefault, ValidationCheck.Structure,
                "The question shares an identity key with a previous-year question, but its text in the response differs from both the previous year's and the empty template's (or the question is not in the template); the answer is not compared with the previous year's."),
        };
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GdV01Question> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            if (aq.CrossYear != CrossYearOutcome.SameXrefIdTextDiverged)
                continue;

            var cur = aq.Current;
            int row = cur.RowNumber;

            findings.Add(emitter.Emit(_divergedId,
                $"{_column}{row}", cur.QuestionNumber, cur.QuestionText,
                requestedData: cur.Answers.FirstOrDefault()?.RequestedType, providedBy: _providedBy(cur),
                Message(cur, aq.TemplateMatch, aq.XrefIdCounterpart)));
        }
        return findings;
    }

    private static string Message(GdV01Question cur, GdV01Question? template, GdV01Question? previous)
    {
        var (what, expected) = template is not null
            ? ($"Question text of '{cur.XrefId}' was changed in the response: it differs from the empty template " +
               "and from the previous year.",
               $"Expected (template): {Visible(template.QuestionText)}")
            : ($"Question '{cur.XrefId}' is not in the empty template, and its text differs from the previous year's.",
               $"Expected (previous): {(previous is null ? "(not available)" : Visible(previous.QuestionText))}");

        return $"{what} The answer was not compared with the previous year's." +
               $"\n{expected}" +
               $"\nActual (response): {Visible(cur.QuestionText)}";
    }

    // Whitespace made visible (WhitespaceGlyphs) so the two texts can be compared character by character.
    private static string Visible(string? text) =>
        string.IsNullOrEmpty(text) ? "(empty)" : WhitespaceGlyphs.Show(text);
}
