using System.Windows;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A page with something of its own in the line of its title, such as tabs. The page itself loses no
/// height to it (DEC-79).
/// </summary>
public interface IPageTitle
{
    /// <summary>Stands right of the title, and keeps its place while the page is open.</summary>
    FrameworkElement TitlePart { get; }
}
