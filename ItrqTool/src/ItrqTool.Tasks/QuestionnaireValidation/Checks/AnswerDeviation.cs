using System.Globalization;
using System.Text.RegularExpressions;

namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

/// <summary>
/// The arithmetic of the RLQ and GD deviation checks (<see cref="CrossYearDeviationCell{T}"/>,
/// <c>GdAnswerDeviationCell</c>, <c>GdV02AnswerDeviationCell</c>): what number an answer is, and whether it moved
/// far enough. Shared on purpose: as three copies it had the same mistakes three times.
/// </summary>
public static class AnswerDeviation
{
    // Doubles carry a tiny rounding error (0.4 → 0.5 computes as 0.2499999…), which must not decide.
    private const double Rounding = 1e-12;

    // Less than the 15 digits Excel keeps: the same number.
    private const double Unchanged = 1e-15;

    // One comma that can't separate thousands: not exactly three digits after it, or more than three or a leading
    // zero before it. "1,234" could be either and stays 1234.
    private static readonly Regex OneComma = new(@"^[+-]?\d+,\d+$", RegexOptions.Compiled);
    private static readonly Regex Thousands = new(@"^[+-]?[1-9]\d{0,2},\d{3}$", RegexOptions.Compiled);

    /// <summary>
    /// Whether |current − previous| / |previous| reaches <paramref name="threshold"/> (a fraction; inclusive). An
    /// unchanged answer never does, also with threshold 0. <paramref name="previous"/> must not be 0.
    /// </summary>
    public static bool Reaches(double current, double previous, double threshold)
    {
        var relativeChange = Math.Abs(current - previous) / Math.Abs(previous);
        return relativeChange > Unchanged && relativeChange >= threshold - Rounding * Math.Max(1, threshold);
    }

    /// <summary>
    /// The number of one answer: the cell's own number when it has a finite one, else its text. The text is a lossy
    /// rendering, so the cell's number always comes first, separately for each side of a comparison.
    /// </summary>
    public static bool TryResolve(object? native, string? text, out double value)
    {
        if (native is double n && double.IsFinite(n))
        {
            value = n;
            return true;
        }
        return TryParse(text, out value);
    }

    // Decimal point and thousands commas ("1,713,402.75"), as the evaluator reads bounds; a comma that can only be a
    // decimal comma ("2,5") is one, instead of being dropped (25).
    private static bool TryParse(string? text, out double value)
    {
        var s = text?.Trim();
        if (s is not null && OneComma.IsMatch(s) && !Thousands.IsMatch(s))
            s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
    }
}
