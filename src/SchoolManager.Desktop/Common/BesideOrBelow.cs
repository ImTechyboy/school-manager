using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Words with a button or two: the buttons stand at the right of the words when there is room, and under the words when there is not (Issue 253,
/// DEC-155). The words wrap to the room that is left as long as they keep <see cref="WordsLeast"/>; under that the buttons move down. Used where
/// a row of a profile had its buttons docked at the right, which left a narrow window with a few letters of words.
/// </summary>
public sealed class BesideOrBelow : Panel
{
    private readonly UIElement _words;
    private readonly UIElement _buttons;
    private bool _below;

    public BesideOrBelow(UIElement words, UIElement buttons)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(buttons);
        _words = words;
        _buttons = buttons;
        Children.Add(words);
        Children.Add(buttons);
    }

    /// <summary>The least width of the words beside the buttons.</summary>
    public double WordsLeast { get; set; } = 220;

    /// <summary>The space between the words and the buttons.</summary>
    public double Gap { get; set; } = 16;

    protected override Size MeasureOverride(Size available)
    {
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        _buttons.Measure(infinite);
        var side = _buttons.DesiredSize;
        var room = double.IsInfinity(available.Width) ? double.PositiveInfinity : available.Width - side.Width - Gap;
        _below = room < WordsLeast;

        if (!_below)
        {
            _words.Measure(new Size(room, available.Height));

            // The width of the words, the gap and the buttons: in a wide window the buttons follow the words, as they did before (BUG-799).
            var wanted = _words.DesiredSize.Width + Gap + side.Width;
            return new Size(
                double.IsInfinity(available.Width) ? wanted : Math.Min(available.Width, wanted),
                Math.Max(_words.DesiredSize.Height, side.Height));
        }

        _words.Measure(new Size(available.Width, available.Height));
        _buttons.Measure(new Size(available.Width, available.Height));
        return new Size(
            double.IsInfinity(available.Width) ? Math.Max(_words.DesiredSize.Width, _buttons.DesiredSize.Width) : available.Width,
            _words.DesiredSize.Height + 4 + _buttons.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (!_below)
        {
            var side = _buttons.DesiredSize;
            // The buttons stand at the right edge of the room they are given (BUG-809). A row that is set to the left is given only what it
            // asks for (the words, the gap and the buttons), so there the buttons follow the words (BUG-799); a stretched row puts them at the right.
            _buttons.Arrange(new Rect(finalSize.Width - side.Width, 0, side.Width, finalSize.Height));
            _words.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - side.Width - Gap), finalSize.Height));
            return finalSize;
        }

        _words.Arrange(new Rect(0, 0, finalSize.Width, _words.DesiredSize.Height));
        _buttons.Arrange(new Rect(0, _words.DesiredSize.Height + 4, Math.Min(finalSize.Width, _buttons.DesiredSize.Width), _buttons.DesiredSize.Height));
        return finalSize;
    }
}
