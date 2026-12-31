namespace SchoolManager.Desktop.Common;

/// <summary>
/// A page that fits a window as narrow as 540 units without a sideways scroll bar (Issue 253, DEC-155): its filters
/// wrap, its buttons wrap or move under the list, and the spare columns of its table are hidden. The window then does
/// not keep the page at its least width of 992. A page that does not say so keeps it and scrolls sideways, so nothing
/// is ever cut off.
/// </summary>
public interface IFitsNarrow
{
    /// <summary>
    /// True while what the page shows now fits. A page that also shows a form or a profile says false while it does.
    /// The window asks again when the page raises its main button changed event.
    /// </summary>
    bool FitsNarrow { get; }
}
