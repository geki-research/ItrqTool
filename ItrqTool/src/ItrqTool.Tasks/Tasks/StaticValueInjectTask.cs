using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Tasks.Configuration;
using ItrqTool.Tasks.Shared;
using ItrqTool.Tasks.StaticValueInject;

namespace ItrqTool.Tasks;

/// <summary>
/// Sibling of <see cref="CellRangeInjectTask"/>: writes fixed values from a JSON values file (parameter
/// <c>valuesFullFilename</c>, absolute or relative to <c>AppContext.BaseDirectory</c>) into one or more
/// sheets of a copy of the target template (input <c>targetTemplate</c>, output <c>output</c>). The file
/// format and its strict checks: <see cref="StaticValueFileParser"/>. Every value except <c>empty</c> is
/// gated against its own target cell's DV through <see cref="InjectionValueGuard"/>; a skip omits that
/// cell with a message and never fails the task. No structure gate (like CellRangeInject).
/// </summary>
public sealed class StaticValueInjectTask : IWorkflowTask
{
    // DV types whose cell must receive a native number or date. A `text` value aimed at one is skipped
    // with an Error — a task-local tightening beyond the shared guard (conservative input posture): the
    // guard would accept "42" by parsing the text, and the writer would leave text in a number cell, a
    // successful run with quietly wrong output.
    private static readonly HashSet<string> NumericOrDateDvTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "WholeNumber", "Decimal", "Date", "Time"
    };

    private readonly IExcelStructureReader _reader;
    private readonly IExcelTemplateWriter _writer;
    private readonly ILogger<StaticValueInjectTask> _logger;

    public StaticValueInjectTask(
        IExcelStructureReader reader,
        IExcelTemplateWriter writer,
        ILogger<StaticValueInjectTask> logger)
    {
        _reader = reader;
        _writer = writer;
        _logger = logger;
    }

    public string TaskType => "StaticValueInject";

    public Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();

        try
        {
            // 1. Required parameter and input.
            if (!ctx.Parameters.TryGetValue("valuesFullFilename", out var valuesParam) || string.IsNullOrEmpty(valuesParam))
                return Fail("Required parameter(s) missing or empty: valuesFullFilename.");
            if (!ctx.InputPaths.TryGetValue("targetTemplate", out var templatePath) || string.IsNullOrEmpty(templatePath))
                return Fail("Required input missing or empty: targetTemplate.");

            // 2. File existence — every missing file in one Error.
            var valuesPath = ConfigPathResolver.Resolve(valuesParam);
            var missingFiles = new List<string>();
            if (!File.Exists(valuesPath))   missingFiles.Add($"valuesFullFilename: {valuesPath}");
            if (!File.Exists(templatePath)) missingFiles.Add($"targetTemplate: {templatePath}");
            if (missingFiles.Count > 0)
                return Fail("File(s) not found: " + string.Join("; ", missingFiles));

            // 3. Parse the values file — fail before any workbook IO.
            _logger.LogInformation("values file: {Path}", valuesPath);
            var parsed = StaticValueFileParser.Parse(JsonTextFile.Read(valuesPath));
            if (parsed.Errors.Count > 0)
            {
                _logger.LogError("values file '{Path}' has {Count} error(s)", valuesPath, parsed.Errors.Count);
                foreach (var e in parsed.Errors)
                    messages.Add(new(MessageSeverity.Error, e, DateTimeOffset.Now));
                return Task.FromResult(new TaskResult(Succeeded: false, messages, sw.Elapsed));
            }

            ct.ThrowIfCancellationRequested();

            // 4. Every named sheet must exist — all missing listed at once, nothing read or written.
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
            if (missingSheets.Count > 0)
            {
                _logger.LogError("worksheet(s) [ {Missing} ] NOT FOUND in {Path}; available worksheets: [ {Names} ]",
                    FormatNames(missingSheets), templatePath, FormatNames(worksheets));
                return Fail($"Worksheet(s) not found in the target template: {FormatNames(missingSheets)}. " +
                            $"Available: {FormatNames(worksheets)}.");
            }

            // 5. Per sheet: read the target cells' DV, then gate each entry.
            var batches = new List<SheetWriteBatch>();
            foreach (var sheet in parsed.Sheets)
            {
                ct.ThrowIfCancellationRequested();

                var addresses = sheet.Entries.Select(e => e.Address).ToList();
                var targetCells = _reader.ReadCells(templatePath, sheet.SheetName, addresses);
                _logger.LogInformation("worksheet '{Sheet}': read {Count} target cell(s) for DV metadata",
                    sheet.SheetName, targetCells.Count);

                var dvByAddress = TargetCellDvResolver.Resolve(
                    _reader, templatePath, sheet.SheetName, addresses, targetCells);

                var cells = new List<CellWriteEntry>();
                foreach (var entry in sheet.Entries)
                {
                    if (targetCells.TryGetValue(entry.Address, out var target) && target.IsCoveredByMerge)
                    {
                        messages.Add(new(MessageSeverity.Warning,
                            HiddenCellMessages.NotWritten($"'{sheet.SheetName}'!{entry.Address}", target), DateTimeOffset.Now));
                        continue;
                    }
                    var write = Gate(sheet.SheetName, entry, dvByAddress, messages);
                    if (write is not null) cells.Add(write);
                }

                _logger.LogInformation("worksheet '{Sheet}': {Written} of {Total} cell(s) to write",
                    sheet.SheetName, cells.Count, sheet.Entries.Count);
                batches.Add(new SheetWriteBatch(sheet.SheetName, cells));
            }

            ct.ThrowIfCancellationRequested();

            // 6. One write — the task does NO File.* / SaveAs; StaticFileSink owns placement.
            var outputPath = ctx.OutputPaths["output"];
            var overlapping = _writer.PopulateSheets(templatePath, batches, outputPath);
            messages.AddRange(OverlappingRuleMessages.OnWrite(templatePath, overlapping));
            _logger.LogInformation("wrote output to '{OutputPath}'", outputPath);

            var total = batches.Sum(b => b.Cells.Count);
            messages.Add(new(MessageSeverity.Info,
                $"Injected {total} cell(s) into {batches.Count} sheet(s) ({FormatNames(batches.Select(b => b.SheetName).ToList())}) " +
                $"from '{Path.GetFileName(valuesPath)}'.",
                DateTimeOffset.Now));
            _logger.LogInformation("StaticValueInject completed: {Count} cell(s) written", total);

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

    // Returns the write for one entry, or null (with a message) when the DV gate skips it.
    private static CellWriteEntry? Gate(
        string sheetName, StaticValueEntry entry,
        IReadOnlyDictionary<string, TargetDvInfo> dvByAddress, List<TaskMessage> messages)
    {
        // empty → clear, unconditionally (CellRangeInject's blank-source rule).
        if (entry.Type == StaticValueType.Empty)
            return new CellWriteEntry(entry.Row, entry.Column, "", TypedValue: null);

        dvByAddress.TryGetValue(entry.Address, out var dv);
        var where = $"'{sheetName}'!{entry.Address}";

        if (entry.Type == StaticValueType.Text && dv?.Type is not null && NumericOrDateDvTypes.Contains(dv.Type))
        {
            messages.Add(new(MessageSeverity.Error,
                $"{where}: text value not injected into a numeric/date cell; use type \"number\" or \"date\"",
                DateTimeOffset.Now));
            return null;
        }

        var sourceDvType = entry.Type switch
        {
            StaticValueType.Number => "Decimal",   // engages the guard's numeric→date/time pre-gate
            StaticValueType.Date   => "Date",      // engages the guard's date/time→numeric pre-gate
            _                      => null,
        };

        var decision = InjectionValueGuard.Evaluate(
            sourceText: entry.Text,
            sourceDvType: sourceDvType,
            targetDvType: dv?.Type,
            targetDvOperator: dv?.Operator,
            targetDvFormula: dv?.Formula,
            targetDvFormula2: dv?.Formula2,
            targetResolvedListValues: dv?.ListValues,
            sourceNative: entry.Type == StaticValueType.Text ? null : entry.Native);

        if (decision.Decision == InjectionDecision.Inject)
            return new CellWriteEntry(entry.Row, entry.Column, entry.Text, TypedValue: entry.Native);

        var severity = decision.SkipSeverity == SkipSeverity.Warning ? MessageSeverity.Warning : MessageSeverity.Error;
        messages.Add(new(severity, $"{where}: {decision.SkipReason}", DateTimeOffset.Now));
        return null;
    }

    private static string FormatNames(IReadOnlyList<string> names)
        => string.Join(", ", names.Select(n => $"'{n}'"));
}
