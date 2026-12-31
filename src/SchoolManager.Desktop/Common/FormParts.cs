using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>The small parts that a page written in code is made of, with the looks of the theme.</summary>
internal static class FormParts
{
    public static T With<T>(this T part, string style)
        where T : FrameworkElement
    {
        part.SetResourceReference(FrameworkElement.StyleProperty, style);
        return part;
    }

    public static TextBlock Text(string text, string style = "Body", double below = 0) =>
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, below) }.With(style);

    public static TextBox Box(string? text = null, int longest = 100) =>
        new TextBox { Text = text ?? string.Empty, MaxLength = longest }.With("InputBox");

    public static ComboBox List(IEnumerable<object> choices, object? chosen = null) =>
        new ComboBox { ItemsSource = choices.ToList(), SelectedItem = chosen }.With("DropDown");

    public static DatePicker Date(DateOnly? day = null) =>
        new DatePicker { SelectedDate = day?.ToDateTime(TimeOnly.MinValue) }.With("DateBox");

    public static CheckBox Tick(string text, bool ticked = false) =>
        new CheckBox { Content = text, IsChecked = ticked, Margin = new Thickness(0, 0, 0, 8) }.With("Tick");

    public static Button Button(string text, string style, Action click)
    {
        var button = new Button { Content = text }.With(style);
        button.Click += (_, _) => click();
        return button;
    }

    public static StackPanel Row(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };

        foreach (var part in parts)
        {
            row.Children.Add(part);
        }

        return row;
    }

    /// <summary>A white box with a heading.</summary>
    public static Border Card(string heading, UIElement content)
    {
        var inside = new StackPanel();
        inside.Children.Add(Text(heading, "SectionTitle", 8));
        inside.Children.Add(content);
        var card = new Border
        {
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Child = inside,
        };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    /// <summary>With the year, because a student's history goes back many years.</summary>
    public static string Moment(DateTimeOffset at) =>
        $"{IndianFormat.Date(DateOnly.FromDateTime(at.LocalDateTime))}, {IndianFormat.Time(TimeOnly.FromDateTime(at.LocalDateTime))}";

    /// <summary>Labels with their values. What is empty is left out.</summary>
    public static void Facts(Panel into, params (string Label, string? Value)[] facts)
    {
        foreach (var (label, value) in facts.Where(fact => !string.IsNullOrEmpty(fact.Value)))
        {
            into.Children.Add(Text(label, "Label"));
            into.Children.Add(Text(value!, below: 8));
        }
    }

    /// <param name="width">In pixels, or a share of the room if <paramref name="isShare"/>.</param>
    public static DataGridTextColumn Column(
        string heading, string property, double width, bool isShare = true, bool isNumber = false, bool canSort = true,
        bool wraps = false, string? longest = null) => new()
    {
        Header = heading,
        Binding = new Binding(property) { Mode = BindingMode.OneWay },
        SortMemberPath = property,
        CanUserSort = canSort,
        ElementStyle = Look(wraps ? "CellWrap" : isNumber ? "CellNumber" : "CellText"),
        HeaderStyle = Look(isNumber ? "NumberHeading" : "ColumnHeading"),
        Width = new DataGridLength(width, isShare ? DataGridLengthUnitType.Star : DataGridLengthUnitType.Pixel),

        // A column that shares the room never gets narrower than its heading (Issue 235). A table with no room for
        // all its columns hides the spare ones (ListTable.Spare), because the grid has no sideways scroll bar.
        // Names and months are never cut with dots: a column that has its longest word named never gets narrower than that word (BUG-737).
        MinWidth = isShare ? Math.Max(HeadingWidth(heading), longest is null ? 0 : WordWidth(longest, 14) + 24) : 20,
    };

    /// <summary>The words of a column heading as the heading draws them: 13 semi-bold, with 8 on each side.</summary>
    private static double HeadingWidth(string heading)
    {
        var words = new TextBlock { Text = heading, FontSize = 13, FontWeight = FontWeights.SemiBold };

        if (System.Windows.Application.Current?.TryFindResource("AppFont") is FontFamily font)
        {
            words.FontFamily = font;
        }

        words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(20, Math.Ceiling(words.DesiredSize.Width) + 20);
    }

    private static double WordWidth(string text, double size)
    {
        var words = new TextBlock { Text = text, FontSize = size };

        if (System.Windows.Application.Current?.TryFindResource("AppFont") is FontFamily font)
        {
            words.FontFamily = font;
        }

        words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(words.DesiredSize.Width);
    }

    public static DataGridTemplateColumn PillColumn(
        string heading, string word, string kind, double width, bool canSort = true)
    {
        var pill = new FrameworkElementFactory(typeof(StatusPill));
        pill.SetBinding(ContentControl.ContentProperty, new Binding(word) { Mode = BindingMode.OneWay });
        pill.SetBinding(StatusPill.KindProperty, new Binding(kind) { Mode = BindingMode.OneWay });
        return new DataGridTemplateColumn
        {
            Header = heading,
            SortMemberPath = word,
            CanUserSort = canSort,
            HeaderStyle = Look("ColumnHeading"),
            CellTemplate = new DataTemplate { VisualTree = pill },
            Width = new DataGridLength(width),
        };
    }

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);
}
