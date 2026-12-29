using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;     // IExtensionCheck
using ItrqTool.Tasks.QuestionnaireValidation.Config;     // AllowedEmptyAnswerList.AnswerKey
using ItrqTool.Tasks.QuestionnaireValidation.Findings;   // FindingDescriptor, FindingEmitter

namespace ItrqTool.Tasks.GeneralData;

/// <summary>What <see cref="GdAnswerStructureCheck{T}"/> needs to know about one answer of a GD question.</summary>
public sealed record GdAnswerIdentityView(string? AnswerId, int AnchorRow, string? ProvidedBy, string? RequestedType);

/// <summary>
/// GD, v01 and v02: an answer of the empty template that the response does not have, or the reverse (both Error;
/// user decision 2026-12-28). The questions are aligned by question id, so without this check an answer whose row was
/// removed, whose id was changed or that was pushed out of its section is not checked at all.
/// <para>
/// Only questions present in both workbooks: a missing or added question is
/// <see cref="WithinYearStructureCheck{T}"/>'s. The finding stands at the XrefId cell; for a missing answer that is
/// the template's row, as for a missing question.
/// </para>
/// </summary>
public sealed class GdAnswerStructureCheck<T> : IExtensionCheck<T>
    where T : class, IAlignmentIdentity
{
    public const string RemovedId = "structure.answer-removed";
    public const string AddedId   = "structure.answer-added";

    private readonly Func<T, IEnumerable<GdAnswerIdentityView>> _answers;
    private readonly string _column;

    /// <param name="answersSelector">The question's answers.</param>
    /// <param name="column">The XrefId column.</param>
    public GdAnswerStructureCheck(Func<T, IEnumerable<GdAnswerIdentityView>> answersSelector, string column)
    {
        _answers = answersSelector ?? throw new ArgumentNullException(nameof(answersSelector));
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        _column = column;
    }

    public IReadOnlyList<FindingDescriptor> Descriptors { get; } =
    [
        new(RemovedId, FindingEvaluation.Error, ValidationCheck.Structure,
            "An answer of the empty template (by identity key) is absent from the organisational unit's response."),
        new(AddedId, FindingEvaluation.Error, ValidationCheck.Structure,
            "An answer of the response (by identity key) is absent from the empty template."),
    ];

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned.Where(aq => aq.WithinYear == WithinYearJoin.JoinedByXrefId))
        {
            var (current, template) = (aq.Current, aq.TemplateMatch!); // non-null IFF JoinedByXrefId
            foreach (var a in Without(template, current))
                findings.Add(emitter.Emit(RemovedId,
                    $"{_column}{a.AnchorRow}", template.QuestionNumber, template.QuestionText,
                    requestedData: a.RequestedType, providedBy: null,   // no responder
                    $"Template answer (identity key '{Key(template, a)}', template row {a.AnchorRow}) " +
                    "is absent from the response."));
            foreach (var a in Without(current, template))
                findings.Add(emitter.Emit(AddedId,
                    $"{_column}{a.AnchorRow}", current.QuestionNumber, current.QuestionText,
                    requestedData: a.RequestedType, providedBy: a.ProvidedBy,
                    $"Response answer (identity key '{Key(current, a)}', row {a.AnchorRow}) " +
                    "is absent from the empty template."));
        }
        return findings;
    }

    // The answers of one side whose id the other side does not have. The single answer of a question whose
    // XrefId names no answer has a null id.
    private IEnumerable<GdAnswerIdentityView> Without(T side, T other)
    {
        var otherIds = _answers(other).Select(a => a.AnswerId ?? "").ToHashSet(StringComparer.Ordinal);
        return _answers(side).Where(a => !otherIds.Contains(a.AnswerId ?? ""));
    }

    private static string Key(T question, GdAnswerIdentityView answer) =>
        AllowedEmptyAnswerList.AnswerKey(question.XrefId, answer.AnswerId);
}
