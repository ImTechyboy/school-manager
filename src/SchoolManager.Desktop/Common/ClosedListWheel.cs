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
