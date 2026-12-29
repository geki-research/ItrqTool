using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// GCL v02 validation ("Gross costs and losses" sheet, v02 layout: split incident reference, entity codes, totals at configured cells). The pipeline is
/// <see cref="GclValidationRunner"/> with the v02 structure file and <see cref="GclV02Profile"/>.
/// </summary>
/// <remarks>
/// Parameters: <c>structureFullFilename</c> (GCL v02 structure file, e.g. <c>configs/gcl-v02.json</c>),
/// optional <c>severityOverrides</c> and <c>requestedDataNotApplicable</c>. Inputs: <c>currentResponse</c>,
/// <c>emptyTemplate</c> (no previous response). Output: <c>report</c>. See <see cref="GclValidationRunner"/>
/// for the steps and the Succeeded semantics.
/// </remarks>
public sealed class GrossCostsLossesValidationV02Task : IWorkflowTask
{
    private const string Version = "v02";

    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GrossCostsLossesValidationV02Task> _logger;

    public GrossCostsLossesValidationV02Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GrossCostsLossesValidationV02Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GrossCostsLossesValidation_v02";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        _overlappingRules.RunAsync(ctx, ct, ValidateAsync);

    private Task<TaskResult> ValidateAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        GclValidationRunner.ExecuteAsync(
            ctx, Version, TaskType, GclV02Profile.Build, _structureReader, _strategies, _logger, ct);
}
