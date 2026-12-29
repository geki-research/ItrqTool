using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.GeneralDataDiff;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks;

public sealed class GeneralDataDiffTask : IWorkflowTask
{
    private const string DefaultReportTitle = "General Data Diff Report";

    private readonly IExcelStructureReader _structureReader;
    private readonly IHtmlGeneralDataDiffReportWriter _htmlReportWriter;
    private readonly ILogger<GeneralDataDiffTask> _logger;

    public GeneralDataDiffTask(
        IExcelStructureReader structureReader,
        IHtmlGeneralDataDiffReportWriter htmlReportWriter,
        ILogger<GeneralDataDiffTask> logger)
    {
        _structureReader = structureReader;
        _htmlReportWriter = htmlReportWriter;
        _logger = logger;
    }

    public string TaskType => "GeneralDataDiff";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            var missingParams = new List<string>();
            if (!TryGetParam(ctx, "previousWorkbookFullFilename", out var previousPath))
                missingParams.Add("previousWorkbookFullFilename");
            if (!TryGetParam(ctx, "currentWorkbookFullFilename", out var currentPath))
                missingParams.Add("currentWorkbookFullFilename");
            if (!TryGetParam(ctx, "previousConfigurationFullFilename", out var previousConfigPathRaw))
                missingParams.Add("previousConfigurationFullFilename");
            if (!TryGetParam(ctx, "currentConfigurationFullFilename", out var currentConfigPathRaw))
                missingParams.Add("currentConfigurationFullFilename");

