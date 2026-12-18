using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

/// <summary>
/// Builds the GCL v01 <see cref="ValidationPipelineProfile{T}"/> from the structure file. The task reads,
/// gates and aligns itself (<see cref="GclReader"/>, <see cref="GclLabelGate"/>, <see cref="GclAligner"/>)
/// and enters the pipeline at <see cref="ValidationPipeline.RunFromAlignedGated{T}"/>, so the parsing
/// members are inert. Checks on the current response (user decisions 2026-12-18), in report order:
/// <list type="bullet">
/// <item>Fields: reference year, year type and reference period required (a placeholder counts as
///   missing); year type and reference period conform to the template's DV and keep it.</item>
/// <item>Totals: both required, a number, not below 0, and equal to the sum of the used incident rows.</item>
/// <item>Incident table: numbers unchanged (every row); used rows without gaps; DV of the submission
///   date unchanged (every row); in a used row the date, reference, gross costs and recoveries are
///   required, the date conforms to the template's DV, the reference is unique, the amounts are numbers
///   not below 0 (0 is allowed).</item>
/// </list>
/// The comments field is not checked; there is no cross-year check. Content below the table is reported
/// by the task (<see cref="GclRowOutsideTableCheck"/>, registered here).
/// </summary>
public static class GclV01Profile
{
    public static ValidationPipelineProfile<GclRow> Build(GclStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var f = structure.Fields!;
        var valueCol = f.ValueColumn!.ToUpperInvariant();
        var t = structure.Table!.Columns!;
        var numberCol = t.Number!.Column!.ToUpperInvariant();
        var dateCol   = t.SubmissionDate!.Column!.ToUpperInvariant();
        var refCol    = t.IncidentReference!.Column!.ToUpperInvariant();
        var grossCol  = t.GrossCosts!.Column!.ToUpperInvariant();
        var recovCol  = t.Recoveries!.Column!.ToUpperInvariant();
        var totalsLabel = structure.Totals!.Label!;
        int first = structure.Table.FirstRow!.Value, last = structure.Table.LastRow!.Value;

        static Func<GclRow, bool> Field(string role) => r => r.Kind == GclRowKind.Field && r.Role == role;
        static bool Totals(GclRow r) => r.Kind == GclRowKind.Totals;
        static bool AnyIncident(GclRow r) => r.Kind == GclRowKind.Incident;
        static bool UsedIncident(GclRow r) => r.Kind == GclRowKind.Incident && r.IsUsed;

        var extensions = new List<IExtensionCheck<GclRow>>
        {
            Scoped(new GclRequiredCell("reference-year", valueCol), Field("referenceYear")),
        };
        foreach (var (role, fieldRole) in new[] { ("year-type", "yearType"), ("reference-period", "referencePeriod") })
        {
            extensions.Add(Scoped(new GclRequiredCell(role, valueCol), Field(fieldRole)));
            extensions.Add(Scoped(Conformance(role, valueCol), Field(fieldRole)));
            extensions.Add(Scoped(RuleChanged(role, valueCol), Field(fieldRole)));
        }

        foreach (var (role, col, header) in new[]
                 {
                     ("total-gross-costs", grossCol, t.GrossCosts.Header!),
                     ("total-recoveries",  recovCol, t.Recoveries.Header!),
                 })
        {
            var text = $"{totalsLabel}: {header}";
            extensions.Add(Scoped(new GclRequiredCell(role, col), Totals, text));
            extensions.Add(Scoped(new GclNumberCell(role, col), Totals, text));
        }
        extensions.Add(Scoped(new GclTotalSumCheck("total-gross-costs", grossCol, first, last), _ => true,
            $"{totalsLabel}: {t.GrossCosts.Header}"));
        extensions.Add(Scoped(new GclTotalSumCheck("total-recoveries", recovCol, first, last), _ => true,
            $"{totalsLabel}: {t.Recoveries.Header}"));

        extensions.Add(Scoped(new GclIncidentNumberFrozenCheck(numberCol), AnyIncident, t.Number.Header!));
        extensions.Add(Scoped(new GclRowGapCheck(numberCol), AnyIncident, t.Number.Header!));
        extensions.Add(Scoped(RuleChanged("submission-date", dateCol), AnyIncident, t.SubmissionDate.Header!));
        extensions.Add(Scoped(new GclRequiredCell("submission-date", dateCol), UsedIncident, t.SubmissionDate.Header!));
        extensions.Add(Scoped(Conformance("submission-date", dateCol), UsedIncident, t.SubmissionDate.Header!));
        extensions.Add(Scoped(new GclRequiredCell("incident-reference", refCol), UsedIncident, t.IncidentReference.Header!));
        extensions.Add(Scoped(new GclDuplicateReferenceCheck(refCol), UsedIncident, t.IncidentReference.Header!));
        foreach (var (role, col, header) in new[]
                 {
                     ("gross-costs", grossCol, t.GrossCosts.Header!),
                     ("recoveries",  recovCol, t.Recoveries.Header!),
                 })
        {
            extensions.Add(Scoped(new GclRequiredCell(role, col), UsedIncident, header));
            extensions.Add(Scoped(new GclNumberCell(role, col), UsedIncident, header));
        }

        return new ValidationPipelineProfile<GclRow>(
            SheetName: structure.SheetName!,
            Layout: new QuestionnaireLayout(numberCol, [], []),
            RecordFactory: _ => throw new InvalidOperationException(
                "GCL reads with GclReader; RecordFactory is not used"),
            DvRoles: [],
            // The label gate runs pre-align and the rows below the table are reported after the
            // pipeline, both in the task; their descriptors are registered here only so the catalogue
            // knows the ids (and SeverityOverrides may target them).
            BaselineDescriptors: [GclLabelGate.Descriptor, GclRowOutsideTableCheck.Descriptor],
            RunBaseline: (alignment, emitter) => [],
            Extensions: extensions);
    }

    private static GclScoped Scoped(IExtensionCheck<GclRow> check, Func<GclRow, bool> applies, string? questionText = null) =>
        new(check, applies, questionText);

    // DV conformance of the current value against the TEMPLATE cell's rule; the message names the rule.
    private static DvConformanceCell<GclRow> Conformance(string role, string column) =>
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
    private static FrozenConstraintCell<GclRow> RuleChanged(string role, string column) =>
        new(dvTypeSelector:     r => r.Cell(column)?.DvType,
            dvOperatorSelector: r => r.Cell(column)?.DvOperator,
            dvFormulaSelector:  r => r.Cell(column)?.DvFormula,
            dvFormula2Selector: r => r.Cell(column)?.DvFormula2,
            providedBySelector: _ => null,
            role:               role,
            column:             column);
}
