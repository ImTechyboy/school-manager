using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI44_History;

/// <summary>One change: who, when and why, with the old and new values side by side.</summary>
public sealed class HistoryDrawer : Grid
{
    public const string OnlyPrincipal = "Only the principal can see the details.";
    public const string NoValues = "There are no old or new values for this.";

    private const string None = "-";

    private readonly Drawer _side = new() { Name = "Side" };

    public HistoryDrawer() => Children.Add(_side);

    public bool IsOpen => _side.IsOpen;

    internal Drawer Panel => _side;

    public void Open(HistoryLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        // There is nothing to type here. The keyboard goes to the text, so that the arrow keys scroll it.
        var text = new StackPanel { Focusable = true, Name = "Details", Margin = new Thickness(3) };
        text.SetResourceReference(FocusVisualStyleProperty, "FocusOutline");
        AutomationProperties.SetName(text, line.What);
        text.RequestBringIntoView += (_, e) => e.Handled = ReferenceEquals(e.TargetObject, text);

        // The focus outline is drawn 3 outside the outer panel. The margin above keeps room for it, and taking the
        // focus must not scroll that room away. The words stand a little inside the outline.
        var words = new StackPanel { Margin = new Thickness(6, 2, 6, 0) };
        text.Children.Add(words);
        FormParts.Facts(
            words, ("When", FormParts.Moment(line.At)), ("User", line.User), ("About", line.About), ("Reason", line.Reason));

        if (line.IsHidden)
        {
            words.Children.Add(FormParts.Text(OnlyPrincipal));
        }
        else
        {
            words.Children.Add(line.Values.Count == 0 ? FormParts.Text(NoValues, "Label") : Table(line.Values));
        }

        var page = new StackPanel();
        page.Children.Add(text);
        _side.IsOpen = false;
        _side.Title = line.What;
        _side.Content = page;
        _side.IsOpen = true;
    }

    private static Grid Table(IReadOnlyList<HistoryValue> values)
    {
        var table = new Grid { Name = "Values", Margin = new Thickness(0, 4, 0, 0) };

        foreach (var share in new[] { 5, 6, 6 })
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        }

        Row("TableHeading", string.Empty, "Before", "After", isChanged: false);

        foreach (var value in values)
        {
            Row("Body", value.Name, value.Before ?? None, value.After ?? None, value.Before != value.After);
        }

        return table;

        void Row(string style, string name, string before, string after, bool isChanged)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            Grid.SetColumnSpan(line, 3);
            Grid.SetRow(line, table.RowDefinitions.Count - 1);
            table.Children.Add(line);

            foreach (var (column, words) in new[] { name, before, after }.Index())
            {
                var cell = FormParts.Text(words, column == 0 ? "Label" : style);
                cell.Margin = new Thickness(0, 6, column == 2 ? 0 : 12, 6);
                // An edit keeps some values as they were. The new one stands out where it is another.
                cell.FontWeight = isChanged && column == 2 ? FontWeights.SemiBold : cell.FontWeight;
                Grid.SetColumn(cell, column);
                Grid.SetRow(cell, table.RowDefinitions.Count - 1);
                table.Children.Add(cell);
            }
        }
    }
}
