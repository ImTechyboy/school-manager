using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Holds one part that is <see cref="Limit"/> wide where there is room for it, and as wide as the room where there is not (Issue 253, DEC-155).
/// A fixed width would run past the edge of a narrow window.
/// </summary>
public sealed class Capped : Decorator
{
    /// <summary>The width where there is room.</summary>
    public double Limit { get; set; } = 760;

    protected override Size MeasureOverride(Size available)
    {
        var width = Math.Min(available.Width, Limit);
        Child?.Measure(new Size(width, available.Height));
        return new Size(width, Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(0, 0, Math.Min(finalSize.Width, Limit), finalSize.Height));
        return new Size(Math.Min(finalSize.Width, Limit), finalSize.Height);
    }
}
