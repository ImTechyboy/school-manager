using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Makes a part exactly as high as the room it has on the page. Then only its own list scrolls, and the
/// table's headings and a drawer's buttons stay in view.
/// </summary>
public static class PageRoom
{
    /// <summary>The least height of a part that fills the page.</summary>
    public const double SmallestHeight = 280;
    private const double RoomBelow = 16;

    /// <summary>
    /// Set on the scroll viewer of the page: the least height of a part that fills it. A window of half a screen asks for more (Issue 253, BUG-758),
    /// so the list is never one row high: the page then scrolls down, never sideways.
    /// </summary>
    public static readonly DependencyProperty LeastProperty = DependencyProperty.RegisterAttached(
        "Least", typeof(double), typeof(PageRoom), new PropertyMetadata(SmallestHeight));

    public static double GetLeast(DependencyObject element) => (double)element.GetValue(LeastProperty);

    public static void SetLeast(DependencyObject element, double value) => element.SetValue(LeastProperty, value);

    public static void Fill(FrameworkElement part)
    {
        ArgumentNullException.ThrowIfNull(part);
        ScrollViewer? scroll = null;

        void OnLayout(object? sender, EventArgs e)
        {
            if (scroll is not { Content: UIElement content } || !part.IsVisible || !content.IsAncestorOf(part))
            {
                return;
            }

            var height = Math.Max(
                GetLeast(scroll), scroll.ViewportHeight - part.TranslatePoint(default, content).Y - RoomBelow);

            if (double.IsNaN(part.Height) || Math.Abs(part.Height - height) > 1)
            {
                part.Height = height;
            }
        }

        part.Loaded += (_, _) =>
        {
            scroll = Above(part);
            part.LayoutUpdated -= OnLayout;
            part.LayoutUpdated += OnLayout;
        };
        part.Unloaded += (_, _) => part.LayoutUpdated -= OnLayout;
    }

    private static ScrollViewer? Above(DependencyObject from)
    {
        var at = VisualTreeHelper.GetParent(from);

        while (at is not null and not ScrollViewer)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        return at as ScrollViewer;
    }
}
