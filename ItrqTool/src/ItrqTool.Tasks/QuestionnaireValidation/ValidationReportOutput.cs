using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Tasks.QuestionnaireValidation;

/// <summary>Writes a validation task's report and adds the messages that sum it up.</summary>
internal static class ValidationReportOutput
{
    /// <param name="halted">A gate stopped the run on purpose; a normal run leaves the marker out of the file.</param>
    public static async Task WriteAsync(
        string reportPath, string sheetName, string taskType, IReadOnlyList<ValidationFinding> findings, bool halted,
        ICollection<TaskMessage> messages, CancellationToken ct)
    {
        var report = new ValidationReport(sheetName, taskType, findings, halted ? true : null);
        await File.WriteAllTextAsync(reportPath, ValidationReportSerializer.Serialize(report), ct);

        if (findings.Count == 0)
        {
            messages.Add(new(MessageSeverity.Info,
                "No findings; validation report written with an empty findings list.", DateTimeOffset.Now));
        }
        else
        {
            var byEval = findings
                .GroupBy(f => f.Evaluation)
                .OrderBy(g => g.Key)
                .Select(g => $"{g.Count()} {g.Key}");
            messages.Add(new(MessageSeverity.Info,
                $"{findings.Count} finding(s): {string.Join(", ", byEval)}.", DateTimeOffset.Now));
        }

        messages.Add(new(MessageSeverity.Info, $"Report written to {Path.GetFileName(reportPath)}.", DateTimeOffset.Now));
    }
}
