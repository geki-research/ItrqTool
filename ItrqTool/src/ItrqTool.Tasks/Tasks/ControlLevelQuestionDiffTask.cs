using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.ControlLevelQuestionDiff;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks;

public sealed class ControlLevelQuestionDiffTask : IWorkflowTask
{
    private const string DefaultReportTitle = "Control Level Questions Diff Report";

    private readonly IExcelStructureReader _structureReader;
    private readonly IHtmlReportWriter _htmlReportWriter;
    private readonly ILogger<ControlLevelQuestionDiffTask> _logger;

    public ControlLevelQuestionDiffTask(
        IExcelStructureReader structureReader,
        IHtmlReportWriter htmlReportWriter,
        ILogger<ControlLevelQuestionDiffTask> logger)
    {
        _structureReader = structureReader;
        _htmlReportWriter = htmlReportWriter;
        _logger = logger;
    }

    public string TaskType => "ControlLevelQuestionDiff";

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
            var previousConfig = DiffLayoutFile.Parse<ControlLevelQuestionsConfig>(previousConfigJson, previousConfigPath);
            if (previousConfig is null)
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Previous configuration is null (file is empty or contains literal 'null'): {previousConfigPath}",
                    DateTimeOffset.Now));
                return new TaskResult(Succeeded: false, messages, sw.Elapsed);
            }

            var currentConfigJson = await JsonTextFile.ReadAsync(currentConfigPath, ct);
            var currentConfig = DiffLayoutFile.Parse<ControlLevelQuestionsConfig>(currentConfigJson, currentConfigPath);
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

            // 6. Parse rows into AuditQuestion lists. Each parser surfaces config↔workbook
            // mismatches (uncovered content, expected-but-unusable question rows) into the
            // shared message list; these colour the live log but do NOT fail the task.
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

    private static DiffSheetSource Source(string label, string path, ControlLevelQuestionsConfig config)
    {
        var headers = config.ChapterRows.Concat(config.ParsedSections.Select(s => s.SectionRow)).ToHashSet();
        var questions = config.ParsedSections
            .SelectMany(s => Enumerable.Range(s.FirstQuestionRow, s.LastQuestionRow - s.FirstQuestionRow + 1))
            .Where(r => !headers.Contains(r)).ToHashSet();
        return new DiffSheetSource(label, path, config.SheetName, config, questions, headers);
    }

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

    private static IReadOnlyList<AuditQuestion> ParseQuestions(
        IReadOnlyList<ExcelRowStructure> rows,
        ControlLevelQuestionsConfig config,
        ICollection<TaskMessage> messages,
        IReadOnlyDictionary<string, IReadOnlyList<string>> lists,
        IReadOnlyList<string> additionalNames)
    {
        var parsedSections = config.ParsedSections; // throws FormatException on bad config
        var chapterSet = new HashSet<int>(config.ChapterRows);
        var sectionRowSet = new HashSet<int>(parsedSections.Select(s => s.SectionRow));
        var textCol = config.TextColumn.ToUpperInvariant();
        var inputCol = config.InputColumn.ToUpperInvariant();

        var headerText = new Dictionary<int, string>();
        foreach (var row in rows)
        {
            if (chapterSet.Contains(row.RowNumber) || sectionRowSet.Contains(row.RowNumber))
            {
                headerText[row.RowNumber] = row.CellsByColumn.TryGetValue(textCol, out var c)
                    ? c.TextValue ?? "" : "";
            }
        }

        var sortedChapterRows = config.ChapterRows.OrderBy(r => r).ToList();
        var questions = new List<AuditQuestion>();

        foreach (var row in rows)
        {
            // Header/chapter/section rows are intended skips — silent, no message.
            if (chapterSet.Contains(row.RowNumber) || sectionRowSet.Contains(row.RowNumber))
                continue;

            var section = parsedSections.FirstOrDefault(s =>
                row.RowNumber >= s.FirstQuestionRow && row.RowNumber <= s.LastQuestionRow);

            // A row outside every declared section is not compared; FindUncovered reports that it is there.
            if (section is null)
                continue;

            var sectionLabel = SectionLabel(section, headerText);

            // Drop 3: the workbook deviates from config — a declared question row is missing
            // its text column. The workbook is the untrusted artifact: Error.
            if (!row.CellsByColumn.TryGetValue(textCol, out var textCell))
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Row {row.RowNumber} ({sectionLabel}): config declares a question here " +
                    $"but text column '{textCol}' is absent from the row; row skipped.",
                    DateTimeOffset.Now));
                continue;
            }

            // Drop 4: declared question row present but its text cell is blank: Error.
            var originalText = textCell.TextValue ?? "";
            if (string.IsNullOrWhiteSpace(originalText))
            {
                messages.Add(new(MessageSeverity.Error,
                    $"Row {row.RowNumber} ({sectionLabel}): config declares a question here " +
                    $"but the text cell ({textCol}) is blank; row skipped.",
                    DateTimeOffset.Now));
                continue;
            }

            var chapterRow = sortedChapterRows.LastOrDefault(cr => cr <= row.RowNumber);
            var chapterText = chapterRow > 0 && headerText.TryGetValue(chapterRow, out var ct) ? ct : "";
            var sectionText = headerText.TryGetValue(section.SectionRow, out var st) ? st : "";

            var cells = new List<DiffCell>();
            if (DiffCells.From(DiffCells.Answer, 0, inputCol, row, lists) is { } answerCell)
                cells.Add(answerCell);
            cells.Add(DiffCells.RulesOf(DiffCells.QuestionText, 0, textCol, row, lists));
            cells.AddRange(DiffSheetReader.AdditionalCells(config, additionalNames, 0, row, lists));

            questions.Add(new AuditQuestion(
                chapterText,
                sectionText,
                AuditQuestion.StripPrefix(originalText),
                originalText,
                AuditQuestion.ExtractNumber(originalText),
                row.RowNumber,
                cells));
        }

        // Missing-row symmetry (#11): the sheet-walk above is sheet-driven — it can only see
        // rows the workbook actually contains, so a config range that overshoots the sheet is
        // invisible to it. This second pass closes that gap, mirroring RLQ's drop-1: enumerate
        // each section's declared expected-question rows (its range minus the chapter/section
        // header rows the main loop intentionally skips — the SAME "expected question row"
        // definition the loop uses) and flag any that is physically absent from the sheet as an
        // Error. Built against the present-row set, so rows that ARE present but blank / missing
        // their text column are left to the in-range Error above — no double-reporting.
        var presentRows = new HashSet<int>(rows.Select(r => r.RowNumber));
        foreach (var section in parsedSections)
        {
            var sectionLabel = SectionLabel(section, headerText);
            for (int rowNum = section.FirstQuestionRow; rowNum <= section.LastQuestionRow; rowNum++)
            {
                if (chapterSet.Contains(rowNum) || sectionRowSet.Contains(rowNum))
                    continue; // header rows are intended skips, exactly as in the main loop

                if (!presentRows.Contains(rowNum))
                    messages.Add(new(MessageSeverity.Error,
                        $"Row {rowNum} ({sectionLabel}): config expects a question but the row " +
                        "is absent from the sheet.",
                        DateTimeOffset.Now));
            }
        }

        return questions;
    }

    // Operator-facing label for a section: its header text when available, else its row.
    private static string SectionLabel(SectionDefinition section, IReadOnlyDictionary<int, string> headerText) =>
        headerText.TryGetValue(section.SectionRow, out var st) && !string.IsNullOrWhiteSpace(st)
            ? $"section '{st}'"
            : $"section at row {section.SectionRow}";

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
                a.Question.ChapterName,
                a.Question.SectionName,
                a.Question.RowNumber,
                a.Question.QuestionText,
                DiffReportMapping.Cells(a.Question.Cells)))
            .ToList();

        var removed = diff.Removed
            .Select(r => new HtmlDiffQuestion(
                r.Question.QuestionNumber,
                r.Question.ChapterName,
                r.Question.SectionName,
                r.Question.RowNumber,
                r.Question.QuestionText,
                DiffReportMapping.Cells(r.Question.Cells)))
            .ToList();

        var changed = diff.Changed
            .Select(c => new HtmlDiffChangedQuestion(
                c.OldQuestion.ChapterName,
                c.OldQuestion.SectionName,
                PreviousRowNumber:    c.OldQuestion.RowNumber,
                CurrentRowNumber:     c.NewQuestion.RowNumber,
                PreviousNumber:       c.OldQuestion.QuestionNumber,
                CurrentNumber:        c.NewQuestion.QuestionNumber,
                ShownText(c, c.OldQuestion),
                ShownText(c, c.NewQuestion),
                c.SimilarityScore,
                SecondBestSimilarity: c.SecondBestSimilarity,
                TextChanged:   c.TextChanged,
                NumberChanged: c.NumberChanged,
                CellChanges:   DiffReportMapping.Changes(c.CellChanges),
                CurrentChapter: DiffReportMapping.IfDifferent(c.NewQuestion.ChapterName, c.OldQuestion.ChapterName),
                CurrentSection: DiffReportMapping.IfDifferent(c.NewQuestion.SectionName, c.OldQuestion.SectionName),
                ChapterChanged: c.ChapterChanged,
                SectionChanged: c.SectionChanged))
            .ToList();

        var unchanged = diff.Unchanged
            .Select(u => new HtmlDiffUnchangedQuestion(
                u.Question.ChapterName,
                u.Question.SectionName,
                u.PreviousQuestion.RowNumber,
                u.Question.RowNumber,
                u.Question.QuestionNumber,
                u.Question.QuestionText,
                DiffReportMapping.Cells(u.Question.Cells),
                SimilarityScore:      1.0,
                SecondBestSimilarity: u.SecondBestSimilarity,
                PreviousChapter:      DiffReportMapping.IfDifferent(u.PreviousQuestion.ChapterName, u.Question.ChapterName),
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
            [.. DiffReportMapping.Renames("Chapter", diff.RenamedChapters),
             .. DiffReportMapping.Renames("Section", diff.RenamedSections)],
            notices);
    }

    // The text without its number, which has a column of its own; the whole cell text when only the part
    // around the number differs.
    private static string ShownText(ChangedQuestion change, AuditQuestion question)
        => change.TextChanged && DiffText.Same(change.OldQuestion.QuestionText, change.NewQuestion.QuestionText)
            ? question.OriginalText
            : question.QuestionText;
}
