using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ItrqTool.Tasks.Shared;

/// <summary>A cell or rectangular range in A1 notation, as indices (1-based) within Excel's sheet limits.</summary>
public readonly record struct A1Range(int FirstColumn, int FirstRow, int LastColumn, int LastRow)
{
    public long CellCount => (long)(LastColumn - FirstColumn + 1) * (LastRow - FirstRow + 1);

    public bool IsSingleCell => FirstColumn == LastColumn && FirstRow == LastRow;

    public bool Overlaps(A1Range other)
        => FirstColumn <= other.LastColumn && other.FirstColumn <= LastColumn
           && FirstRow <= other.LastRow && other.FirstRow <= LastRow;

    public bool Contains(int column, int row)
        => column >= FirstColumn && column <= LastColumn && row >= FirstRow && row <= LastRow;

    /// <summary>Upper-case A1 text, top-left first: <c>G2</c> or <c>G2:H40</c>.</summary>
    public override string ToString()
    {
        var first = $"{A1Address.ColumnLetters(FirstColumn)}{FirstRow}";
        return IsSingleCell ? first : $"{first}:{A1Address.ColumnLetters(LastColumn)}{LastRow}";
    }
}

/// <summary>A1 address parsing within Excel's limits (A1..XFD1048576), shared by the static inject parsers.</summary>
public static class A1Address
{
    public const int MaxRow = 1_048_576;
    public const int MaxColumnIndex = 16_384;   // XFD

    private static readonly Regex CellRegex = new(@"^([A-Za-z]{1,3})([0-9]+)$", RegexOptions.Compiled);

    /// <summary>A single A1 cell within Excel's limits, returned upper-case with its 1-based column index.</summary>
    public static bool TryParseCell(string address, out string column, out int columnIndex, out int row, out string error)
    {
        column = "";
        columnIndex = 0;
        row = 0;
        error = "";
        var m = CellRegex.Match(address);
        if (!m.Success)
        {
            error = $"'{address}' is not a single cell address such as \"G2\" (ranges are not allowed).";
            return false;
        }

        column = m.Groups[1].Value.ToUpperInvariant();
        foreach (var ch in column) columnIndex = columnIndex * 26 + (ch - 'A' + 1);
        var rowOk = int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out row)
                    && row is >= 1 and <= MaxRow;
        if (columnIndex > MaxColumnIndex || !rowOk)
        {
            error = $"'{address}' is outside the worksheet (A1 to XFD{MaxRow}).";
            return false;
        }
        return true;
    }

    /// <summary>A cell (<c>G2</c>) or a range (<c>G2:G40</c>, corners in any order), normalised top-left first.</summary>
    public static bool TryParseRange(string address, out A1Range range, out string error)
    {
        range = default;
        error = "";
        var parts = address.Split(':');
        if (parts.Length is not (1 or 2) || parts.Any(p => !CellRegex.IsMatch(p)))
        {
            error = $"'{address}' is not a cell or range address such as \"G2\" or \"G2:G40\".";
            return false;
        }

        var corners = new List<(int Col, int Row)>(2);
        foreach (var part in parts)
        {
            if (!TryParseCell(part, out _, out var col, out var row, out _))
            {
                error = $"'{address}' is outside the worksheet (A1 to XFD{MaxRow}).";
                return false;
            }
            corners.Add((col, row));
        }

        var (c1, r1) = corners[0];
        var (c2, r2) = corners[^1];
        range = new A1Range(Math.Min(c1, c2), Math.Min(r1, r2), Math.Max(c1, c2), Math.Max(r1, r2));
        return true;
    }

    // Base-26 bijective: 1 = A, 26 = Z, 27 = AA, …
    public static string ColumnLetters(int index)
    {
        var sb = new StringBuilder();
        while (index > 0)
        {
            index--;
            sb.Insert(0, (char)('A' + index % 26));
            index /= 26;
        }
        return sb.ToString();
    }
}
