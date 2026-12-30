using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The panel of a <see cref="SegmentedChoice"/>: equal buttons in one row, at least <see cref="MinColumn"/> wide. When the row does not fit
/// the room it gets, the buttons shrink to their text, and when even that is too wide the row goes on to a second line. A button is
/// never cut off (BUG-TEST-248).
/// </summary>
public sealed class SegmentPanel : Panel
{
    /// <summary>The least width of a button while the row has room.</summary>
    public const double MinColumn = 100;

    private int _columns = 1;
    private double _column;
    private double _row;

    protected override Size MeasureOverride(Size available)
    {
        var count = InternalChildren.Count;

        if (count == 0)
        {
            return new Size(0, 0);
        }

        double widest = 0, tallest = 0;

        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, child.DesiredSize.Width);
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }

        var room = available.Width;
        var wide = Math.Max(MinColumn, widest);

        if (double.IsInfinity(room) || wide * count <= room + 0.01)
        {
            (_columns, _column) = (count, wide);
        }
        else
        {
            // Shrink to the text first, sharing the room equally, then go on to another line.
            var share = Math.Max(widest, Math.Floor(room / count));
            _columns = Math.Min(count, Math.Max(1, (int)Math.Floor(room / share)));
            _column = Math.Max(widest, Math.Floor(room / _columns));
        }

        _row = tallest;

        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(_column, _row));
        }

        var rows = (int)Math.Ceiling(count / (double)_columns);
        return new Size(_columns * _column, rows * _row);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect((i % _columns) * _column, (i / _columns) * _row, _column, _row));
        }

        return finalSize;
    }
}
