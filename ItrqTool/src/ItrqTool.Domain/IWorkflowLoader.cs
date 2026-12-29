namespace ItrqTool.Domain;

public interface IWorkflowLoader
{
    WorkflowLoadResult LoadAll();

    /// <summary>
    /// Checks the text of a workflow file with the same rules <see cref="LoadAll"/> applies to a file (JSON syntax,
    /// required fields, identity segments, the task graph, the resolved path length). Returns the problem message, or
    /// null when the text is a loadable workflow. The checks that compare files with
    /// each other (duplicate identity, a working folder inside another one's) are not part of it.
    /// </summary>
    string? Check(string text, string filePath);
}
