using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// The footer of the shell: the words of the page on the left and its buttons on the right. When the buttons leave the words less than
/// <see cref="WordsLeast"/>, the words take the whole width and the buttons go under them, at the right end (DEC-155: no word is broken, BUG-856).
/// Both stay children of this panel in both shapes, so the keyboard stays where it was. The first child is the words, the second the buttons.
/// </summary>
public sealed class FooterLine : Panel
{
    /// <summary>The least room for the words beside the buttons.</summary>
    public const double WordsLeast = 160;

    // When the buttons stand under the words, there is room above the words, between the words and the buttons, and under the buttons (BUG-858).
    private const double StackedAbove = 8;
    private const double StackedBetween = 4;
    private const double StackedBelow = 8;

    private bool _stacked;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (words, buttons) = Parts();

        if (words is null || buttons is null)
        {
            return base.MeasureOverride(availableSize);
        }

        var wide = availableSize.Width;
        buttons.Measure(new Size(wide, availableSize.Height));
        var room = wide - buttons.DesiredSize.Width;
        _stacked = !double.IsInfinity(wide) && buttons.DesiredSize.Width > 0 && room < WordsLeast;

        if (_stacked)
        {
            words.Measure(new Size(wide, availableSize.Height));
            return new Size(wide, StackedAbove + words.DesiredSize.Height + StackedBetween + buttons.DesiredSize.Height + StackedBelow);
        }

        words.Measure(new Size(double.IsInfinity(wide) ? wide : Math.Max(0, room), availableSize.Height));
        return new Size(words.DesiredSize.Width + buttons.DesiredSize.Width, Math.Max(words.DesiredSize.Height, buttons.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (words, buttons) = Parts();

        if (words is null || buttons is null)
        {
            return base.ArrangeOverride(finalSize);
        }

        if (_stacked)
        {
            words.Arrange(new Rect(0, StackedAbove, finalSize.Width, words.DesiredSize.Height));
            buttons.Arrange(new Rect(Math.Max(0, finalSize.Width - buttons.DesiredSize.Width), StackedAbove + words.DesiredSize.Height + StackedBetween, Math.Min(buttons.DesiredSize.Width, finalSize.Width), buttons.DesiredSize.Height));
            return finalSize;
        }

        var buttonsWidth = buttons.DesiredSize.Width;
        buttons.Arrange(new Rect(Math.Max(0, finalSize.Width - buttonsWidth), (finalSize.Height - buttons.DesiredSize.Height) / 2, buttonsWidth, buttons.DesiredSize.Height));
        words.Arrange(new Rect(0, (finalSize.Height - words.DesiredSize.Height) / 2, Math.Max(0, finalSize.Width - buttonsWidth), words.DesiredSize.Height));
        return finalSize;
    }

    private (UIElement? Words, UIElement? Buttons) Parts() =>
        InternalChildren.Count >= 2 ? (InternalChildren[0], InternalChildren[1]) : (null, null);
}
