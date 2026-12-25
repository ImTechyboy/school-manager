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
}
