using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>"Fee types" on UI-20: their order, names, GST and sibling discount.</summary>
public sealed class FeeTypesForm : FeeForm
{
    private static readonly double[] Widths = [32, 40, 40, 200, 180, 88, 160, 104];

    private readonly IFeeSetupStore _store;
    private readonly StackPanel _first = new();
    private readonly StackPanel _list = new() { Name = "FeeTypes" };
    private readonly StackPanel _last = new();
    private readonly List<Line> _lines = [];

    public FeeTypesForm(IFeeSetupStore store, CurrentUser user)
        : base(user)
    {
        _store = store;
        var add = Second("Add fee type");
        add.Name = "AddFeeType";
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 8, 0, 8);
        add.Click += (_, _) =>
        {
            var line = AddLine(new FeeType(null, string.Empty, null, FeeKind.Regular, 0, true, true));
            line.Name.Focus();
            line.Row.BringIntoView();
        };

        Fields.Children.Add(Text(
            "When a payment is split in priority order, it fills these from the top. Drag a line, or use its arrows. A new order affects new receipts only."));
        Add(_first);
        Add(Headings());
        Add(_list);
        Add(_last);
        Add(add);
    }

    /// <summary>The names in their order, as on the screen.</summary>
    public IReadOnlyList<string> Order => _lines.Select(line => line.Name.Text).ToList();

    /// <summary>Puts a fee type in another place. Dragging and the arrows both end here.</summary>
    public void Move(int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= _lines.Count || to >= _lines.Count)
        {
            return;
        }

        var line = _lines[from];
        _lines.RemoveAt(from);
        _lines.Insert(to, line);
        _list.Children.RemoveAt(from);
        _list.Children.Insert(to, line.Row);
        Arrows();
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadFeeTypesAction(_store).RunAsync(User);

        if (!read.IsSuccess)
        {
            return read;
        }

        _lines.Clear();
        _list.Children.Clear();
        _first.Children.Clear();
        _last.Children.Clear();

        foreach (var type in read.Value)
        {
            if (type.CanChange)
            {
                AddLine(type);
            }
            else if (type.Kind == FeeKind.PreviousDues)
            {
                _first.Children.Add(Text($"{type.Name}: always paid first.", "Body"));
            }
            else
            {
                _last.Children.Add(Text($"{type.Name}: fixed, always after the others.", "Body"));
            }
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var types = new List<FeeType>();

        foreach (var line in _lines)
        {
            if (line.Name.Text.Trim().Length == 0)
            {
                return Refused(line.Name, "Enter the fee type's name.");
            }

            if (!PercentText.TryRead(line.Gst.Text, out var gst))
            {
                return Refused(line.Gst, $"{line.Name.Text.Trim()}: {SaveFeeTypesAction.WrongPercent}");
            }

            types.Add(line.Type with
            {
                Name = line.Name.Text,
                HindiName = line.Hindi.Text,
                GstBasisPoints = gst,
                SiblingDiscount = line.Sibling.IsChecked == true,
                Used = line.Used.IsChecked == true,
            });
        }

        return await AskAndSaveAsync(agreed => new SaveFeeTypesAction(_store).RunAsync(User, types, agreed));
    }

    protected override string Snapshot() => string.Join('\n', _lines.Select(line => string.Join(
        '\t', line.Type.Id, line.Name.Text, line.Hindi.Text, Kept(line.Gst), line.Sibling.IsChecked, line.Used.IsChecked)));

    private Line AddLine(FeeType type)
    {
        var line = new Line(
            type, Row(out var rest), rest, Arrow("IconChevronUp"), Arrow("IconChevronDown"), Box(50), Box(50), Box(6),
            Tick("Sibling discount"), Tick("Used"));
        line.Name.Text = type.Name;
        line.Hindi.Text = type.HindiName ?? string.Empty;
        line.Gst.Text = PercentText.Write(type.GstBasisPoints);
        line.Sibling.IsChecked = type.SiblingDiscount;
        line.Used.IsChecked = type.Used;

        AutomationProperties.SetName(line.Name, "Name");
        AutomationProperties.SetName(line.Hindi, "Name in Hindi (optional)");
        AutomationProperties.SetName(line.Gst, "GST %");
        line.Name.TextChanged += (_, _) => Describe(line);
        Describe(line);
        line.Up.Click += (_, _) => Step(line, -1);
        line.Down.Click += (_, _) => Step(line, 1);

        // Transport cannot be hidden, and a type that is not saved yet is simply taken off again.
        FrameworkElement last = line.Used;

        if (type.Kind == FeeKind.Transport)
        {
            last = new Border();
        }
        else if (type.Id is null)
        {
            var remove = new Button { Content = "Remove", HorizontalAlignment = HorizontalAlignment.Left };
            remove.SetResourceReference(StyleProperty, "QuietButton");
            remove.Click += (_, _) => TakeOff(line);
            last = remove;
        }

        var arrows = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        FrameworkElement[] parts = [Handle(line), line.Up, line.Down, line.Name, line.Hindi, line.Gst, line.Sibling, last];

        for (var i = 0; i < parts.Length; i++)
        {
            parts[i].Margin = parts[i] is TextBox ? new Thickness(0, 4, 12, 4) : default;
            parts[i].VerticalAlignment = VerticalAlignment.Center;

            // The arrows stand in a column of their own, so a second row starts under "Name", not under the arrows (BUG-800).
            (i < 3 ? (Panel)arrows : line.Rest).Children.Add(Slot(i, parts[i]));
        }

        line.Row.Children.Insert(0, arrows);
        line.Row.AllowDrop = true;
        line.Row.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(Line)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        line.Row.Drop += (_, e) =>
        {
            // Only a line of this very list: another copy of the app could be dragged from too.
            if (e.Data.GetData(typeof(Line)) is Line dragged)
            {
                Move(_lines.IndexOf(dragged), _lines.IndexOf(line));
            }
        };

        _lines.Add(line);
        _list.Children.Add(line.Row);
        Arrows();
        return line;
    }

    private void TakeOff(Line line)
    {
        _lines.Remove(line);
        _list.Children.Remove(line.Row);
        Arrows();

        // The button that was pressed is gone with its line.
        _lines.LastOrDefault()?.Name.Focus();
    }

    private void Step(Line line, int by)
    {
        var from = _lines.IndexOf(line);
        Move(from, from + by);

        // The keyboard stays with the line, on the other arrow when this one has gone off.
        line.Row.UpdateLayout();
        var (same, other) = by < 0 ? (line.Up, line.Down) : (line.Down, line.Up);
        (same.IsEnabled ? same : other).Focus();
    }

    private void Arrows()
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            _lines[i].Up.IsEnabled = i > 0;
            _lines[i].Down.IsEnabled = i < _lines.Count - 1;
        }
    }

    private static void Describe(Line line)
    {
        AutomationProperties.SetName(line.Up, $"Move {line.Name.Text} up");
        AutomationProperties.SetName(line.Down, $"Move {line.Name.Text} down");
        AutomationProperties.SetName(line.Used, $"{line.Name.Text} is used");
        AutomationProperties.SetName(line.Sibling, $"Sibling discount on {line.Name.Text}");
    }

    private static Grid Headings()
    {
        var row = Row(out var rest);
        var words = new Dictionary<int, string> { [3] = "Name", [4] = "Name in Hindi (optional)", [5] = "GST %" };

        for (var column = 0; column < Widths.Length; column++)
        {
            FrameworkElement? heading = null;

            if (words.TryGetValue(column, out var text))
            {
                heading = Text(text, "TableHeading");
                heading.Margin = new Thickness(0, 8, 0, 0);
            }

            (column < 3 ? null : (Panel)rest)?.Children.Add(Slot(column, heading));
        }

        return row;
    }

    // The parts of a line stand in places of a fixed width, as columns do. In a window too narrow for all of them the line goes on to a
    // second row, and the headings wrap the same way, so each heading still stands over its column (Issue 253).
    // A column for the handle and the arrows, and beside it the other parts, which wrap. A little room above each line tells one fee from the next.
    private static Grid Row(out WrapPanel rest)
    {
        var row = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Widths[0] + Widths[1] + Widths[2]) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rest = new WrapPanel();
        Grid.SetColumn(rest, 1);
        row.Children.Add(rest);
        return row;
    }

    private static Border Slot(int column, FrameworkElement? part) => new() { Width = Widths[column], Child = part };

    private static Border Handle(Line line)
    {
        var handle = new Border
        {
            Child = Icon("IconMenu"),
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeNS,
            Height = 40,
            ToolTip = "Drag to move",
        };
        handle.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                DragDrop.DoDragDrop(handle, new DataObject(typeof(Line), line), DragDropEffects.Move);
            }
        };
        return handle;
    }

    private static Button Arrow(string icon)
    {
        var button = new Button { Content = Icon(icon), Width = 36 };
        button.SetResourceReference(StyleProperty, "QuietButton");
        return button;
    }

    private static Path Icon(string name)
    {
        var icon = new Path
        {
            Width = 18,
            Height = 18,
            StrokeThickness = 1.8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.SetResourceReference(Path.DataProperty, name);
        icon.SetResourceReference(Shape.StrokeProperty, "TextMuted");
        return icon;
    }

    private sealed record Line(
        FeeType Type, Grid Row, WrapPanel Rest, Button Up, Button Down, TextBox Name, TextBox Hindi, TextBox Gst, CheckBox Sibling, CheckBox Used);
}
