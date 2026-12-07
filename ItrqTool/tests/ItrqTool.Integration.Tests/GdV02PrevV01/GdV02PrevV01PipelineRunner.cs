using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation;
using Microsoft.Extensions.Logging.Abstractions;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Direct-pipeline run-helper for GD v02 validation with a v01 previous year. Mirrors the
/// composition of <c>GeneralDataValidationV02PrevV01Task</c> (minus the structure gate and the
/// report file): v02 parse ×2 + v01 parse ×1 → section-header gate → v02 / v01 DV patch → lift the
/// previous → <see cref="GdV02Aligner"/> → <see cref="ValidationPipeline.RunFromAlignedGated{T}"/>.
/// Uses a real <see cref="ClosedXmlExcelStructureReader"/>.
/// </summary>
public static class GdV02PrevV01PipelineRunner
{
    public static ValidationRunResult Run(string currentPath, string templatePath, string previousPath)
        => Run(GdV02PrevV01BaselineFactory.Config(), GdV02PrevV01BaselineFactory.PreviousConfig(),
               currentPath, templatePath, previousPath);

    public static ValidationRunResult Run(
        GdV02Config config, GdV01Config previousConfig,
        string currentPath, string templatePath, string previousPath)
    {
        var profile        = GdV02Profile.Build(config, previousConfig.XrefIdColumn);
        var previousLayout = GdV01Profile.Build(previousConfig).Layout;
        var reader   = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        var messages = new List<TaskMessage>();
        var overrides = new Dictionary<string, FindingEvaluation>(StringComparer.Ordinal);

        var cur = GdV02QuestionParser.Parse(reader.ReadRows(currentPath,  config.SheetName), profile.Layout, config, messages);
        var tmp = GdV02QuestionParser.Parse(reader.ReadRows(templatePath, config.SheetName), profile.Layout, config, messages);
        var prv = GdV01QuestionParser.Parse(reader.ReadRows(previousPath, previousConfig.SheetName), previousLayout, previousConfig, messages);

        var headerFindings = GdSectionHeaderGate.Verify(
            cur.SectionHeaderMismatches, tmp.SectionHeaderMismatches, prv.SectionHeaderMismatches, overrides);
        if (headerFindings.Count > 0)
            return new ValidationRunResult(headerFindings, Halted: true);

        var patchedCurrent  = cur with { Questions = GdV02DvPatcher.Patch(reader, currentPath,  config.SheetName, config, cur.Questions) };
        var patchedTemplate = tmp with { Questions = GdV02DvPatcher.Patch(reader, templatePath, config.SheetName, config, tmp.Questions) };
        var patchedPrevious = prv with { Questions = GdDvPatcher.Patch(reader, previousPath, previousConfig.SheetName, previousConfig, prv.Questions) };

        var alignment = GdV02Aligner.Align(patchedCurrent, patchedTemplate, GdV01ToV02Lift.Lift(patchedPrevious));

        return ValidationPipeline.RunFromAlignedGated(alignment, profile, overrides, messages, CancellationToken.None);
    }
}
