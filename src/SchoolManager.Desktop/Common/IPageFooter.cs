using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A page with a main button. The window shows it in the footer, where it never scrolls away
/// (UI_GUIDE.md section 2), and Ctrl+S presses it.
/// </summary>
public interface IPageFooter
{
    Button? MainButton { get; }

    event EventHandler? MainButtonChanged;

    /// <summary>
    /// The button that starts a new item, or null while the page has none. Ctrl+N presses it when it is
    /// shown and on (DEC-74).
    /// </summary>
    Button? NewButton => null;
}
