using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The mouse wheel and the touchpad of the whole app, set once (TEST-247).
/// A list (ComboBox) that is closed does not take the wheel: WPF would change its choice, so a wrong class, section, "Pay by" or refund
/// choice could be saved without anyone seeing it. The page scrolls instead.
/// A text box, a date box, a table with all its rows in view, or a list at its end has a scroller with nothing to scroll, and WPF lets it
/// keep the wheel, so the page behind it does not move. The page scrolls instead.
/// The distance is in proportion to the wheel: 120 is one notch, which moves the "lines to scroll" of Windows (3 by default, or a screen),
/// and a touchpad that sends many small steps moves the page as far as a mouse that sends one big one. WPF moves a whole notch for every
/// step, however small, which is far too fast on a touchpad. One wheel step moves one scroller once.
/// An open drop-down keeps its own wheel.
/// </summary>
public static class ClosedListWheel
{
    private const double PixelsPerLine = 16;

    // Rows still owed to a list that scrolls by rows, when a small step is less than a row.
    private static readonly ConditionalWeakTable<ScrollViewer, StrongBox<double>> Owed = [];

    private static bool _set;

    /// <summary>Sets the handlers for all lists and scrollers. Safe to call again.</summary>
    public static void Set()
    {
        if (_set)
        {
            return;
        }

        _set = true;
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnList));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnScroller));
    }

    /// <summary>The scroller that a wheel step over this element moves: the nearest one that has room in the direction of the step.</summary>
    internal static ScrollViewer? Chosen(DependencyObject from, int delta)
    {
        for (DependencyObject? at = from; at is not null; at = Up(at))
        {
            // An open list holds the mouse, so a wheel beside it must not move the page under it (BUG-701).
            if (at is ComboBox { IsDropDownOpen: true })
            {
                return null;
            }

            if (at is ScrollViewer scroller && HasRoom(scroller, delta))
            {
                return InPopup(from) ? null : scroller;
            }
        }

        return null;
    }

    /// <summary>Moves a scroller by a wheel step, in proportion to the step.</summary>
    internal static void Move(ScrollViewer scroller, int delta)
    {
        var notches = delta / 120.0;
        var lines = SystemParameters.WheelScrollLines;
        var screen = lines < 0;

        if (ScrollsByRows(scroller))
        {
            // A list that scrolls by rows: the rows owed are kept, so that small steps add up.
            var owed = Owed.GetOrCreateValue(scroller);
            var rows = -notches * (screen ? Math.Max(1, scroller.ViewportHeight) : lines);

            if (owed.Value * rows < 0)
            {
                owed.Value = 0;
            }

            owed.Value += rows;
            var whole = Math.Truncate(owed.Value);
            owed.Value -= whole;

            if (whole != 0)
            {
                ScrollTo(scroller, Math.Clamp(Offset(scroller) + whole, 0, scroller.ScrollableHeight));
            }

            return;
        }

        var pixels = -notches * (screen ? scroller.ViewportHeight : lines * PixelsPerLine);
        ScrollTo(scroller, Math.Clamp(Offset(scroller) + pixels, 0, scroller.ScrollableHeight));
    }

    // The VerticalOffset of a scroller only follows a step when the page is laid out again, and several steps can arrive before that (a
    // touchpad), so each would start from the old place and only one would count. The place a step set is kept until the page is laid out
    // (ScrollChanged): until then the next step goes on from that place.
    private sealed class Placed
    {
        public double Set;
        public bool Waiting;
    }

    private static readonly ConditionalWeakTable<ScrollViewer, Placed> Places = [];

    private static double Offset(ScrollViewer scroller) =>
        Places.TryGetValue(scroller, out var place) && place.Waiting ? place.Set : scroller.VerticalOffset;

    private static void ScrollTo(ScrollViewer scroller, double offset)
    {
        if (!Places.TryGetValue(scroller, out var place))
        {
            place = new Placed();
            Places.Add(scroller, place);
            var made = place;
            scroller.ScrollChanged += (_, _) => made.Waiting = false;
        }

        (place.Set, place.Waiting) = (offset, true);
        scroller.ScrollToVerticalOffset(offset);
    }

    // A table that sets ScrollUnit.Pixel keeps CanContentScroll, but its offset counts pixels, not rows (BUG-699).
    internal static bool ScrollsByRows(ScrollViewer scroller) =>
        scroller.CanContentScroll
        && !(scroller.TemplatedParent is ItemsControl list && VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Pixel);

    private static bool HasRoom(ScrollViewer scroller, int delta) =>
        scroller.ScrollableHeight > 0.5
        && (delta > 0 ? Offset(scroller) > 0.5 : Offset(scroller) < scroller.ScrollableHeight - 0.5);

    // A closed list gives the step to the page behind it, and keeps its own choice.
    private static void OnList(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ComboBox { IsDropDownOpen: false } list)
        {
            return;
        }

        e.Handled = true;

        if (Chosen(list, e.Delta) is { } page)
        {
            Move(page, e.Delta);
        }
    }

    // The step is taken by the nearest scroller that has room. A scroller with no room gives it up, and so does one inside another.
    // The event goes from the window down to the control, so every scroller on the way asks the same question, and only the chosen one moves.
    private static void OnScroller(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer scroller || e.Delta == 0 || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        if (Chosen(source, e.Delta) != scroller)
        {
            return;
        }

        e.Handled = true;
        Move(scroller, e.Delta);
    }

    private static DependencyObject? Up(DependencyObject at) =>
        at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);

    // The list of an open drop-down keeps its wheel: nothing behind a popup is meant to scroll. The root of a popup is not a window.
    private static bool InPopup(DependencyObject element)
    {
        var top = element;

        for (var up = Up(element); up is not null; up = Up(up))
        {
            top = up;
        }

        return top is not Window;
    }
}
