using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // An open calendar in the "Add expense" panel takes the first Esc: the panel stays, and the next Esc closes it (BUG-850).
    private static IEnumerable<string> BookEscapeKeepsPanel(ThemeService themes)
    {
        var (window, view) = OpenBook(themes, new Book(), Role.Accountant);
        ShellCheck.Click(view.MainButton!);
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);
        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;

        var date = Named<DatePicker>(view, "ExpenseDate");
        date.IsDropDownOpen = true;
        ShellCheck.Pump();
        PressEscape(date);

        if (!view.Side.IsOpen)
        {
            yield return "Esc closes the Add expense panel while its calendar is open";
        }
        else
        {
            date.IsDropDownOpen = false;
            ShellCheck.Pump();
            PressEscape(date);

            if (view.Side.IsOpen)
            {
                yield return "Esc does not close the Add expense panel after the calendar is closed";
            }
        }

        window.Close();
    }

    private static void PressEscape(UIElement on)
    {
        foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
        {
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, Key.Escape) { RoutedEvent = routed };
            on.RaiseEvent(press);

            if (press.Handled)
            {
                break;
            }
        }
    }
}
