using System.Diagnostics;
using System.Globalization;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;
using Microsoft.Extensions.Logging;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// The body every identity check task shares: parameters, structure files, header gate, chapter / section
/// names, comparison and report. A task supplies only its questionnaire name and how to load its structure
/// files.
/// </summary>
/// <remarks>
/// Inputs <c>currentTemplate</c>, <c>previousTemplate</c>; output <c>report</c> (HTML). Parameters
/// <c>currentStructureFullFilename</c>, <c>previousStructureFullFilename</c> (required; absolute, or relative
/// to the application directory), <c>lookalikeThreshold</c> and <c>reportTitle</c> (optional).
/// <para>
/// <c>Succeeded:false</c> only for a missing or invalid parameter, input, structure file or sheet, a schema
/// asset error, a template without any usable id, or an unexpected exception. A header mismatch is reported
/// and the comparison still runs; a chapter or section name mismatch stops the comparison (the declared rows
/// no longer fit) and the report shows only the mismatches. Findings never fail the task.
/// </para>
/// </remarks>
public sealed class IdentityCheckRunner(
    IExcelStructureReader reader,
    IReadOnlyList<ISchemaVerificationStrategy> strategies,
    IHtmlIdentityCheckReportWriter writer,
    ILogger logger)
{
    public const string CurrentStructureKey = "currentStructureFullFilename";
    public const string PreviousStructureKey = "previousStructureFullFilename";
    public const string ThresholdKey = "lookalikeThreshold";
    public const string TitleKey = "reportTitle";

    public async Task<TaskResult> RunAsync(
        TaskExecutionContext ctx,
        string questionnaire,
        Func<string, IIdentitySheet> loadStructure,
        CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();
        TaskResult Fail(string text)
        {
            messages.Add(new(MessageSeverity.Error, text, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }

        try
        {
            var missing = new[] { CurrentStructureKey, PreviousStructureKey }
                .Where(k => !ctx.Parameters.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
            if (missing.Count > 0)
                return Fail($"Required parameter(s) missing or empty: {string.Join(", ", missing)}.");

            var unknown = new List<string>();
            KnownParameters.AddUnknown(ctx.Parameters,
                [CurrentStructureKey, PreviousStructureKey, ThresholdKey, TitleKey], unknown);
            if (unknown.Count > 0)
                return Fail("Invalid task parameter(s): " + string.Join(" ", unknown));

            var threshold = IdentityCheckEngine.DefaultLookalikeThreshold;
            if (ctx.Parameters.TryGetValue(ThresholdKey, out var rawThreshold) && !string.IsNullOrWhiteSpace(rawThreshold)
                && (!double.TryParse(rawThreshold.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out threshold)
                    || !(threshold >= 0 && threshold <= 1)))
                return Fail($"Invalid task parameter: {ThresholdKey} '{rawThreshold}' must be a number from 0 to 1 (use a decimal point, e.g. 0.8).");

            var title = ctx.Parameters.TryGetValue(TitleKey, out var rawTitle) && !string.IsNullOrWhiteSpace(rawTitle)
                ? rawTitle : $"{questionnaire} Identity Check";

            var missingInputs = new[] { "currentTemplate", "previousTemplate" }
                .Where(k => !ctx.InputPaths.TryGetValue(k, out var v) || string.IsNullOrEmpty(v)).ToList();
            if (missingInputs.Count > 0)
                return Fail($"Required input(s) missing or empty: {string.Join(", ", missingInputs)}.");

            var currentPath = ctx.InputPaths["currentTemplate"];
            var previousPath = ctx.InputPaths["previousTemplate"];
            var currentStructurePath = ConfigPathResolver.Resolve(ctx.Parameters[CurrentStructureKey]);
            var previousStructurePath = ConfigPathResolver.Resolve(ctx.Parameters[PreviousStructureKey]);
            var reportPath = ctx.OutputPaths["report"];

            var notFound = new List<string>();
            if (!File.Exists(currentStructurePath)) notFound.Add($"{CurrentStructureKey}: {currentStructurePath}");
            if (!File.Exists(previousStructurePath)) notFound.Add($"{PreviousStructureKey}: {previousStructurePath}");
            if (!File.Exists(currentPath)) notFound.Add($"currentTemplate: {currentPath}");
            if (!File.Exists(previousPath)) notFound.Add($"previousTemplate: {previousPath}");
            if (notFound.Count > 0)
                return Fail("File(s) not found: " + string.Join("; ", notFound));

            ct.ThrowIfCancellationRequested();

            IIdentitySheet current, previous;
            try { current = loadStructure(await JsonTextFile.ReadAsync(currentStructurePath, ct)); }
            catch (ConfigException ex) { return Fail($"Structure file error ({currentStructurePath}): {ex.Message}"); }
            try { previous = loadStructure(await JsonTextFile.ReadAsync(previousStructurePath, ct)); }
            catch (ConfigException ex) { return Fail($"Structure file error ({previousStructurePath}): {ex.Message}"); }

            ct.ThrowIfCancellationRequested();

            // Header gate: one mediator per year, because both files may describe the same version with
            // different headers (the headers name the reference year).
            var problems = new List<string>();
            foreach (var (sheet, path, year) in new[] { (current, currentPath, "This year"), (previous, previousPath, "Last year") })
            {
                var mediator = new InMemoryWorksheetStructureMediator(reader, strategies,
                    new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema> { [sheet.SchemaRef] = sheet.Schema });
                var gate = StructureGate.VerifyAll(mediator, [(path, sheet.SchemaRef)]);
                if (gate.AssetFailed)
                    return Fail($"Worksheet-structure schema asset error: {gate.AssetErrorReason}");
                problems.AddRange(gate.StructureFindings.Select(f => $"{year}: {f.CheckResult}"));
            }

            logger.LogInformation("Reading this year's template: {Path}", currentPath);
            var currentContent = current.Read(reader.ReadRows(currentPath, current.SheetName), messages);
            ct.ThrowIfCancellationRequested();
            logger.LogInformation("Reading last year's template: {Path}", previousPath);
            var previousContent = previous.Read(reader.ReadRows(previousPath, previous.SheetName), messages);
            ct.ThrowIfCancellationRequested();

            var nameProblems = currentContent.NameMismatches.Select(m => Describe("This year", m))
                .Concat(previousContent.NameMismatches.Select(m => Describe("Last year", m)))
                .ToList();
            problems.AddRange(nameProblems);
            var halted = nameProblems.Count > 0;

            // Answer cells play no part in the comparison, but this is where the empty templates are looked at.
            if (!halted)
                foreach (var (sheet, path) in new[] { (current, currentPath), (previous, previousPath) })
                    messages.AddRange(reader.GetOverlappingRules(path, sheet.SheetName)
                        .Where(r => IsInSection(r.Range, sheet.SectionRows))
                        .Select(r => OverlappingRuleMessages.Warning(OverlappingRuleMessages.Describe(Path.GetFileName(path), r))));

            var levels = new List<IdentityReportBuilder.Level>();
            if (!halted)
            {
                foreach (var (content, year) in new[] { (currentContent, "this year's"), (previousContent, "last year's") })
                    if (!content.Questions.Any(q => !string.IsNullOrWhiteSpace(q.Id)))
                        return Fail($"No question with an id was found in {year} template; check the sheet and the structure file.");

                var previousUnusable = previousContent.Unusable.Select(u => u with { Side = IdentitySide.Previous });
                var questionLevel = IdentityCheckEngine.Compare(
                    currentContent.Questions, previousContent.Questions, threshold,
                    currentContent.Unusable.Select(u => u with { Side = IdentitySide.Current }).Concat(previousUnusable).ToList());
                levels.Add(new(null, questionLevel));

                foreach (var m in questionLevel.Matches.Where(m => m.SameId is not null
                             && m.Status is not (IdentityStatus.Conflict or IdentityStatus.NotComparable)))
                {
                    var id = m.Current.Id!;
                    if (currentContent.AnswersNotComparable.Contains(id) || previousContent.AnswersNotComparable.Contains(id))
                        continue;
                    if (currentContent.Answers.TryGetValue(id, out var cur) && previousContent.Answers.TryGetValue(id, out var prv))
                        levels.Add(new(id, IdentityCheckEngine.Compare(cur, prv, threshold)));
                }
            }

            var (entries, retired, unusable) = IdentityReportBuilder.Build(levels);
            writer.WriteReport(new HtmlIdentityCheckReportData(
                Title: title,
                Questionnaire: questionnaire,
                CurrentWorkbookPath: currentPath,
                PreviousWorkbookPath: previousPath,
                CurrentStructure: current.Label,
                PreviousStructure: previous.Label,
                LookalikeThreshold: threshold,
                GeneratedAt: DateTimeOffset.Now,
                StructureProblems: problems,
                Halted: halted,
                Entries: entries,
                Retired: retired,
                Unusable: unusable), reportPath);

            foreach (var p in problems)
                messages.Add(new(MessageSeverity.Error, p, DateTimeOffset.Now));

            if (halted)
            {
                messages.Add(new(MessageSeverity.Error,
                    "Comparison stopped: chapter or section names differ from the structure files, so the declared rows " +
                    "do not fit the sheet. Correct the structure file of that year and run again.", DateTimeOffset.Now));
            }
            else
            {
                int Count(string kind) => entries.Count(e => e.Kind == kind);
                var flagged = entries.Count(e => e.Flagged);
                var unusableCount = unusable.Count + Count("not-comparable");
                messages.Add(new(flagged + unusableCount > 0 ? MessageSeverity.Warning : MessageSeverity.Info,
                    $"{flagged} id(s) to review: {Count("conflict")} conflict(s), {Count("new-id-lookalike")} new id(s) with " +
                    $"known wording, {Count("wording-changed")} wording change(s); {unusableCount} unusable id(s); " +
                    $"{Count("unchanged")} unchanged.", DateTimeOffset.Now));
            }
            messages.Add(new(MessageSeverity.Info, $"Report written to {Path.GetFileName(reportPath)}.", DateTimeOffset.Now));
            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Questionnaire} identity check failed: {Message}", questionnaire, ex.Message);
            return Fail(ex.Message);
        }
    }

    private static bool IsInSection(string range, IReadOnlyList<(int First, int Last)> sections)
    {
        var rows = range.Split(':').Select(a => A1Address.TryParseCell(a, out _, out _, out var row, out _) ? row : 0).ToList();
        return sections.Any(s => rows[0] <= s.Last && rows[^1] >= s.First);
    }

    private static string Describe(string year, StructureNameMismatch m) =>
        $"{year}: the {m.Kind} name at {m.Cell} is {(m.ActualName is null ? "blank" : $"'{m.ActualName}'")}; " +
        $"the structure file expects '{m.ExpectedName}'.";
}
