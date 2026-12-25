using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>Asks which classes get a copy of one class's amounts. Esc copies nothing.</summary>
public sealed class CopyBox : Window
{
    private readonly List<(int Row, CheckBox Tick)> _ticks = [];

    /// <param name="names">Every row of the grid.</param>
    /// <param name="from">The row that is copied.</param>
    public CopyBox(string name, IReadOnlyList<string> names, int from)
    {
        ArgumentNullException.ThrowIfNull(names);
        Title = $"Copy {name}";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Surface");

        var fields = new StackPanel { Margin = new Thickness(24), Width = 520 };
        var title = new TextBlock
        {
            Text = $"Copy the amounts of {name} to", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        };
        title.SetResourceReference(StyleProperty, "SectionTitle");
        fields.Children.Add(title);

        var all = Tick("All classes");
        all.Click += (_, _) => _ticks.ForEach(row => row.Tick.IsChecked = all.IsChecked);
        fields.Children.Add(all);
        var list = new WrapPanel { ItemWidth = 168 };

        for (var row = 0; row < names.Count; row++)
        {
            if (row != from)
            {
                var tick = Tick(names[row]);
                _ticks.Add((row, tick));
                list.Children.Add(tick);
            }
        }

        // Many streams must not make the box taller than a small screen.
        fields.Children.Add(new ScrollViewer
        {
            Content = list, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
        });

        var keep = new Button { Content = "Cancel", IsCancel = true };
        keep.SetResourceReference(StyleProperty, "SecondButton");
        var act = new Button { Content = "Copy", IsDefault = true, Margin = new Thickness(12, 0, 0, 0) };
        act.SetResourceReference(StyleProperty, "MainButton");
        act.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 24, 0, 0),
        };
        buttons.Children.Add(keep);
        buttons.Children.Add(act);
        fields.Children.Add(buttons);
        Content = fields;
        Loaded += (_, _) => all.Focus();
    }

    /// <summary>The ticked rows.</summary>
    public IReadOnlyList<int> Chosen => _ticks.Where(row => row.Tick.IsChecked == true).Select(row => row.Row).ToList();

    /// <summary>The rows to copy to, or null when the user gave up.</summary>
    public static IReadOnlyList<int>? Ask(Window? owner, string name, IReadOnlyList<string> names, int from)
    {
        var box = new CopyBox(name, names, from);

        if (owner is { IsVisible: true })
        {
            box.Owner = owner;
        }

        return box.ShowDialog() == true ? box.Chosen : null;
    }

    private static CheckBox Tick(string words)
    {
        var tick = new CheckBox { Content = words };
        tick.SetResourceReference(StyleProperty, "Tick");
        return tick;
    }
}
