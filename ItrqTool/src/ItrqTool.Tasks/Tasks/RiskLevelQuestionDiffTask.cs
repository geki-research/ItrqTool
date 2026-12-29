using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.RiskLevelQuestionDiff;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks;

public sealed class RiskLevelQuestionDiffTask : IWorkflowTask
{
    private const string DefaultReportTitle = "Risk Level Questions Diff Report";

    private readonly IExcelStructureReader _structureReader;
    private readonly IHtmlReportWriter _htmlReportWriter;
    private readonly ILogger<RiskLevelQuestionDiffTask> _logger;

    public RiskLevelQuestionDiffTask(
        IExcelStructureReader structureReader,
        IHtmlReportWriter htmlReportWriter,
        ILogger<RiskLevelQuestionDiffTask> logger)
    {
        _structureReader = structureReader;
        _htmlReportWriter = htmlReportWriter;
        _logger = logger;
    }

    public string TaskType => "RiskLevelQuestionDiff";

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            // 1. Validate required parameters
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

            // 2. Read optional reportTitle parameter
            ctx.Parameters.TryGetValue("reportTitle", out var reportTitleRaw);
            var reportTitle = string.IsNullOrWhiteSpace(reportTitleRaw)
                ? DefaultReportTitle
                : reportTitleRaw;

            // 3. Validate file existence
            var missing = new List<string>();
            if (!File.Exists(previousPath)) missing.Add($"previousWorkbookFullFilename: {previousPath}");
            if (!File.Exists(currentPath)) missing.Add($"currentWorkbookFullFilename: {currentPath}");
            if (!File.Exists(previousConfigPath)) missing.Add($"previousConfigurationFullFilename: {previousConfigPath}");
            if (!File.Exists(currentConfigPath)) missing.Add($"currentConfigurationFullFilename: {currentConfigPath}");

