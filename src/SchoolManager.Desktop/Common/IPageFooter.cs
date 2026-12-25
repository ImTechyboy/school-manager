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
}
