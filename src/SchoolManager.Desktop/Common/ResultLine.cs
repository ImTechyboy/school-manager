using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>One line of what a search box found: a name, and at its right a few details in smaller letters.</summary>
internal static class ResultLine
{
    /// <param name="share">The room of the details, when the name has 3.</param>
    public static Border Make(string name, IEnumerable<string?> details, double share)
    {
        var main = Short(FormParts.Text(name));
        var more = Short(FormParts.Text(string.Join("  ·  ", details.Where(part => !string.IsNullOrEmpty(part))), "Label"));
        more.Margin = new Thickness(12, 0, 0, 0);
        var inside = new Grid();
        inside.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        inside.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        Grid.SetColumn(more, 1);
        inside.Children.Add(main);
        inside.Children.Add(more);
        var line = new Border { Child = inside, Height = 36, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(6) };
        line.SetResourceReference(Border.BackgroundProperty, "Surface");
        return line;
    }

    /// <summary>Shows whether Enter takes this line.</summary>
    public static void Mark(Border line, bool isOn)
    {
        line.SetResourceReference(Border.BackgroundProperty, isOn ? "Selected" : "Surface");

        foreach (var words in ((Grid)line.Child).Children.OfType<TextBlock>())
        {
            words.SetResourceReference(TextBlock.ForegroundProperty, isOn ? "OnSelected" : "Text");
        }
    }

    public static TextBlock Words(string text)
    {
        var words = FormParts.Text(text, "Label");
        words.Margin = new Thickness(8, 6, 8, 6);
        return words;
    }

    private static TextBlock Short(TextBlock text)
    {
        text.TextWrapping = TextWrapping.NoWrap;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        return text;
    }
}
