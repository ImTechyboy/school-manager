using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// DEC-48: when the app switches off the button that has the keyboard, it puts the keyboard on the
/// next sensible box or button when the work ends.
/// </summary>
public static class KeyboardPlace
{
    /// <summary>Asked before the control is switched off.</summary>
    public static bool IsOn(FrameworkElement control)
    {
        ArgumentNullException.ThrowIfNull(control);

        return control.IsKeyboardFocusWithin
            || (Window.GetWindow(control) is { } window && FocusManager.GetFocusedElement(window) == control);
    }

    /// <summary>
    /// Puts the keyboard on <paramref name="next"/>, unless the user has moved it meanwhile. What had
    /// it may be gone from the screen.
    /// </summary>
    public static void Return(FrameworkElement was, FrameworkElement next)
    {
        ArgumentNullException.ThrowIfNull(was);
        ArgumentNullException.ThrowIfNull(next);

        // It may only just have been made. A new box inside a FieldLabel is in the visual tree only after
        // layout, and until then nothing on the screen counts as its holder.
        next.UpdateLayout();
        var window = Window.GetWindow(next);
        var now = window is null ? null : FocusManager.GetFocusedElement(window);

        // Windows hands the keyboard of a switched-off button to whatever holds it.
        if (now is null || now == window || now == was
            || (now is Visual holder && (holder.IsAncestorOf(was) || holder.IsAncestorOf(next))))
        {
            next.Focus();
        }
    }
}
