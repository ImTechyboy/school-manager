using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Parts in a row that go on a new row when the next one does not fit (Issue 253, DEC-155). Like a <see cref="WrapPanel"/>, but with a gap that is
/// only between two parts, so a part that starts a new row has no empty space before it, and a part is never wider than the room.
/// </summary>
public sealed class Flow : Panel
{
    /// <summary>The space between two parts of a row.</summary>
    public double Gap { get; set; } = 8;

    /// <summary>The space between two rows.</summary>
    public double RowGap { get; set; }

    protected override Size MeasureOverride(Size available)
    {
        var rows = Place(available.Width, measure: true);
        return new Size(double.IsInfinity(available.Width) ? rows.Width : Math.Min(rows.Width, available.Width), rows.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Place(finalSize.Width, measure: false);
        return finalSize;
    }

    private Size Place(double width, bool measure)
    {
        double x = 0, y = 0, rowHeight = 0, widest = 0;
        var any = false;

        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            if (measure)
            {
                child.Measure(new Size(width, double.PositiveInfinity));
            }

            var size = child.DesiredSize;

            if (any && x > 0 && x + Gap + size.Width > width + 0.01)
            {
                y += rowHeight + RowGap;
                x = 0;
                rowHeight = 0;
            }

            x += x > 0 ? Gap : 0;

            if (!measure)
            {
                child.Arrange(new Rect(x, y, size.Width, size.Height));
            }

            x += size.Width;
            rowHeight = Math.Max(rowHeight, size.Height);
            widest = Math.Max(widest, x);
            any = true;
        }

        return new Size(widest, y + rowHeight);
    }
}
