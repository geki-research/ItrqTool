using System.Globalization;
using System.Windows.Media;
using FluentAssertions;
using Xunit;
using ItrqTool.Presentation.Converters;
using ItrqTool.Presentation.UIModels;

namespace ItrqTool.Integration.Tests;

public sealed class TaskRowConverterTests
{
    private static TaskRowItem Row(TaskRowStatus status, bool hasWarnings = false) =>
        new("task", "task", status, null, hasWarnings);

    private static object Glyph(object value) =>
        new TaskRowGlyphConverter().Convert(value, typeof(string), null!, CultureInfo.InvariantCulture);

    private static string Colour(object value) =>
        ((SolidColorBrush)new TaskRowColorConverter()
            .Convert(value, typeof(Brush), null!, CultureInfo.InvariantCulture)).Color.ToString(CultureInfo.InvariantCulture);

    [Theory]
    [InlineData(TaskRowStatus.Pending, false, "○", "#FF6E6E6E")]
    [InlineData(TaskRowStatus.Ready, false, "▶", "#FF1565C0")]
    [InlineData(TaskRowStatus.Running, false, "⏳", "#FF1565C0")]
    [InlineData(TaskRowStatus.Completed, false, "✔", "#FF2E7D32")]
    [InlineData(TaskRowStatus.Completed, true, "⚠", "#FF9A5B00")]
    [InlineData(TaskRowStatus.Failed, false, "✖", "#FFC53030")]
    public void EachState_HasItsGlyphAndColour(TaskRowStatus status, bool hasWarnings, string glyph, string colour)
    {
        Glyph(Row(status, hasWarnings)).Should().Be(glyph);
        Colour(Row(status, hasWarnings)).Should().Be(colour);
    }

    [Fact]
    public void HasWarnings_OnlyMattersForCompleted()
    {
        foreach (var status in Enum.GetValues<TaskRowStatus>().Where(s => s != TaskRowStatus.Completed))
        {
            Glyph(Row(status, hasWarnings: true)).Should().Be(Glyph(Row(status)));
            Colour(Row(status, hasWarnings: true)).Should().Be(Colour(Row(status)));
        }
    }

    [Fact]
    public void NotATaskRow_GivesNoGlyphAndBlack()
    {
        Glyph("other").Should().Be("");
        Colour("other").Should().Be("#FF000000");
    }
}
