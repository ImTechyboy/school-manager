using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Cells of one size in rows, like a <see cref="System.Windows.Controls.Primitives.UniformGrid"/> with this many columns, but never so many that
/// a cell is narrower than <see cref="Least"/>: in a narrow window there are fewer columns and more rows, and no box is squeezed (Issue 253).
/// In a window that has room for all the columns it is the same as the uniform grid.
/// </summary>
public sealed class FlowGrid : Panel
{
    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(FlowGrid), new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LeastProperty = DependencyProperty.Register(
        nameof(Least), typeof(double), typeof(FlowGrid), new FrameworkPropertyMetadata(150.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The most columns, when there is room.</summary>
    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    /// <summary>The least width of a cell.</summary>
    public double Least
    {
        get => (double)GetValue(LeastProperty);
        set => SetValue(LeastProperty, value);
    }

    /// <summary>The columns that a width has room for.</summary>
    internal int ColumnsFor(double width) =>
        double.IsInfinity(width) || double.IsNaN(width) ? Math.Max(1, Columns) : Math.Clamp((int)Math.Floor(width / Math.Max(1, Least)), 1, Math.Max(1, Columns));

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = ColumnsFor(availableSize.Width);
        var cell = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width / columns;
        var tallest = 0.0;
        var shown = 0;

        foreach (var child in InternalChildren.OfType<UIElement>().Where(one => one.Visibility != Visibility.Collapsed))
        {
            child.Measure(new Size(cell, double.PositiveInfinity));
            tallest = Math.Max(tallest, child.DesiredSize.Height);
            shown++;
        }

        var widest = InternalChildren.OfType<UIElement>().Where(one => one.Visibility != Visibility.Collapsed).Select(one => one.DesiredSize.Width).DefaultIfEmpty(0).Max();
        var rows = (shown + columns - 1) / columns;
        return new Size(double.IsInfinity(cell) ? widest * columns : availableSize.Width, rows * tallest);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnsFor(finalSize.Width);
        var cell = finalSize.Width / columns;
        var shown = InternalChildren.OfType<UIElement>().Where(one => one.Visibility != Visibility.Collapsed).ToList();
        var tallest = shown.Select(one => one.DesiredSize.Height).DefaultIfEmpty(0).Max();

        for (var at = 0; at < shown.Count; at++)
        {
            shown[at].Arrange(new Rect((at % columns) * cell, (at / columns) * tallest, cell, tallest));
        }

        return finalSize;
    }
}
