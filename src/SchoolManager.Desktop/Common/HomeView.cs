using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;

namespace SchoolManager.Desktop.Common;

/// <summary>What a button or a number on Home opens.</summary>
public enum HomeAsk
{
    CollectFee,
    UnpaidFees,
    AddExpense,
    Receipts,
    ChequesWaiting,
    CollectedToday,
    CollectedMonth,
    Backup,
    NewAdmission,
    ImportStudents,
    Search,
}

/// <summary>
/// What the three home screens share: the greeting, the buttons, and the numbers, which are read in the
/// background and put under them when they come.
/// </summary>
public abstract class HomeView : UserControl
{
    private readonly StackPanel _numbers = new() { Name = "HomeNumbers" };

    protected HomeView(string name, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(clock);
        Focusable = false;
        var hour = clock.UtcNow.ToLocalTime().Hour;
        var time = hour < 12 ? "morning" : hour < 17 ? "afternoon" : "evening";
        Page.Children.Add(FormParts.Text($"Good {time}, {name}", "SectionTitle", 12));
        Page.Children.Add(Buttons);
        Page.Children.Add(_numbers);
        Content = Page;
        Loaded += OnFirstLoaded;
    }

    public event EventHandler<HomeAsk>? Asked;

    /// <summary>The numbers, or why there are none, are on the screen.</summary>
    public bool IsReady { get; private set; }

    protected StackPanel Page { get; } = new();

    protected WrapPanel Buttons { get; } = new() { Margin = new Thickness(0, 0, 0, 12) };

    /// <summary>Puts the numbers into <paramref name="into"/>. Gives the reason if they could not be read.</summary>
    protected abstract Task<string?> ShowNumbersAsync(Panel into);

    protected void Ask(HomeAsk what) => Asked?.Invoke(this, what);

    protected void AddButton(string text, HomeAsk what, bool isMain = false)
    {
        var button = FormParts.Button(text, isMain ? "MainButton" : "SecondButton", () => Ask(what));
        button.Name = $"Home{what}";
        button.Margin = new Thickness(0, 0, 8, 8);
        Buttons.Children.Add(button);
    }

    /// <summary>A number that opens the list it comes from.</summary>
    protected Button Number(string label, string value, HomeAsk what)
    {
        var words = new StackPanel { Margin = new Thickness(8) };
        words.Children.Add(FormParts.Text(label, "Label"));
        words.Children.Add(FormParts.Text(value, "PageTitle"));
        var button = FormParts.Button(string.Empty, "SecondButton", () => Ask(what));
        button.Name = $"Number{what}";
        button.Content = words;
        button.Height = double.NaN;
        button.MinWidth = 200;
        button.Margin = new Thickness(0, 0, 12, 12);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(button, $"{label}: {value}");
        return button;
    }

    /// <summary>A small table that is only read. The last columns named in <paramref name="numbers"/> stand right.</summary>
    public static Grid Table(IReadOnlyList<string> headings, IEnumerable<IReadOnlyList<string>> rows, params int[] numbers)
    {
        ArgumentNullException.ThrowIfNull(headings);
        ArgumentNullException.ThrowIfNull(rows);
        var table = new Grid();

        foreach (var _ in headings)
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        Line(headings, "Label");

        foreach (var row in rows)
        {
            Line(row, "Body");
        }

        return table;

        void Line(IReadOnlyList<string> cells, string style)
        {
            var at = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var column = 0; column < cells.Count; column++)
            {
                var cell = FormParts.Text(cells[column], style);
                cell.Margin = new Thickness(0, 0, 24, 6);
                cell.MaxWidth = 280;
                cell.HorizontalAlignment = numbers.Contains(column) ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                Grid.SetRow(cell, at);
                Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        await ReadAsync();
    }

    private async Task ReadAsync()
    {
        IsReady = false;
        // "Try again" goes away when it is pressed, so the keyboard is given on afterwards (DEC-48).
        var hadKeyboard = _numbers.IsKeyboardFocusWithin;
        _numbers.Children.Clear();
        _numbers.Children.Add(FormParts.Text("Loading..."));
        var found = new StackPanel();
        var wrong = await ShowNumbersAsync(found);
        _numbers.Children.Clear();

        if (wrong is null)
        {
            _numbers.Children.Add(found);
        }
        else
        {
            _numbers.Children.Add(FormParts.Text(wrong, below: 8));
            var again = FormParts.Button("Try again", "SecondButton", async () => await ReadAsync());
            again.Name = "TryAgain";
            again.HorizontalAlignment = HorizontalAlignment.Left;
            _numbers.Children.Add(again);
        }

        if (hadKeyboard)
        {
            _numbers.UpdateLayout();
            _numbers.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        IsReady = true;
    }
}
