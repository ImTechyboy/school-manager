using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The boxes above a list (UI_GUIDE.md section 7). They stand in one line, and when the line is too narrow
/// (a half-width window, or a side panel beside the list) the rest goes on the next line: nothing runs off the
/// right edge and no sideways scroll bar is needed (Issue 253). A box marked with <see cref="ShareProperty"/>
/// takes the room that is left on its line, from <see cref="ShareLeast"/> to <see cref="ShareMost"/>, so the
/// search box is as wide as it was before.
/// </summary>
public sealed class FilterRow : Panel
{
    /// <summary>The narrowest the sharing box is made before it goes to the next line.</summary>
    public const double ShareLeast = 240;

    /// <summary>The widest the sharing box is made.</summary>
    public const double ShareMost = 420;

    public static readonly DependencyProperty ShareProperty = DependencyProperty.RegisterAttached(
        "Share", typeof(bool), typeof(FilterRow), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetShare(UIElement element) => (bool)element.GetValue(ShareProperty);

    public static void SetShare(UIElement element, bool value) => element.SetValue(ShareProperty, value);

    /// <summary>The lines for this width: the boxes of each, with their widths. Used by both passes, so they cannot differ.</summary>
    private List<List<(UIElement Box, double Width)>> Lines(double room)
    {
        var lines = new List<List<(UIElement Box, double Width)>>();
        var line = new List<(UIElement Box, double Width)>();
        var used = 0.0;

        foreach (var box in InternalChildren.OfType<UIElement>().Where(box => box.Visibility != Visibility.Collapsed))
        {
            box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = GetShare(box) ? ShareLeast : box.DesiredSize.Width;

            if (line.Count > 0 && used + width > room + 0.5)
            {
                lines.Add(line);
                line = [];
                used = 0;
            }

            line.Add((box, width));
            used += width;
        }

        if (line.Count > 0)
        {
            lines.Add(line);
        }

        // The sharing box takes what its line has left, up to its most.
        for (var i = 0; i < lines.Count; i++)
        {
            var spare = room - lines[i].Sum(one => one.Width);

            for (var j = 0; j < lines[i].Count; j++)
            {
                var (box, width) = lines[i][j];

                if (GetShare(box))
                {
                    lines[i][j] = (box, Math.Max(Math.Min(width, room), Math.Min(ShareMost, width + Math.Max(0, spare))));
                }
            }
        }

        return lines;
    }

    protected override Size MeasureOverride(Size available)
    {
        var room = double.IsInfinity(available.Width) ? double.MaxValue / 4 : available.Width;
        var height = 0.0;
        var widest = 0.0;

        foreach (var line in Lines(room))
        {
            var tall = 0.0;
            var across = 0.0;

            foreach (var (box, width) in line)
            {
                box.Measure(new Size(width, double.PositiveInfinity));
                tall = Math.Max(tall, box.DesiredSize.Height);
                across += width;
            }

            height += tall;
            widest = Math.Max(widest, across);
        }

        return new Size(double.IsInfinity(available.Width) ? widest : Math.Min(widest, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var top = 0.0;

        foreach (var line in Lines(final.Width))
        {
            var tall = 0.0;

            foreach (var (box, width) in line)
            {
                box.Measure(new Size(width, double.PositiveInfinity));
                tall = Math.Max(tall, box.DesiredSize.Height);
            }

            var left = 0.0;

            foreach (var (box, width) in line)
            {
                box.Arrange(new Rect(left, top, width, tall));
                left += width;
            }

            top += tall;
        }

        return final;
    }
}
