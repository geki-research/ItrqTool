using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation;
using Xunit;

namespace ItrqTool.Integration.Tests.GdV01;

/// <summary>
/// Exact-set tests for a DATE answer under a Date DV — the production case is General Data H118
/// (G-EN-12:A-01 "Date of the latest review", DV Date ≥ 2000-01-01). The reader renders a date
/// cell's text in the CURRENT culture ("30.06.2025 00:00:00" under de-AT), so the conformance check
/// must compare the native DateTime, not the text: a valid date is no finding on any locale, a date
/// before the bound is exactly one <c>input-cell.answer.not-conformant</c>.
/// </summary>
public sealed class GdV01DateAnswerLocalePerturbationTests
{
    private static readonly DateTime Bound = new(2000, 1, 1);

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv01-date", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("de-AT")]
    [InlineData("en-GB")]
    [InlineData("en-US")]
    public void ValidDateAnswer_AnyCulture_NoFinding(string culture)
    {
        var result = RunWithDateAtH4(culture, new DateTime(2025, 6, 30));

        result.Halted.Should().BeFalse();
        GdV01Assert.Exactly(result.Findings);
    }

    [Theory]
    [InlineData("de-AT")]
    [InlineData("en-US")]
    public void DateBeforeBound_AnyCulture_ExactlyOneInputConformanceAtH4(string culture)
    {
        var result = RunWithDateAtH4(culture, new DateTime(1999, 12, 31));

        result.Halted.Should().BeFalse();
        GdV01Assert.Exactly(result.Findings,
            new GdV01ExpectedFinding(
                ValidationCheck.InputConformance, FindingEvaluation.Error,
                "H4", "is not allowed by the data-validation rule: Date, greater than or equal to, 2000-01-01."));
    }

    // Baseline trio with Q1's answer (H4) turned into a date question: Date DV ≥ 2000-01-01 on H4
    // in all three workbooks (no rule change) and the same date in current and previous (Date is
    // never deviation-checked). Read and validated under the given culture.
    private static ValidationRunResult RunWithDateAtH4(string culture, DateTime answer)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        var saved = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            var currentPath  = Path.Combine(dir, "current.xlsx");
            var templatePath = Path.Combine(dir, "template.xlsx");
            var previousPath = Path.Combine(dir, "previous.xlsx");

            GdV01BaselineFactory.WriteCurrent(currentPath);
            GdV01BaselineFactory.WriteTemplate(templatePath);
            GdV01BaselineFactory.WritePrevious(previousPath);

            SetDateDv(templatePath, value: null);
            SetDateDv(currentPath,  answer);
            SetDateDv(previousPath, answer);

            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
            return GdV01PipelineRunner.Run(GdV01BaselineFactory.Config(),
                currentPath, templatePath, previousPath);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = saved;
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    private static void SetDateDv(string path, DateTime? value)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.First();
        ws.DataValidations.Delete(dv => dv.Ranges.Any(r => r.Contains(ws.Cell("H4"))));
        ws.Cell("H4").CreateDataValidation().Date.EqualOrGreaterThan(Bound);
        if (value is { } v)
        {
            ws.Cell("H4").Value = v;
            ws.Cell("H4").Style.DateFormat.Format = "dd.mm.yyyy";
        }
        wb.Save();
    }
}
