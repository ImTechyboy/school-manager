using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SchoolManager.Desktop.Shell;

/// <summary>The menu, full (204 wide) or folded to its icons (56 wide).</summary>
public partial class Sidebar : UserControl
{
    public const double FullWidth = 204;
    public const double FoldedWidth = 56;

    public Sidebar() => InitializeComponent();

    /// <summary>The user picked a page.</summary>
    public event EventHandler<PageId>? Chosen;

    /// <summary>The user pressed Lock / Out.</summary>
    public event EventHandler? LockAsked;

    public IEnumerable<Button> Buttons => Upper.Children.OfType<Button>().Concat(Lower.Children.OfType<Button>());

    public void Show(IReadOnlyList<MenuItem> items, bool folded, PageId current)
    {
        // The lines are made anew, so the cursor has to be put back if a line had it (BUG-085).
        var had = Buttons.Any(b => b.IsFocused);
        Width = folded ? FoldedWidth : FullWidth;
        Upper.Children.Clear();
        Lower.Children.Clear();

        foreach (var item in items)
        {
            var button = Line(item.Title, item.Icon, folded);
            button.Tag = item.Page == current ? "Current" : null;
            button.Click += (_, _) => Chosen?.Invoke(this, item.Page);
            (item.Lower ? Lower : Upper).Children.Add(button);
        }

        var padlock = Line("Lock / Out", "IconLock", folded);
        padlock.Click += (_, _) => LockAsked?.Invoke(this, EventArgs.Empty);
        Lower.Children.Add(padlock);

        if (had)
        {
            UpdateLayout();
            TakeCursor();
        }
    }

    /// <summary>Puts the cursor on the line of the page on show.</summary>
    public void TakeCursor() => (Buttons.FirstOrDefault(b => Equals(b.Tag, "Current")) ?? Buttons.First()).Focus();

    private static Button Line(string title, string icon, bool folded)
    {
        var picture = new Path { Width = 18, Height = 18, StrokeThickness = 1.8, VerticalAlignment = VerticalAlignment.Center };
        picture.SetResourceReference(Path.DataProperty, icon);
        picture.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(
                System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1),
        });
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(picture);

        if (!folded)
        {
            line.Children.Add(new TextBlock { Text = title, Margin = new Thickness(12, 0, 0, 0) });
        }

        var button = new Button { Content = line, ToolTip = folded ? title : null };
        button.SetResourceReference(StyleProperty, "MenuButton");
        AutomationProperties.SetName(button, title);
        return button;
    }
}
