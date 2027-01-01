using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Esc in a window or a drawer: a drop-down list that is open takes the key and marks it as taken, but the calendar of a date box closes itself and lets
/// the key go on, so the window would close with it (BUG-813). The window asks before the key reaches the date box whether a calendar is open, and then
/// leaves that one Esc alone.
/// </summary>
public sealed class EscapeGate
{
    private bool _calendarWasOpen;

    /// <summary>Call from the window's PreviewKeyDown, before the controls see the key.</summary>
    public void Before(DependencyObject root, KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key == Key.Escape)
        {
            _calendarWasOpen = CalendarOpenIn(root);
        }
    }

    /// <summary>Call from the window's KeyDown: true when this Esc is for the window (nothing inside took it, and no calendar was open).</summary>
    public bool IsForWindow(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        if (e.Key != Key.Escape)
        {
            return false;
        }

        var calendar = _calendarWasOpen;
        _calendarWasOpen = false;
        return !e.Handled && !calendar;
    }

    private static bool CalendarOpenIn(DependencyObject? part)
    {
        if (part is null)
        {
            return false;
        }

        if (part is DatePicker { IsDropDownOpen: true })
        {
            return true;
        }

        var count = part is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(part) : 0;

        for (var i = 0; i < count; i++)
        {
            if (CalendarOpenIn(VisualTreeHelper.GetChild(part, i)))
            {
                return true;
            }
        }

        return false;
    }
}
