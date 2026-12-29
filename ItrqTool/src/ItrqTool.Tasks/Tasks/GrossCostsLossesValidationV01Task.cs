using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// GCL v01 validation ("Gross costs and losses" sheet, v01 layout). The pipeline is
/// <see cref="GclValidationRunner"/> with the v01 structure file and <see cref="GclV01Profile"/>.
/// </summary>
/// <remarks>
/// Parameters: <c>structureFullFilename</c> (GCL v01 structure file, e.g. <c>configs/gcl-v01.json</c>),
/// optional <c>severityOverrides</c> and <c>requestedDataNotApplicable</c>. Inputs: <c>currentResponse</c>,
/// <c>emptyTemplate</c> (no previous response). Output: <c>report</c>. See <see cref="GclValidationRunner"/>
/// for the steps and the Succeeded semantics.
/// </remarks>
public sealed class GrossCostsLossesValidationV01Task : IWorkflowTask
{
    private const string Version = "v01";

    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<GrossCostsLossesValidationV01Task> _logger;

    public GrossCostsLossesValidationV01Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<GrossCostsLossesValidationV01Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "GrossCostsLossesValidation_v01";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        _overlappingRules.RunAsync(ctx, ct, ValidateAsync);

    private Task<TaskResult> ValidateAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        GclValidationRunner.ExecuteAsync(
            ctx, Version, TaskType, GclV01Profile.Build, _structureReader, _strategies, _logger, ct);
}
