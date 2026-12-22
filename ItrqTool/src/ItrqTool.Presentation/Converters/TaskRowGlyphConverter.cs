namespace ItrqTool.Presentation.Converters;

using System.Globalization;
using System.Windows.Data;
using ItrqTool.Presentation.UIModels;

/// <summary>
/// Task row → status glyph. Takes the whole row: a completed task with warnings differs from a clean one.
/// Every glyph is in "Segoe UI Symbol"; plain "Segoe UI" lacks most of them.
/// </summary>
public sealed class TaskRowGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is TaskRowItem row ? row.Status switch
        {
            TaskRowStatus.Pending => "\u25CB",                       // ○
            TaskRowStatus.Ready => "\u25B6",                         // ▶
            TaskRowStatus.Running => "\u23F3",                       // ⏳
            TaskRowStatus.Completed when row.HasWarnings => "\u26A0", // ⚠
            TaskRowStatus.Completed => "\u2714",                     // ✔
            TaskRowStatus.Failed => "\u2716",                        // ✖
            _ => ""
        } : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