            if (missingParams.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Required parameter(s) missing or empty: {string.Join(", ", missingParams)}.",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var previousConfigPath = ConfigPathResolver.Resolve(previousConfigPathRaw);
            var currentConfigPath = ConfigPathResolver.Resolve(currentConfigPathRaw);

            ctx.Parameters.TryGetValue("reportTitle", out var reportTitleRaw);
            var reportTitle = string.IsNullOrWhiteSpace(reportTitleRaw)
                ? DefaultReportTitle
                : reportTitleRaw;

            var missing = new List<string>();
            if (!File.Exists(previousPath))       missing.Add($"previousWorkbookFullFilename: {previousPath}");
            if (!File.Exists(currentPath))        missing.Add($"currentWorkbookFullFilename: {currentPath}");
            if (!File.Exists(previousConfigPath)) missing.Add($"previousConfigurationFullFilename: {previousConfigPath}");
            if (!File.Exists(currentConfigPath))  missing.Add($"currentConfigurationFullFilename: {currentConfigPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing),
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            // Change 1: a config that deserializes to null (file empty or literal `null`) is a
            // hard error. Intercept it at the deserialization site, before the Change-2 branch,
            // so null never falls through to the zero-content Warning.
            var previousConfigJson = await JsonTextFile.ReadAsync(previousConfigPath, ct);
            var previousConfig = DiffLayoutFile.Parse<GeneralDataConfig>(previousConfigJson, previousConfigPath);
            if (previousConfig is null)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Previous configuration is null (file is empty or contains literal 'null'): {previousConfigPath}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var currentConfigJson = await JsonTextFile.ReadAsync(currentConfigPath, ct);
            var currentConfig = DiffLayoutFile.Parse<GeneralDataConfig>(currentConfigJson, currentConfigPath);
            if (currentConfig is null)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Current configuration is null (file is empty or contains literal 'null'): {currentConfigPath}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            // Change 2: a config that resolves to zero sections describes nothing to compare.
            // Surface a Warning but continue — the 0/0/0/0 diff is still produced.
            if (previousConfig.ParsedSections.Count == 0)
                messages.Add(new(MessageSeverity.Warning,
                    $"Previous configuration describes no sections to compare (empty sectionRows): {previousConfigPath}",
                    DateTimeOffset.Now));
            if (currentConfig.ParsedSections.Count == 0)
                messages.Add(new(MessageSeverity.Warning,
                    $"Current configuration describes no sections to compare (empty sectionRows): {currentConfigPath}",
                    DateTimeOffset.Now));

            _logger.LogInformation("Reading previous workbook: {Path}", previousPath);
            var previousSheet = Source("Previous", previousPath, previousConfig);
            var previousRows = DiffSheetReader.ReadRows(_structureReader, previousSheet);

            _logger.LogInformation("Reading current workbook: {Path}", currentPath);
            var currentSheet = Source("Current", currentPath, currentConfig);
            var currentRows = DiffSheetReader.ReadRows(_structureReader, currentSheet);

            ct.ThrowIfCancellationRequested();

            // What cannot be compared (warnings) and what is not compared (notices) goes into the messages and
            // the report alike.
            var warnings = new List<string>();
            var notices = new List<string>();
            var previousLists = DiffSheetReader.ReadLists(_structureReader, previousSheet, previousRows, warnings);
            var currentLists = DiffSheetReader.ReadLists(_structureReader, currentSheet, currentRows, warnings);
            warnings.AddRange(DiffSheetReader.FindOverlappingRules(previousSheet, previousRows));
            warnings.AddRange(DiffSheetReader.FindOverlappingRules(currentSheet, currentRows));
            var additionalNames = DiffSheetReader.PairAdditionalColumns(previousConfig, currentConfig, notices);
            notices.AddRange(DiffSheetReader.FindUncovered(
                _structureReader, previousSheet, previousRows, currentSheet, currentRows));
            messages.AddRange(DiffReportMapping.Messages(warnings, notices));

            ct.ThrowIfCancellationRequested();

            // The parser surfaces config↔workbook mismatches (expected-but-unusable question
            // rows, absent span rows) into the shared message list; these colour the live log
            // but do NOT fail the task.
            var previousQuestions = GeneralDataQuestionParser.Parse(
                previousRows, previousConfig, messages, previousLists, additionalNames);
            var currentQuestions  = GeneralDataQuestionParser.Parse(
                currentRows, currentConfig, messages, currentLists, additionalNames);

            _logger.LogInformation("Parsed {PreviousCount} questions from previous workbook.", previousQuestions.Count);
            _logger.LogInformation("Parsed {CurrentCount} questions from current workbook.", currentQuestions.Count);

            _logger.LogInformation("Running GeneralDataDiffEngine.");
            var diff = GeneralDataDiffEngine.Diff(previousQuestions, currentQuestions, ct);

            ct.ThrowIfCancellationRequested();

            var reportPath = ctx.OutputPaths["report"];
            var reportData = BuildReportData(reportTitle, previousPath, currentPath, diff, [.. warnings, .. notices],
                previousConfig.ExplanationColumn, currentConfig.ExplanationColumn);
            _htmlReportWriter.WriteReport(reportData, reportPath);

            messages.Add(new(MessageSeverity.Info,
                $"Compared {previousQuestions.Count} questions across 1 sheet.",
                DateTimeOffset.Now));
            messages.Add(new(MessageSeverity.Info,
                $"Found {diff.Added.Count} added, {diff.Removed.Count} removed, " +
                $"{diff.Changed.Count} changed, {diff.Unchanged.Count} unchanged.",
                DateTimeOffset.Now));
            messages.Add(new(MessageSeverity.Info,
                $"Report written to {Path.GetFileName(reportPath)}",
                DateTimeOffset.Now));

            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }

    private static DiffSheetSource Source(string label, string path, GeneralDataConfig config)
        => new(label, path, config.SheetName, config,
            config.ParsedSections.SelectMany(s => s.Questions)
                .SelectMany(q => Enumerable.Range(q.FirstRow, q.RowSpan)).ToHashSet(),
            config.ParsedSections.Select(s => s.SectionRow).ToHashSet());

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

    private static HtmlDiffGeneralDataReportData BuildReportData(
        string title,
        string previousWorkbookPath,
        string currentWorkbookPath,
        DiffResult diff,
        IReadOnlyList<string> notices,
        string previousExplanationColumn,
        string currentExplanationColumn)
    {
        var added = diff.Added
            .Select(a => MapQuestion(a.Question))
            .ToList();

        var removed = diff.Removed
            .Select(r => MapQuestion(r.Question))
            .ToList();

        var changed = diff.Changed
            .Select(c => new HtmlDiffGeneralDataChangedQuestion(
                Section:                  c.OldQuestion.SectionName,
                PreviousRowNumber:        c.OldQuestion.RowNumber,
                CurrentRowNumber:         c.NewQuestion.RowNumber,
                PreviousNumber:           c.OldQuestion.QuestionNumber,
                CurrentNumber:            c.NewQuestion.QuestionNumber,
                OldText:                  c.OldQuestion.QuestionText,
                NewText:                  c.NewQuestion.QuestionText,
                SimilarityScore:          c.SimilarityScore,
                SecondBestSimilarity:     c.SecondBestSimilarity,
                TextChanged:              c.TextChanged,
                NumberChanged:            c.NumberChanged,
                AnswerCellsChanged:       c.AnswerCellsChanged,
                ExplanationCellsChanged:  c.ExplanationCellsChanged,
                AnswerCellChanges:        c.AnswerCellChanges.Select(MapAnswerChange).ToList(),
                ExplanationCellChanges:   c.ExplanationCellChanges.Select(MapExplanationChange).ToList(),
                OtherCellChanges:         DiffReportMapping.Changes(c.OtherCellChanges),
                CurrentSection:           DiffReportMapping.IfDifferent(c.NewQuestion.SectionName, c.OldQuestion.SectionName),
                SectionChanged:           c.SectionChanged))
            .ToList();

        var unchanged = diff.Unchanged
            .Select(u => new HtmlDiffGeneralDataUnchangedQuestion(
                Section:               u.Question.SectionName,
                PreviousRowNumber:     u.PreviousRowNumber,
                CurrentRowNumber:      u.Question.RowNumber,
                QuestionNumber:        u.Question.QuestionNumber,
                QuestionText:          u.Question.QuestionText,
                RowNumberLabels:       u.Question.RowNumberLabels,
                AnswerCells:           u.Question.AnswerCells.Select(MapAnswerCell).ToList(),
                ExplanationCells:      u.Question.ExplanationCells.Select(MapExplanationCell).ToList(),
                SimilarityScore:       1.0,
                SecondBestSimilarity:  u.SecondBestSimilarity,
                OtherCells:            DiffReportMapping.Cells(u.Question.OtherCells),
                PreviousSection:       DiffReportMapping.IfDifferent(u.PreviousQuestion.SectionName, u.Question.SectionName),
                PreviousAnswerCells:      u.PreviousQuestion.AnswerCells.Select(MapAnswerCell).ToList(),
                PreviousExplanationCells: u.PreviousQuestion.ExplanationCells.Select(MapExplanationCell).ToList(),
                PreviousOtherCells:       DiffReportMapping.Cells(u.PreviousQuestion.OtherCells)))
            .ToList();

        return new HtmlDiffGeneralDataReportData(
            title,
            previousWorkbookPath,
            currentWorkbookPath,
            DateTimeOffset.Now,
            added,
            removed,
            changed,
            unchanged,
            [.. DiffReportMapping.Renames("Section", diff.RenamedSections)],
            notices,
            previousExplanationColumn.ToUpperInvariant(),
            currentExplanationColumn.ToUpperInvariant());
    }

    private static HtmlDiffGeneralDataQuestion MapQuestion(GeneralDataQuestion q)
        => new(
            QuestionNumber:   q.QuestionNumber,
            Section:          q.SectionName,
            RowNumber:        q.RowNumber,
            QuestionText:     q.QuestionText,
            RowNumberLabels:  q.RowNumberLabels,
            AnswerCells:      q.AnswerCells.Select(MapAnswerCell).ToList(),
            ExplanationCells: q.ExplanationCells.Select(MapExplanationCell).ToList(),
            OtherCells:       DiffReportMapping.Cells(q.OtherCells));

    private static HtmlDiffGeneralDataAnswerCell MapAnswerCell(GeneralDataAnswerCell c)
        => new(
            RowOffset:  c.RowOffset,
            Column:     c.Column,
            Text:       c.Text,
            DvDisplay:  c.Rules.DvDisplay,
            CfDisplay:  c.Rules.CfDisplay);

    private static HtmlDiffGeneralDataExplanationCell MapExplanationCell(GeneralDataExplanationCell c)
        => new(
            RowOffset:  c.RowOffset,
            Text:       c.Text,
            DvDisplay:  c.Rules.DvDisplay,
            CfDisplay:  c.Rules.CfDisplay);

    private static HtmlDiffAnswerCellChange MapAnswerChange(AnswerCellChange ch)
        => new(
            RowOffset:      ch.RowOffset,
            Column:         ch.Column,
            OldText:        ch.OldText,
            NewText:        ch.NewText,
            OldDvDisplay:   CellRules.DvDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Previous,
            NewDvDisplay:   CellRules.DvDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Current,
            OldCfDisplay:   CellRules.CfDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Previous,
            NewCfDisplay:   CellRules.CfDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Current,
            TextChanged:    ch.TextChanged,
            DvChanged:      ch.DvChanged,
            CfChanged:      ch.CfChanged);

    private static HtmlDiffExplanationCellChange MapExplanationChange(ExplanationCellChange ch)
        => new(
            RowOffset:     ch.RowOffset,
            OldText:       ch.OldText,
            NewText:       ch.NewText,
            OldDvDisplay:  CellRules.DvDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Previous,
            NewDvDisplay:  CellRules.DvDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Current,
            OldCfDisplay:  CellRules.CfDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Previous,
            NewCfDisplay:  CellRules.CfDisplays(ch.OldCell?.Rules, ch.NewCell?.Rules).Current,
            TextChanged:   ch.TextChanged,
            DvChanged:     ch.DvChanged,
            CfChanged:     ch.CfChanged);
}
