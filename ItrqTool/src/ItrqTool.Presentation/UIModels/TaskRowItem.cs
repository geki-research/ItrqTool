namespace ItrqTool.Presentation.UIModels;

/// <param name="HasWarnings">The task succeeded but reported at least one message above Info.</param>
public record TaskRowItem(
    string TaskId,
    string DisplayName,
    TaskRowStatus Status,
    string? Duration,
    bool HasWarnings = false
);
