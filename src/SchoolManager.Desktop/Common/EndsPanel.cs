using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The line under a list: the page buttons at the left and the buttons of the page at the right. When both do not
/// fit in one line (a half-width window), the right ones go under the left ones, still at the right edge, so
/// nothing runs off the window (Issue 253). It takes the first child as the left part and the second as the right part.
/// </summary>
public sealed class EndsPanel : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size available)
    {
        var (left, right) = Parts();
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        left?.Measure(infinite);
        right?.Measure(infinite);
        var leftSize = left?.DesiredSize ?? default;
        var rightSize = right?.DesiredSize ?? default;

        if (Fits(available.Width, leftSize, rightSize))
        {
            return new Size(leftSize.Width + (leftSize.Width > 0 && rightSize.Width > 0 ? Gap : 0) + rightSize.Width, Math.Max(leftSize.Height, rightSize.Height));
        }

        return new Size(
            Math.Min(available.Width, Math.Max(leftSize.Width, rightSize.Width)), leftSize.Height + Gap + rightSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (left, right) = Parts();
        var leftSize = left?.DesiredSize ?? default;
        var rightSize = right?.DesiredSize ?? default;

        if (Fits(final.Width, leftSize, rightSize))
        {
            left?.Arrange(new Rect(0, 0, leftSize.Width, final.Height));
            right?.Arrange(new Rect(Math.Max(0, final.Width - rightSize.Width), 0, rightSize.Width, final.Height));
            return final;
        }

        left?.Arrange(new Rect(0, 0, Math.Min(leftSize.Width, final.Width), leftSize.Height));
        right?.Arrange(new Rect(
            Math.Max(0, final.Width - rightSize.Width), leftSize.Height + Gap, Math.Min(rightSize.Width, final.Width), rightSize.Height));
        return final;
    }

    private static bool Fits(double room, Size left, Size right) =>
        double.IsInfinity(room) || left.Width + (left.Width > 0 && right.Width > 0 ? Gap : 0) + right.Width <= room + 0.5;

    private (UIElement? Left, UIElement? Right) Parts()
    {
        var parts = InternalChildren.OfType<UIElement>().ToList();
        return (parts.Count > 0 ? parts[0] : null, parts.Count > 1 ? parts[1] : null);
    }
}
