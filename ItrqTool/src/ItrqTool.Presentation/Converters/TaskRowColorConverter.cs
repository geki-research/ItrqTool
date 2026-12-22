namespace ItrqTool.Presentation.Converters;

using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ItrqTool.Presentation.UIModels;

/// <summary>Task row → colour of its status glyph and word; each has a contrast of at least 5:1 on white.</summary>
public sealed class TaskRowColorConverter : IValueConverter
{
    private static readonly SolidColorBrush Waiting = Frozen(0x6E, 0x6E, 0x6E);
    private static readonly SolidColorBrush Current = Frozen(0x15, 0x65, 0xC0);
    private static readonly SolidColorBrush Succeeded = Frozen(0x2E, 0x7D, 0x32);
    private static readonly SolidColorBrush Warning = Frozen(0x9A, 0x5B, 0x00);
    private static readonly SolidColorBrush Failed = Frozen(0xC5, 0x30, 0x30);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is TaskRowItem row ? row.Status switch
        {
            TaskRowStatus.Pending => Waiting,
            TaskRowStatus.Ready or TaskRowStatus.Running => Current,
            TaskRowStatus.Completed when row.HasWarnings => Warning,
            TaskRowStatus.Completed => Succeeded,
            TaskRowStatus.Failed => Failed,
            _ => Brushes.Black
        } : Brushes.Black;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
