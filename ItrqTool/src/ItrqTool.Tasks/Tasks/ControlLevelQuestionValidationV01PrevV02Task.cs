using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks;

/// <summary>
/// CLQ v01 validation against a v02 previous year. Reads a v01 current response, the v01 empty template and a
/// v02 previous response; parses and DV-patches each with its own version's profile, lifts the v02 previous into
/// v01 shape (<see cref="ClqV02ToV01Lift"/>), aligns (cross-year by XrefId only, as every CLQ task), and writes a
/// <see cref="ValidationReport"/> JSON to the <c>report</c> output.
/// </summary>
/// <remarks>
/// Mirrors <c>ControlLevelQuestionValidationV01Task</c> (same profile, same finding ids, same cross-year matching),
/// differing only in the previous year's version. The previous year's answer-stability ratings are not read.
/// <para>
/// Parameters: <c>currentStructureFullFilename</c> (CLQ v01 structure file, e.g. <c>configs/clq-v01.json</c>;
/// governs the current response and the template) and <c>previousStructureFullFilename</c> (CLQ v02 structure
/// file, e.g. <c>configs/clq-v02.json</c>; governs the previous response). Each states its version's sheet,
/// columns, chapters, sections and the headers the structure gate checks (see <see cref="ClqStructure"/>);
/// both are absolute, or relative to the application directory (AppContext.BaseDirectory). Task settings:
/// <c>allowedAnswers</c>, <c>deviationThreshold</c> and
/// <c>checkLastYearsAnswerColumn</c> (required) and <c>severityOverrides</c> (optional;
/// <c>allowedStabilityAnswers</c> is v02's and rejected here) — see <see cref="ClqValidationTaskSettings"/>.
/// Optional <c>allowedEmptyAnswersFullFilename</c>: an <see cref="AllowedEmptyAnswerList"/> file
/// (questionnaire <c>clq</c>, version <c>v01</c> — the CURRENT structure file's) listing the questions, by
/// XrefId, whose answer cells may be blank; every listed question must exist in the
/// empty template, or the task fails.
/// Optional <c>requestedDataNotApplicable</c>: the <c>RequestedData</c> text of findings the requested data
/// does not apply to (default <c>N/A</c>; see <see cref="RequestedDataParameter"/>).
/// Inputs: <c>currentResponse</c>, <c>emptyTemplate</c>, <c>previousResponse</c>.
/// Output: <c>report</c>.
/// Succeeded semantics: false only on missing/invalid parameters, missing inputs/files, an invalid
/// structure file, a schema asset error, or an unexpected exception (e.g. a missing sheet).
/// A Fatal finding does NOT fail the task.
/// </para>
/// </remarks>
public sealed class ControlLevelQuestionValidationV01PrevV02Task : IWorkflowTask
{
    private const string CurrentVersion  = "v01";
    private const string PreviousVersion = "v02";

    private readonly IExcelStructureReader _structureReader;
    private readonly OverlappingRuleCollector _overlappingRules;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly ILogger<ControlLevelQuestionValidationV01PrevV02Task> _logger;

    public ControlLevelQuestionValidationV01PrevV02Task(
        IExcelStructureReader structureReader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        ILogger<ControlLevelQuestionValidationV01PrevV02Task> logger)
    {
        _structureReader = _overlappingRules = new OverlappingRuleCollector(structureReader);
        _strategies = strategies.ToList();
        _logger = logger;
    }

