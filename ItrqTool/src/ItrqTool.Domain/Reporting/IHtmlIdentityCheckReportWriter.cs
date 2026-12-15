namespace ItrqTool.Domain.Reporting;

public interface IHtmlIdentityCheckReportWriter
{
    /// <summary>
    /// Generates a self-contained HTML identity check report and writes it to filePath. Overwrites if the
    /// file already exists. Creates the directory if it does not exist.
    /// </summary>
    void WriteReport(HtmlIdentityCheckReportData data, string filePath);
}
