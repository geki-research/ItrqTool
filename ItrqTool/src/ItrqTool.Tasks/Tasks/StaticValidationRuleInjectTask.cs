using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.StaticValidationRuleInject;

namespace ItrqTool.Tasks;

/// <summary>
/// Sibling of <see cref="StaticValueInjectTask"/>: sets and clears data-validation rules in one or more sheets
/// of a copy of the target template, from a JSON rules file (parameter <c>validationRulesFullFilename</c>,
/// absolute or relative to <c>AppContext.BaseDirectory</c>; input <c>targetTemplate</c>, output <c>output</c>).
/// Format and checks: <see cref="StaticValidationRuleFileParser"/>. Cell values and formats are not touched.
/// Run it before StaticValueInject so values are gated against the new rules. Existing values that break their
/// new rule are kept and reported as Warnings; a clear that finds no rule is a Warning. No structure gate.
/// </summary>
public sealed class StaticValidationRuleInjectTask : IWorkflowTask
{
    /// <summary>Per-cell existing-value Warnings per rule item; the rest are summarised (all are logged).</summary>
    public const int MaxCellWarningsPerItem = 20;

    private readonly IExcelStructureReader _reader;
    private readonly IExcelTemplateWriter _writer;
    private readonly ILogger<StaticValidationRuleInjectTask> _logger;

    public StaticValidationRuleInjectTask(
        IExcelStructureReader reader,
        IExcelTemplateWriter writer,
        ILogger<StaticValidationRuleInjectTask> logger)
    {
        _reader = reader;
        _writer = writer;
        _logger = logger;
    }

    public string TaskType => "StaticValidationRuleInject";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            // 1. Required parameter and input; file existence — every missing file in one Error.
            if (!ctx.Parameters.TryGetValue("validationRulesFullFilename", out var rulesParam) || string.IsNullOrEmpty(rulesParam))
                return Fail("Required parameter(s) missing or empty: validationRulesFullFilename.");
            if (!ctx.InputPaths.TryGetValue("targetTemplate", out var templatePath) || string.IsNullOrEmpty(templatePath))
                return Fail("Required input missing or empty: targetTemplate.");

            var rulesPath = ConfigPathResolver.Resolve(rulesParam);
            var missingFiles = new List<string>();
            if (!File.Exists(rulesPath))    missingFiles.Add($"validationRulesFullFilename: {rulesPath}");
            if (!File.Exists(templatePath)) missingFiles.Add($"targetTemplate: {templatePath}");
            if (missingFiles.Count > 0)
                return Fail("File(s) not found: " + string.Join("; ", missingFiles));

            // 2. Parse the rules file — fail before any workbook IO.
            _logger.LogInformation("rules file: {Path}", rulesPath);
            var parsed = StaticValidationRuleFileParser.Parse(JsonTextFile.Read(rulesPath));
            if (parsed.Errors.Count > 0)
            {
                _logger.LogError("rules file '{Path}' has {Count} error(s)", rulesPath, parsed.Errors.Count);
                foreach (var e in parsed.Errors)
                    messages.Add(new(MessageSeverity.Error, e, DateTimeOffset.Now));
                return Task.FromResult(new TaskResult(Succeeded: false, messages, sw.Elapsed));
            }

            ct.ThrowIfCancellationRequested();

