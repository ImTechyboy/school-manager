using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The panel of a <see cref="SegmentedChoice"/>: equal buttons in one row, at least <see cref="MinColumn"/> wide. When the row does not fit
/// the room it gets, the buttons shrink to their text, and when even that is too wide the row goes on to a second line. A button is
/// never cut off (BUG-680).
/// </summary>
public sealed class SegmentPanel : Panel
{
    /// <summary>The least width of a button while the row has room.</summary>
    public const double MinColumn = 100;

    private int _columns = 1;
    private double _column;
    private double _row;
    private double _widest;
    private bool _fits;

    /// <summary>The space between two lines of buttons (BUG-682).</summary>
    private const double Gap = 6;

    // Columns and their width for a room: equal buttons that share the whole room while it fits, then buttons as wide as their text, then
    // more lines.
    private void Fit(double room)
    {
        var count = InternalChildren.Count;
        var wide = Math.Max(MinColumn, _widest);

        if (double.IsInfinity(room) || wide * count <= room + 0.01)
        {
            (_columns, _fits) = (count, true);
            _column = double.IsInfinity(room) ? wide : Math.Max(wide, room / count);
            return;
        }

        _fits = false;
        var share = Math.Max(_widest, Math.Floor(room / count));
        _columns = Math.Min(count, Math.Max(1, (int)Math.Floor((room / share) + 0.001)));
        _column = Math.Max(_widest, Math.Floor(room / _columns));
    }

    protected override Size MeasureOverride(Size available)
    {
        var count = InternalChildren.Count;

        if (count == 0)
        {
            return new Size(0, 0);
        }

        _widest = _row = 0;

        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _widest = Math.Max(_widest, child.DesiredSize.Width);
            _row = Math.Max(_row, child.DesiredSize.Height);
        }

        Fit(available.Width);
        // The row asks only for what it needs, as a grid of equal buttons does; the room it is given is shared in Arrange.
        var rows = (int)Math.Ceiling(count / (double)_columns);
        var width = _fits ? count * Math.Max(MinColumn, _widest) : _columns * _column;
        return new Size(width, (rows * _row) + ((rows - 1) * Gap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Fit(finalSize.Width);

        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(_column, _row));
        }

        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(new Rect((i % _columns) * _column, (i / _columns) * (_row + Gap), _column, _row));
        }

        return finalSize;
    }
}
