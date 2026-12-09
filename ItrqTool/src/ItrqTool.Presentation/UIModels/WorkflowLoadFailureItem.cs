namespace ItrqTool.Presentation.UIModels;

public record WorkflowLoadFailureItem(string FileName, string ErrorMessage)
{
    /// <summary>The full path of the file that failed to load (opened by its Edit button).</summary>
    public string FilePath { get; init; } = string.Empty;
}
