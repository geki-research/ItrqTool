using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GeneralData;

// ── GdMalformedKeyCheck<T> — identity gate whose address follows each workbook's structure file ──
//
// The core MalformedKeyCheck<T> addresses every malformed key at ONE column. GD validation reads the
// previous response with its own structure file, whose XrefId column may differ from the current one:
//   - GD v02 validation: current response and empty template are v02 (XrefId in R), the previous
//     response is v01 (XrefId in Q);
//   - GD v01 validation: both structure files are v01, but each may place the XrefId role in its own
//     column.
// So a malformed key in the previous response must be reported at the previous column. This check is
// the core one with the column chosen per MalformedKey.Workbook; id, severity, description and message
// text are identical, so with previousColumn == column its output equals MalformedKeyCheck<T>'s.
public sealed class GdMalformedKeyCheck<T> : IExtensionCheck<T>
    where T : class, IAlignmentIdentity
{
    private const string MalformedKeyId = "structure.xrefid-empty-or-duplicated";
    private readonly string _column;
    private readonly string _previousColumn;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    /// <param name="column">XrefId column of the current response and the empty template.</param>
    /// <param name="previousColumn">XrefId column of the previous response.</param>
    public GdMalformedKeyCheck(
        string column, string previousColumn, FindingEvaluation defaultEvaluation = FindingEvaluation.Fatal)
    {
        if (string.IsNullOrWhiteSpace(column))
            throw new ArgumentException("column must be non-empty.", nameof(column));
        if (string.IsNullOrWhiteSpace(previousColumn))
            throw new ArgumentException("previousColumn must be non-empty.", nameof(previousColumn));
        _column = column;
        _previousColumn = previousColumn;
        _descriptors = new[]
        {
            new FindingDescriptor(MalformedKeyId, defaultEvaluation, ValidationCheck.Structure,
                "The cross-reference identity key in a question row is blank or duplicated within its workbook, so the question cannot be reliably matched within or across years."),
        };
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var mk in alignment.MalformedKeys)
        {
            var reason = mk.Reason switch
            {
                MalformedKeyReason.Blank       => "blank",
                MalformedKeyReason.Duplicate   => $"duplicated ('{mk.XrefId}')",
                MalformedKeyReason.Unparseable => $"unparseable ('{mk.XrefId}')",
                _ => throw new ArgumentOutOfRangeException(nameof(mk.Reason), mk.Reason, null)
            };
            var column = mk.Workbook == ValidationWorkbook.PreviousResponse ? _previousColumn : _column;
            findings.Add(emitter.Emit(MalformedKeyId,
                $"{column}{mk.RowNumber}",
                questionNumber: null, questionText: null, requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Identity key in {WorkbookName(mk.Workbook)} at row {mk.RowNumber} is {reason}; " +
                "the question cannot be reliably matched within or across years."));
        }
        return findings;
    }

    private static string WorkbookName(ValidationWorkbook w) => w switch
    {
        ValidationWorkbook.CurrentResponse  => "the current response",
        ValidationWorkbook.EmptyTemplate    => "the empty template",
        ValidationWorkbook.PreviousResponse => "the previous response",
        _ => w.ToString()
    };
}
