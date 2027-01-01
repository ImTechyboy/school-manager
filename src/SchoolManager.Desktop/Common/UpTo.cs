using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Its one child, as wide as the room allows up to <see cref="Most"/>, at the left. A fixed width would run past the edge of a narrow window
/// (Issue 253); a child that is only left-aligned would be as narrow as its content.
/// </summary>
public sealed class UpTo : Decorator
{
    public static readonly DependencyProperty MostProperty = DependencyProperty.Register(
        nameof(Most), typeof(double), typeof(UpTo), new FrameworkPropertyMetadata(600.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double Most
    {
        get => (double)GetValue(MostProperty);
        set => SetValue(MostProperty, value);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var width = Math.Min(constraint.Width, Most);
        Child?.Measure(new Size(width, constraint.Height));
        return new Size(width, Child?.DesiredSize.Height ?? 0);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var width = Math.Min(arrangeSize.Width, Most);
        Child?.Arrange(new Rect(0, 0, width, arrangeSize.Height));
        return new Size(width, arrangeSize.Height);
    }
}
