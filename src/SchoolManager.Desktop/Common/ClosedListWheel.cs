using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A list (ComboBox) that is closed does not take the mouse wheel: the page scrolls instead (TEST-247). WPF changes the choice of a closed
/// list that has the keyboard when the wheel turns over it, so a wrong class, section, "Pay by" or refund choice could be saved without
/// anyone seeing it. One handler for every list of the app, set once. An open list keeps the wheel.
/// </summary>
public static class ClosedListWheel
{
    private static bool _set;

    /// <summary>Sets the handler for all lists. Safe to call again.</summary>
    public static void Set()
    {
        if (_set)
        {
            return;
        }

        _set = true;
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(PassOn));
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(PassFromScroller));
    }

    // A scroller that has nothing to scroll in the wheel's direction (the inside of a text box or a date box, a table with all its rows
    // in view, a list at its end) must not keep the wheel: the page behind it scrolls instead. A scroller that can still scroll keeps it.
    private static void PassFromScroller(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer scroller || e.Delta == 0 || InPopup(scroller))
        {
            return;
        }

        var room = e.Delta > 0 ? scroller.VerticalOffset > 0.5 : scroller.VerticalOffset < scroller.ScrollableHeight - 0.5;

        if (room || VisualTreeHelper.GetParent(scroller) is not UIElement parent)
        {
            return;
        }

        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }

    // The list of an open drop-down keeps its wheel: nothing behind a popup is meant to scroll. The root of a popup is not a window.
    private static bool InPopup(DependencyObject element)
    {
        var top = element;

        for (var up = VisualTreeHelper.GetParent(element); up is not null; up = VisualTreeHelper.GetParent(up))
        {
            top = up;
        }

        return top is not Window;
    }

    private static void PassOn(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ComboBox { IsDropDownOpen: false } list)
        {
            return;
        }

        var parent = (UIElement?)(LogicalTreeHelper.GetParent(list) as UIElement) ?? VisualTreeHelper.GetParent(list) as UIElement;
        e.Handled = true;
        parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
    }
}