            // 3. Every named sheet, and every sheet a list source points at, must exist.
            _logger.LogInformation("target template path: {Path}", templatePath);
            IReadOnlyList<string> worksheets;
            try
            {
                worksheets = _reader.GetWorksheetNames(templatePath);
                _logger.LogInformation("target workbook worksheets: [ {Names} ]", FormatNames(worksheets));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "failed to open target template '{Path}' to list worksheets: {Message}",
                    templatePath, ex.Message);
                throw;
            }

            var available = new HashSet<string>(worksheets, StringComparer.OrdinalIgnoreCase);
            var missingSheets = parsed.Sheets.Select(s => s.SheetName).Where(n => !available.Contains(n)).ToList();
            var missingSources = parsed.Sheets
                .SelectMany(s => s.Rules.Select(r => (Sheet: s, Item: r)))
                .Where(x => x.Item.Rule is { Type: "List", Formula: { } f }
                            && DvListParser.ClassifySource(f) == DvListSourceKind.RangeRef)
                .Select(x => (x.Sheet, x.Item,
                              SourceSheet: DvRangeRefResolver.ParseRangeRefFormula(x.Item.Rule!.Formula!, x.Sheet.SheetName).Sheet))
                .Where(x => !available.Contains(x.SourceSheet))
                .ToList();
            if (missingSheets.Count > 0 || missingSources.Count > 0)
            {
                var parts = new List<string>();
                if (missingSheets.Count > 0)
                    parts.Add($"Worksheet(s) not found in the target template: {FormatNames(missingSheets)}.");
                foreach (var m in missingSources)
                    parts.Add($"'{m.Sheet.SheetName}'!{m.Item.Address}: list source '{m.Item.Rule!.Formula}' names worksheet '{m.SourceSheet}', which is not in the target template.");
                parts.Add($"Available: {FormatNames(worksheets)}.");
                _logger.LogError("{Problem}", string.Join(" ", parts));
                return Fail(string.Join(" ", parts));
            }

            // 4–6. Per sheet: read the ranges, check clears and existing values, build the writes.
            var batches = new List<SheetRuleBatch>();
            int set = 0, cleared = 0;
            foreach (var sheet in parsed.Sheets)
            {
                ct.ThrowIfCancellationRequested();

                var cells = _reader.ReadCells(templatePath, sheet.SheetName, sheet.Rules.Select(r => r.Address).ToList());
                _logger.LogInformation("worksheet '{Sheet}': read {Count} cell(s) of {Items} rule range(s)",
                    sheet.SheetName, cells.Count, sheet.Rules.Count);

                foreach (var item in sheet.Rules)
                {
                    var where = $"'{sheet.SheetName}'!{item.Address}";
                    var rangeCells = CellsOf(item.Range, cells).ToList();
                    if (item.Rule is null)
                    {
                        cleared++;
                        if (rangeCells.All(c => c.Cell?.DataValidationType is null))
                            messages.Add(new(MessageSeverity.Warning, $"{where}: no data-validation rule to clear", DateTimeOffset.Now));
                        _logger.LogInformation("{Where}: data-validation rule {Old} → cleared", where, OldRules(rangeCells));
                    }
                    else
                    {
                        set++;
                        if (rangeCells.Count > 0 && rangeCells.All(c => c.Cell is { IsCoveredByMerge: true }))
                            messages.Add(new(MessageSeverity.Warning,
                                HiddenCellMessages.RuleWithoutEffect(where, rangeCells.Select(c => c.Cell!)), DateTimeOffset.Now));
                        _logger.LogInformation("{Where}: data-validation rule {Old} → {New}", where, OldRules(rangeCells),
                            DvDisplayFormatter.FormatFull(item.Rule.Type, item.Rule.Operator, item.Rule.Formula, item.Rule.Formula2));
                        CheckExistingValues(templatePath, sheet.SheetName, where, item, rangeCells, messages);
                    }
                }

                batches.Add(new SheetRuleBatch(sheet.SheetName,
                    sheet.Rules.Select(r => new DvWriteEntry(r.Address, r.Rule)).ToList()));
            }

            ct.ThrowIfCancellationRequested();

            // 7. One write — the task does NO File.* / SaveAs; StaticFileSink owns placement.
            var outputPath = ctx.OutputPaths["output"];
            var overlapping = _writer.ApplyValidationRules(templatePath, batches, outputPath);
            messages.AddRange(OverlappingRuleMessages.OnWrite(templatePath, overlapping));
            _logger.LogInformation("wrote output to '{OutputPath}'", outputPath);

            messages.Add(new(MessageSeverity.Info,
                $"Set {set} data-validation rule(s) and cleared {cleared} in {batches.Count} sheet(s) " +
                $"({FormatNames(batches.Select(b => b.SheetName).ToList())}) from '{Path.GetFileName(rulesPath)}'.",
                DateTimeOffset.Now));
            _logger.LogInformation("StaticValidationRuleInject completed: {Set} set, {Cleared} cleared", set, cleared);

            return Task.FromResult(new TaskResult(Succeeded: true, messages, sw.Elapsed));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return Task.FromResult(new TaskResult(Succeeded: false, messages, sw.Elapsed));
        }

        Task<TaskResult> Fail(string error)
        {
            messages.Add(new(MessageSeverity.Error, error, DateTimeOffset.Now));
            return Task.FromResult(new TaskResult(Succeeded: false, messages, sw.Elapsed));
        }
    }

    // The new rule's vocabulary goes through the same resolver as the inject gate (inline parsed, range-ref and
    // named sources resolved against the template as it is); each non-blank existing value is then checked.
    private void CheckExistingValues(
        string templatePath, string sheetName, string where, StaticValidationRuleItem item,
        IReadOnlyList<(string Address, ExcelCellStructure? Cell)> rangeCells, List<TaskMessage> messages)
    {
        var rule = item.Rule!;
        const string key = "__new_rule__";
        var synthetic = new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase)
        {
            [key] = new(null, rule.Type, rule.Formula, null, DataValidationOperator: rule.Operator, DataValidationFormula2: rule.Formula2),
        };
        var dv = TargetCellDvResolver.Resolve(_reader, templatePath, sheetName, [key], synthetic)[key];

        if (rule.Type == "List" && dv.ListValues is null)
        {
            messages.Add(new(MessageSeverity.Warning,
                $"{where}: list source '{rule.Formula}' resolves to no values in the target template; the rule is written, but no value can be checked against it",
                DateTimeOffset.Now));
            _logger.LogWarning("{Where}: list source '{Source}' resolves to no values", where, rule.Formula);
            return;
        }

        var ruleText = DvDisplayFormatter.FormatFull(rule.Type, rule.Operator, rule.Formula, rule.Formula2);
        var violations = 0;
        foreach (var (address, cell) in rangeCells)
        {
            if (cell?.TextValue is not { Length: > 0 } value) continue;
            var result = DvConformanceEvaluator.Evaluate(
                value, dv.Type, dv.Operator, dv.Formula, dv.Formula2, dv.ListValues, cell.NativeValue);
            if (result != DvConformanceResult.NotConformant) continue;

            violations++;
            var text = $"'{sheetName}'!{address}: existing value '{value}' does not conform to the new data-validation rule ({ruleText}); value kept";
            _logger.LogWarning("{Text}", text);
            if (violations <= MaxCellWarningsPerItem)
                messages.Add(new(MessageSeverity.Warning, text, DateTimeOffset.Now));
        }

        if (violations > MaxCellWarningsPerItem)
            messages.Add(new(MessageSeverity.Warning,
                $"{where}: … and {violations - MaxCellWarningsPerItem} more cell(s) whose existing value does not conform to the new data-validation rule (all are in the log)",
                DateTimeOffset.Now));
    }

    // Row-major cells of the range with what the reader returned for each (null when not read).
    private static IEnumerable<(string Address, ExcelCellStructure? Cell)> CellsOf(
        A1Range range, IReadOnlyDictionary<string, ExcelCellStructure> cells)
    {
        for (var row = range.FirstRow; row <= range.LastRow; row++)
        for (var col = range.FirstColumn; col <= range.LastColumn; col++)
        {
            var address = $"{A1Address.ColumnLetters(col)}{row}";
            cells.TryGetValue(address, out var cell);
            yield return (address, cell);
        }
    }

    private static string OldRules(IEnumerable<(string Address, ExcelCellStructure? Cell)> rangeCells)
        => string.Join(" | ", rangeCells
            .Select(c => DvDisplayFormatter.FormatFull(c.Cell?.DataValidationType, c.Cell?.DataValidationOperator,
                                                       c.Cell?.DataValidationFormula, c.Cell?.DataValidationFormula2))
            .Distinct(StringComparer.Ordinal));

    private static string FormatNames(IReadOnlyList<string> names)
        => string.Join(", ", names.Select(n => $"'{n}'"));
}
