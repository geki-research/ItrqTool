using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

/// <summary>
/// Builds the ISA v01 <see cref="ValidationPipelineProfile{T}"/> from the structure file. The task reads
/// and aligns itself (<see cref="IsaReader"/>, <see cref="IsaAligner"/>) and enters the pipeline at
/// <see cref="ValidationPipeline.RunFromAlignedGated{T}"/>, so the parsing members are inert. Checks on
/// the current response (user decisions 2026-12-18), in report order:
/// <list type="bullet">
/// <item>Every table row: used rows without gaps; the DV of both date columns unchanged.</item>
/// <item>Used rows: name required and unique (trimmed, case-insensitive); date of validation required and
///   conforming to the template's DV; date of cessation optional, conforming when filled, and not
///   before the date of validation; scope required.</item>
/// </list>
/// The task appends content below the table (<see cref="IsaRowOutsideTableCheck"/>) and the cross-year
/// rule (<see cref="IsaAgreementNotListedCheck"/>); both descriptors are registered here.
/// </summary>
public static class IsaV01Profile
{
    public static ValidationPipelineProfile<IsaRow> Build(IsaStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var t = structure.Table!.Columns!;
        var nameCol       = t.Name!.Column!.ToUpperInvariant();
        var validationCol = t.ValidationDate!.Column!.ToUpperInvariant();
        var cessationCol  = t.CessationDate!.Column!.ToUpperInvariant();
        var scopeCol      = t.Scope!.Column!.ToUpperInvariant();

        static bool AnyRow(IsaRow r) => true;
        static bool UsedRow(IsaRow r) => r.IsUsed;

        var extensions = new List<IExtensionCheck<IsaRow>>
        {
            Scoped(new IsaRowGapCheck(nameCol), AnyRow, t.Name.Header!),
            Scoped(RuleChanged("validation-date", validationCol), AnyRow, t.ValidationDate.Header!),
            Scoped(RuleChanged("cessation-date", cessationCol), AnyRow, t.CessationDate.Header!),

            Scoped(new IsaRequiredCell("name", nameCol), UsedRow, t.Name.Header!),
            Scoped(new IsaDuplicateNameCheck(nameCol), UsedRow, t.Name.Header!),
            Scoped(new IsaRequiredCell("validation-date", validationCol), UsedRow, t.ValidationDate.Header!),
            Scoped(Conformance("validation-date", validationCol), UsedRow, t.ValidationDate.Header!),
            Scoped(Conformance("cessation-date", cessationCol), UsedRow, t.CessationDate.Header!),
            Scoped(new IsaDateOrderCheck(validationCol, cessationCol), UsedRow, t.CessationDate.Header!),
            Scoped(new IsaRequiredCell("scope", scopeCol), UsedRow, t.Scope.Header!),
        };

        return new ValidationPipelineProfile<IsaRow>(
            SheetName: structure.SheetName!,
            Layout: new QuestionnaireLayout(nameCol, [], []),
            RecordFactory: _ => throw new InvalidOperationException(
                "ISA reads with IsaReader; RecordFactory is not used"),
            DvRoles: [],
            // The rows below the table and the cross-year rule are reported after the pipeline, in the
            // task; their descriptors are registered here only so the catalogue knows the ids (and
            // SeverityOverrides may target them).
            BaselineDescriptors: [IsaRowOutsideTableCheck.Descriptor, IsaAgreementNotListedCheck.Descriptor],
            RunBaseline: (alignment, emitter) => [],
            Extensions: extensions);
    }

    private static IsaScoped Scoped(IExtensionCheck<IsaRow> check, Func<IsaRow, bool> applies, string questionText) =>
        new(check, applies, questionText);

    // DV conformance of the current value against the TEMPLATE cell's rule; the message names the rule.
    // A blank cell is skipped (the optional cessation date).
    private static DvConformanceCell<IsaRow> Conformance(string role, string column) =>
        new(valueSelector:      r => r.Cell(column)?.Value,
            dvTypeSelector:     r => r.Cell(column)?.DvType,
            dvOperatorSelector: r => r.Cell(column)?.DvOperator,
            dvFormulaSelector:  r => r.Cell(column)?.DvFormula,
            dvFormula2Selector: r => r.Cell(column)?.DvFormula2,
            listValuesSelector: r => r.Cell(column)?.DvListValues,
            providedBySelector: _ => null,
            role:               role,
            column:             column,
            nativeSelector:     r => r.Cell(column)?.NativeValue,
            describeRules:      true);

    // The cell's DV differs from the template's (standard rule 2026-12-17: the message names both rules).
    private static FrozenConstraintCell<IsaRow> RuleChanged(string role, string column) =>
        new(dvTypeSelector:     r => r.Cell(column)?.DvType,
            dvOperatorSelector: r => r.Cell(column)?.DvOperator,
            dvFormulaSelector:  r => r.Cell(column)?.DvFormula,
            dvFormula2Selector: r => r.Cell(column)?.DvFormula2,
            providedBySelector: _ => null,
            role:               role,
            column:             column);
}
