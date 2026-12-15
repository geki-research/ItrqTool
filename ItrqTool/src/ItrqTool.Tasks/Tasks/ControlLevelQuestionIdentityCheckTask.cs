using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks.IdentityCheck;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// CLQ identity check: compares this year's empty Control Level Questions template with last year's, id first, and
/// reports every id that may no longer mean the same question (see the identity-check skill and
/// <see cref="IdentityCheckRunner"/>). Each year's sheet is described by its own structure file; any
/// shipped version pair can be compared.
/// </summary>
public sealed class ControlLevelQuestionIdentityCheckTask : IWorkflowTask
{
    private readonly IdentityCheckRunner _runner;

    public ControlLevelQuestionIdentityCheckTask(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        IHtmlIdentityCheckReportWriter reportWriter,
        ILogger<ControlLevelQuestionIdentityCheckTask> logger)
    {
        _runner = new IdentityCheckRunner(structureReader, strategies.ToList(), reportWriter, logger);
    }

    public string TaskType => "ControlLevelQuestionIdentityCheck";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        _runner.RunAsync(ctx, "Control Level Questions", json => new ClqIdentitySheet(ClqStructureLoader.Load(json)), ct);
}