    public string TaskType => "ControlLevelQuestionValidation_v01_prev_v02";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct) =>
        _overlappingRules.RunAsync(ctx, ct, ValidateAsync);

    private async Task<TaskResult> ValidateAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            var missingParams = new List<string>();
            if (!TryGetParam(ctx, "currentStructureFullFilename", out var currentStructureRaw))
                missingParams.Add("currentStructureFullFilename");
            if (!TryGetParam(ctx, "previousStructureFullFilename", out var previousStructureRaw))
                missingParams.Add("previousStructureFullFilename");
            if (missingParams.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }
            var currentStructurePath  = ConfigPathResolver.Resolve(currentStructureRaw);
            var previousStructurePath = ConfigPathResolver.Resolve(previousStructureRaw);

            var parameterErrors = ClqValidationTaskSettings.TryParse(ctx.Parameters, withStability: false, out var settings);
            if (parameterErrors.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "Invalid task parameter(s): " + string.Join(" ", parameterErrors), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Optional: questions the current response may leave empty (AllowedEmptyAnswerList).
            var allowedEmptyPath = TryGetParam(ctx, "allowedEmptyAnswersFullFilename", out var allowedEmptyRaw)
                ? ConfigPathResolver.Resolve(allowedEmptyRaw)
                : null;

            if (!TryGetInput(ctx, "currentResponse", out var currentPath, messages) ||
                !TryGetInput(ctx, "emptyTemplate", out var templatePath, messages) ||
                !TryGetInput(ctx, "previousResponse", out var previousPath, messages))
            {
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var reportPath = ctx.OutputPaths["report"];

            var missing = new List<string>();
            if (!File.Exists(currentStructurePath))  missing.Add($"currentStructureFullFilename: {currentStructurePath}");
            if (!File.Exists(previousStructurePath)) missing.Add($"previousStructureFullFilename: {previousStructurePath}");
            if (allowedEmptyPath is not null && !File.Exists(allowedEmptyPath))
                missing.Add($"allowedEmptyAnswersFullFilename: {allowedEmptyPath}");
            if (!File.Exists(currentPath))  missing.Add($"currentResponse: {currentPath}");
            if (!File.Exists(templatePath)) missing.Add($"emptyTemplate: {templatePath}");
            if (!File.Exists(previousPath)) missing.Add($"previousResponse: {previousPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing), DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            var structure = await LoadStructureAsync(currentStructurePath, CurrentVersion, messages, ct);
            if (structure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            var previousStructure = await LoadStructureAsync(previousStructurePath, PreviousVersion, messages, ct);
            if (previousStructure is null)
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);

            // The task settings govern the findings; the previous config is used for its geometry only
            // (sheet, layout, record factory, DV-role columns).
            var config = structure.ToV01Config(settings!);
            var previousConfig = previousStructure.ToV02Config(settings!);

            AllowedEmptyAnswerList? allowedEmpty = null;
            if (allowedEmptyPath is not null)
            {
                try
                {
                    var allowedEmptyJson = await JsonTextFile.ReadAsync(allowedEmptyPath, ct);
                    allowedEmpty = AllowedEmptyAnswerList.Load(allowedEmptyJson, structure.SchemaRef);
                }
                catch (ConfigException ex)
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Allowed-empty answers file error ({allowedEmptyPath}): {ex.Message}", DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }
            }

            ct.ThrowIfCancellationRequested();

            // RequestedData of findings it does not apply to (node parameter; default "N/A").
            var requestedDataNotApplicable = RequestedDataParameter.Read(ctx.Parameters);
            var profile = ClqV01Profile.Build(config, previousConfig.XrefIdColumn, allowedEmpty?.Keys)
                with { RequestedDataNotApplicable = requestedDataNotApplicable };
            var previousProfile = ClqV02Profile.Build(previousConfig);

            // The structure gate checks the headers stated in the two structure files themselves.
            var mediator = new InMemoryWorksheetStructureMediator(
                _structureReader, _strategies,
                new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
                {
                    [structure.SchemaRef]         = structure.ToWorksheetSchema(),
                    [previousStructure.SchemaRef] = previousStructure.ToWorksheetSchema(),
                });
            var gate = StructureGate.VerifyAll(mediator, new[] {
                (currentPath,  structure.SchemaRef),
                (templatePath, structure.SchemaRef),
                (previousPath, previousStructure.SchemaRef),
            }, requestedDataNotApplicable);
            if (gate.AssetFailed)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Worksheet-structure schema asset error: {gate.AssetErrorReason}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Read once: the section-header stop and the parsers use the same rows.
            var currentRows  = _overlappingRules.ReadRows(currentPath,  profile.SheetName, profile.Layout);
            var templateRows = _overlappingRules.ReadRows(templatePath, profile.SheetName, profile.Layout);
            var previousRows = _overlappingRules.ReadRows(previousPath, previousProfile.SheetName, previousProfile.Layout);
            ct.ThrowIfCancellationRequested();

            // A wrong or empty chapter or section header in any workbook ends the run: the declared rows do not fit the sheet.
            var headerFindings = SectionHeaderGate.Verify(
                new(currentRows,  structure.Columns!.Text!.Column!,         structure.NameExpectations()),
                new(templateRows, structure.Columns!.Text!.Column!,         structure.NameExpectations()),
                new(previousRows, previousStructure.Columns!.Text!.Column!, previousStructure.NameExpectations()),
                config.SeverityOverrides, requestedDataNotApplicable);
            if (headerFindings.Count > 0)
            {
                await ValidationReportOutput.WriteAsync(reportPath, config.SheetName, TaskType,
                    [.. gate.StructureFindings, .. headerFindings], halted: true, messages, ct);
                return new TaskResult(Succeeded: true, messages, sw.Elapsed);
            }

            var current  = ParsePatch(currentPath,  currentRows,  profile, messages);
            var template = ParsePatch(templatePath, templateRows, profile, messages);
            var previous = ClqV02ToV01Lift.Lift(ParsePatch(previousPath, previousRows, previousProfile, messages));

            ct.ThrowIfCancellationRequested();

            // Every listed allowed-empty question must exist in the empty template, so a typo cannot
            // silently stop protecting a question. Skipped when the template cannot be trusted (it failed
            // the structure gate or has a blank or duplicated XrefId): that run already reports it.
            if (allowedEmpty is not null && gate.StructureFindings.Count == 0 && HasCleanKeys(template))
            {
                var unknown = allowedEmpty.NotIn(template.Select(q => q.XrefId!));
                if (unknown.Count > 0)
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Allowed-empty answers file error ({allowedEmptyPath}): not in the empty template: " +
                        $"{string.Join(", ", unknown)}.", DateTimeOffset.Now));
                    return new TaskResult(Succeeded: false, messages, sw.Elapsed);
                }
            }

            IReadOnlyList<ValidationFinding> pipelineFindings;
            try
            {
                pipelineFindings = ValidationPipeline.RunFromParsed(
                    current, template, previous, profile, config.SeverityOverrides, messages, ct);
            }
            catch (ConfigException ex)
            {
                // Unknown severityOverrides ids are only known once the finding catalogue is assembled.
                messages.Add(new(MessageSeverity.Error,
                    $"Invalid task parameter(s): {ex.Message}", DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            var findings = gate.StructureFindings.Count == 0
                ? pipelineFindings
                : gate.StructureFindings.Concat(pipelineFindings).ToList();
            await ValidationReportOutput.WriteAsync(
                reportPath, config.SheetName, TaskType, findings, halted: false, messages, ct);

            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            ctx.Logger.LogError(ex, "CLQ v01 (previous v02) validation failed: {Message}", ex.Message);
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    // Loads a CLQ structure file of the given version. A problem is reported as one Error message and null is returned.
    private static async Task<ClqStructure?> LoadStructureAsync(
        string path, string version, List<TaskMessage> messages, CancellationToken ct)
    {
        try
        {
            var json = await JsonTextFile.ReadAsync(path, ct);
            return ClqStructureLoader.Load(json, version);
        }
        catch (ConfigException ex)
        {
            messages.Add(new(MessageSeverity.Error,
                $"Structure file error ({path}): {ex.Message}", DateTimeOffset.Now));
            return null;
        }
    }

    // Parse the rows and patch each DV role of one workbook with its own version's profile.
    private IReadOnlyList<T> ParsePatch<T>(
        string path, IReadOnlyList<ExcelRowStructure> rows, ValidationPipelineProfile<T> profile, ICollection<TaskMessage> messages)
        where T : class, IAlignmentIdentity
    {
        var parsed = QuestionParser.Parse(rows, profile.Layout, profile.RecordFactory, messages, profile.QuestionIdColumn);
        foreach (var (column, applyDv) in profile.DvRoles)
            parsed = DvPatcher.Patch(_structureReader, path, profile.SheetName, column, parsed, applyDv);
        return parsed;
    }

    // True when every question of the workbook has a non-blank XrefId that no other question shares.
    private static bool HasCleanKeys(IReadOnlyList<ClqV01Question> questions) =>
        questions.All(q => !string.IsNullOrWhiteSpace(q.XrefId))
        && questions.Select(q => q.XrefId).Distinct(StringComparer.Ordinal).Count() == questions.Count;

    private static bool TryGetParam(TaskExecutionContext ctx, string key, out string value)
    {
        if (ctx.Parameters.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static bool TryGetInput(
        TaskExecutionContext ctx, string key, out string value, List<TaskMessage> messages)
    {
        if (ctx.InputPaths.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        messages.Add(new(MessageSeverity.Error,
            $"Required input missing or empty: {key}.", DateTimeOffset.Now));
        value = string.Empty;
        return false;
    }
}
