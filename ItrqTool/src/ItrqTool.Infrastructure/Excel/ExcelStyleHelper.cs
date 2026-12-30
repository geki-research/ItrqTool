using ClosedXML.Excel;

namespace ItrqTool.Infrastructure.Excel;

internal static class ExcelStyleHelper
{
    private const int TextFormatId = 49;   // Excel's built-in "@"

    internal static void WriteWithStylePreservation(
        IXLWorksheet worksheet, IXLCell cell, string columnLetter, object value)
    {
        // Effective-style capture (lesson 59): cells that inherit from the column style
        // (no explicit XF) lose alignment when a value is written, because ClosedXML
        // materialises a bare default cell style. Capture the effective alignment first,
        // then re-apply after the write.
        var ca = cell.Style.Alignment;
        bool cellExplicit = ca.Horizontal != XLAlignmentHorizontalValues.General
                         || ca.Vertical   != XLAlignmentVerticalValues.Bottom
                         || ca.WrapText   || ca.Indent != 0;

        XLAlignmentHorizontalValues hAlign;
        XLAlignmentVerticalValues   vAlign;
        bool wrap;
        int  indent;
        bool shrink;

        if (cellExplicit)
        {
            hAlign = ca.Horizontal;
            vAlign = ca.Vertical;
            wrap   = ca.WrapText;
            indent = ca.Indent;
            shrink = ca.ShrinkToFit;
        }
        else
        {
            var colStyle = worksheet.Column(columnLetter).Style.Alignment;
            hAlign = colStyle.Horizontal;
            vAlign = colStyle.Vertical;
            wrap   = colStyle.WrapText;
            indent = colStyle.Indent;
            shrink = colStyle.ShrinkToFit;
        }

        var numFmt = cell.Style.NumberFormat.Format;

        switch (value)
        {
            case int      n:  cell.Value = n;  break;
            case long     l:  cell.Value = l;  break;
            case double   d:  cell.Value = d;  break;
            case decimal  m:  cell.Value = m;  break;
            case DateTime dt: cell.Value = dt; break;
            // In a cell formatted as text a time would show as 0.6041…; Excel, too, keeps a time typed there as text.
            case TimeSpan ts when numFmt == "@" || cell.Style.NumberFormat.NumberFormatId == TextFormatId:
                cell.Value = ts.ToString(); break;
            case TimeSpan ts: cell.Value = ts; break;
            case bool     b:  cell.Value = b;  break;
            // An empty text would still count as content for Excel (COUNTA, ISBLANK).
            case "":          cell.Value = Blank.Value; break;
            // ClosedXML takes a leading apostrophe for Excel's text mark and drops it, so it gets one of its own.
            case string   s:  cell.Value = s.StartsWith('\'') ? "'" + s : s;  break;
            default:          cell.Value = value.ToString(); break;
        }

        cell.Style.Alignment.Horizontal  = hAlign;
        cell.Style.Alignment.Vertical    = vAlign;
        cell.Style.Alignment.WrapText    = wrap;
        cell.Style.Alignment.Indent      = indent;
        cell.Style.Alignment.ShrinkToFit = shrink;
        if (!string.IsNullOrEmpty(numFmt))
            cell.Style.NumberFormat.Format = numFmt;
    }
}
