using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A page with a main button. The window shows it in the footer, where it never scrolls away
/// (UI_GUIDE.md section 2), and Ctrl+S presses it.
/// </summary>
public interface IPageFooter
{
    Button? MainButton { get; }

    /// <summary>Stands left of the main button.</summary>
    Button? SecondButton => null;

    /// <summary>A short text at the left of the footer, such as "Balanced: ₹4,000 / ₹4,000 ✓".</summary>
    string Status => string.Empty;

    /// <summary>Raised when any of these changes.</summary>
    event EventHandler? MainButtonChanged;

    /// <summary>
    /// The button that starts a new item, or null while the page has none. Ctrl+N presses it when it is
    /// shown and on (DEC-74).
    /// </summary>
    Button? NewButton => null;

    /// <summary>The page's Print button, or null while it has none. Ctrl+P presses it when it is shown and on.</summary>
    Button? PrintButton => null;
}