            if (missing.Count > 0)
            {
                messages.Add(new(MessageSeverity.Error,
                    "File(s) not found: " + string.Join("; ", missing),
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            ct.ThrowIfCancellationRequested();

            // 4. Deserialize configs
            // Change 1: a config that deserializes to null (file empty or literal `null`) is a
            // hard error. Intercept it at the deserialization site, before the Change-2 branch,
            // so null never falls through to the zero-content Warning.
            var previousConfigJson = await JsonTextFile.ReadAsync(previousConfigPath, ct);
            var previousConfig = DiffLayoutFile.Parse<RiskLevelQuestionsConfig>(previousConfigJson, previousConfigPath);
            if (previousConfig is null)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Previous configuration is null (file is empty or contains literal 'null'): {previousConfigPath}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var currentConfigJson = await JsonTextFile.ReadAsync(currentConfigPath, ct);
            var currentConfig = DiffLayoutFile.Parse<RiskLevelQuestionsConfig>(currentConfigJson, currentConfigPath);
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

            // 5. Read workbook rows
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

            // 6. Parse rows into RiskLevelQuestion lists. Each parser surfaces config↔workbook
            // mismatches (declared-but-missing / unusable question rows) into the shared message
            // list; these colour the live log but do NOT fail the task.
            var previousQuestions = ParseQuestions(
                previousRows, previousConfig, messages, previousLists, additionalNames);
            var currentQuestions = ParseQuestions(
                currentRows, currentConfig, messages, currentLists, additionalNames);

            _logger.LogInformation("Parsed {PreviousCount} questions from previous workbook.", previousQuestions.Count);
            _logger.LogInformation("Parsed {CurrentCount} questions from current workbook.", currentQuestions.Count);

            // 7. Diff
            _logger.LogInformation("Running QuestionDiffEngine.");
            var diff = QuestionDiffEngine.Diff(previousQuestions, currentQuestions, ct);

            ct.ThrowIfCancellationRequested();

            // 8. Build and write report
            var reportPath = ctx.OutputPaths["report"];
            var reportData = BuildReportData(reportTitle, previousPath, currentPath, diff, [.. warnings, .. notices]);
            _htmlReportWriter.WriteReport(reportData, reportPath);

            // 9. Curated messages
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

    // ── helpers ────────────────────────────────────────────────────────────────

    private static DiffSheetSource Source(string label, string path, RiskLevelQuestionsConfig config)
        => new(label, path, config.SheetName, config,
            config.ParsedSections
                .SelectMany(s => Enumerable.Range(s.FirstQuestionRow, s.LastQuestionRow - s.FirstQuestionRow + 1))
                .ToHashSet(),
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

    private static IReadOnlyList<RiskLevelQuestion> ParseQuestions(
        IReadOnlyList<ExcelRowStructure> rows,
        RiskLevelQuestionsConfig config,
        ICollection<TaskMessage> messages,
        IReadOnlyDictionary<string, IReadOnlyList<string>> lists,
        IReadOnlyList<string> additionalNames)
    {
        var parsedSections = config.ParsedSections; // throws FormatException on bad config
        var textCol = config.TextColumn.ToUpperInvariant();
        var numberCol = config.NumberColumn.ToUpperInvariant();
        var answerCol = config.AnswerColumn.ToUpperInvariant();
        var explanationCol = config.ExplanationColumn.ToUpperInvariant();

        var rowsByNumber = rows.ToDictionary(r => r.RowNumber);
        var questions = new List<RiskLevelQuestion>();

        foreach (var section in parsedSections)
        {
            rowsByNumber.TryGetValue(section.SectionRow, out var sectionStructure);
            var sectionText = sectionStructure is not null &&
                              sectionStructure.CellsByColumn.TryGetValue(textCol, out var sectionCell)
                ? sectionCell.TextValue ?? "" : "";

            var sectionLabel = string.IsNullOrWhiteSpace(sectionText)
                ? $"section at row {section.SectionRow}"
                : $"section '{sectionText}'";

            for (int rowNum = section.FirstQuestionRow; rowNum <= section.LastQuestionRow; rowNum++)
            {
                // All three RLQ drops are expected-but-unmet questions: the config declares a
                // question at this row, but the workbook can't supply one. The workbook is the
                // untrusted artifact, so each is an Error.
                if (!rowsByNumber.TryGetValue(rowNum, out var row))
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Row {rowNum} ({sectionLabel}): config expects a question but the row " +
                        "is absent from the sheet.",
                        DateTimeOffset.Now));
                    continue;
                }

                if (!row.CellsByColumn.TryGetValue(textCol, out var textCell))
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Row {rowNum} ({sectionLabel}): config expects a question but text " +
                        $"column '{textCol}' is absent from the row.",
                        DateTimeOffset.Now));
                    continue;
                }

                var questionText = textCell.TextValue ?? "";
                if (string.IsNullOrWhiteSpace(questionText))
                {
                    messages.Add(new(MessageSeverity.Error,
                        $"Row {rowNum} ({sectionLabel}): config expects a question but the text " +
                        $"cell ({textCol}) is blank.",
                        DateTimeOffset.Now));
                    continue;
                }

                string? questionNumber = null;
                if (row.CellsByColumn.TryGetValue(numberCol, out var numberCell))
                {
                    var numText = numberCell.TextValue?.Trim();
                    if (!string.IsNullOrEmpty(numText))
                        questionNumber = numText;
                }

                row.CellsByColumn.TryGetValue(explanationCol, out var explanationCell);
                var explanationPrompt = explanationCell?.TextValue ?? "";

                var cells = new List<DiffCell>();
                if (DiffCells.From(DiffCells.Answer, 0, answerCol, row, lists) is { } answerCell)
                    cells.Add(answerCell);
                // Their texts are compared as question number, question text and explanation prompt.
                cells.Add(DiffCells.RulesOf(DiffCells.Number, 0, numberCol, row, lists));
                cells.Add(DiffCells.RulesOf(DiffCells.QuestionText, 0, textCol, row, lists));
                cells.Add(DiffCells.RulesOf(DiffCells.Explanation, 0, explanationCol, row, lists));
                cells.AddRange(DiffSheetReader.AdditionalCells(config, additionalNames, 0, row, lists));

                questions.Add(new RiskLevelQuestion(
                    sectionText,
                    questionText,
                    explanationPrompt,
                    questionNumber,
                    rowNum,
                    cells));
            }
        }

        return questions;
    }

    private static HtmlDiffReportData BuildReportData(
        string title,
        string previousWorkbookPath,
        string currentWorkbookPath,
        DiffResult diff,
        IReadOnlyList<string> notices)
    {
        var added = diff.Added
            .Select(a => new HtmlDiffQuestion(
                a.Question.QuestionNumber,
                Chapter: "",
                a.Question.SectionName,
                a.Question.RowNumber,
                a.Question.QuestionText,
                DiffReportMapping.Cells(a.Question.Cells),
                Explanation: a.Question.ExplanationPrompt))
            .ToList();

        var removed = diff.Removed
            .Select(r => new HtmlDiffQuestion(
                r.Question.QuestionNumber,
                Chapter: "",
                r.Question.SectionName,
                r.Question.RowNumber,
                r.Question.QuestionText,
                DiffReportMapping.Cells(r.Question.Cells),
                Explanation: r.Question.ExplanationPrompt))
            .ToList();

        var changed = diff.Changed
            .Select(c => new HtmlDiffChangedQuestion(
                Chapter:              "",
                Section:              c.OldQuestion.SectionName,
                PreviousRowNumber:    c.OldQuestion.RowNumber,
                CurrentRowNumber:     c.NewQuestion.RowNumber,
                PreviousNumber:       c.OldQuestion.QuestionNumber,
                CurrentNumber:        c.NewQuestion.QuestionNumber,
                c.OldQuestion.QuestionText,
                c.NewQuestion.QuestionText,
                c.SimilarityScore,
                SecondBestSimilarity: c.SecondBestSimilarity,
                TextChanged:   c.TextChanged,
                NumberChanged: c.NumberChanged,
                CellChanges:   DiffReportMapping.Changes(c.CellChanges),
                OldExplanation:     c.OldQuestion.ExplanationPrompt,
                NewExplanation:     c.NewQuestion.ExplanationPrompt,
                ExplanationChanged: c.ExplanationChanged,
                CurrentSection:     DiffReportMapping.IfDifferent(c.NewQuestion.SectionName, c.OldQuestion.SectionName),
                SectionChanged:     c.SectionChanged))
            .ToList();

        var unchanged = diff.Unchanged
            .Select(u => new HtmlDiffUnchangedQuestion(
                Chapter: "",
                u.Question.SectionName,
                u.PreviousQuestion.RowNumber,
                u.Question.RowNumber,
                u.Question.QuestionNumber,
                u.Question.QuestionText,
                DiffReportMapping.Cells(u.Question.Cells),
                SimilarityScore:      1.0,
                SecondBestSimilarity: u.SecondBestSimilarity,
                PreviousSection:      DiffReportMapping.IfDifferent(u.PreviousQuestion.SectionName, u.Question.SectionName),
                PreviousCells:        DiffReportMapping.Cells(u.PreviousQuestion.Cells)))
            .ToList();

        return new HtmlDiffReportData(
            title,
            previousWorkbookPath,
            currentWorkbookPath,
            DateTimeOffset.Now,
            added,
            removed,
            changed,
            unchanged,
            [.. DiffReportMapping.Renames("Section", diff.RenamedSections)],
            notices);
    }
}
