using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>
/// The student box of UI-14. What is typed is looked for in all students, also those who left, because
/// they can still pay old dues. Up and Down choose, Enter takes the chosen one, and Esc goes back.
/// </summary>
public sealed class StudentPicker
{
    private const int MostShown = 8;

    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(250);

    private readonly ReadStudentsAction _read;
    private readonly CurrentUser _user;
    private readonly StackPanel _lines = new();
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };

    private List<StudentRow> _found = [];
    private Task _search = Task.CompletedTask;
    private int _at;
    private int _asked;
    private bool _filling;

    public StudentPicker(IStudentQueries queries, CurrentUser user)
    {
        _read = new ReadStudentsAction(queries);
        _user = user;
        Box = FormParts.Box();
        Box.Name = "StudentBox";
        AutomationProperties.SetName(Box, "Student. Type a name, admission number or phone.");
        List = new Border
        {
            Name = "StudentList",
            Child = _lines,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
        };
        List.SetResourceReference(Border.BackgroundProperty, "Surface");
        List.SetResourceReference(Border.BorderBrushProperty, "Edge");
        AutomationProperties.SetLiveSetting(List, AutomationLiveSetting.Polite);

        Box.TextChanged += (_, _) =>
        {
            if (!_filling)
            {
                // An answer to the old letters, or an Enter that waits for it, no longer counts.
                _asked++;
                _typing.Stop();
                _typing.Start();
                Edited?.Invoke(this, EventArgs.Empty);
            }
        };
        Box.PreviewKeyDown += OnKey;
        Box.GotKeyboardFocus += (_, _) => Box.SelectAll();
        Box.LostKeyboardFocus += (_, e) =>
        {
            // Not when the whole window loses the keyboard for a moment.
            if (e.NewFocus is not null)
            {
                GoBack();
            }
        };
        Box.Unloaded += (_, _) => _typing.Stop();
        _typing.Tick += (_, _) => Search();
    }

    public TextBox Box { get; }

    /// <summary>What was found. The page puts it over what is below the box.</summary>
    public Border List { get; }

    public Payer? Chosen { get; private set; }

    /// <summary>The box holds what the page shows, and nothing is being looked for.</summary>
    public bool IsReady => !_typing.IsEnabled && _search.IsCompleted;

    /// <summary>The box names the chosen student, and nobody else is being typed or looked for.</summary>
    public bool IsSettled => Box.Text == (Chosen?.ToString() ?? string.Empty);

    /// <summary>What is in the box changed, so <see cref="IsSettled"/> may have changed too.</summary>
    public event EventHandler? Edited;

    /// <summary>A student was taken from the list.</summary>
    public event EventHandler<Payer>? Taken;

    /// <summary>Enter, when the student in the box is the chosen one already.</summary>
    public event EventHandler? NextAsked;

    /// <summary>Puts a student in the box, or empties it.</summary>
    public void Show(Payer? payer)
    {
        Chosen = payer;
        GoBack();
    }

    private void GoBack()
    {
        _typing.Stop();
        _asked++;
        _found = [];
        List.Visibility = Visibility.Collapsed;
        _filling = true;
        Box.Text = Chosen?.ToString() ?? string.Empty;
        _filling = false;
        AutomationProperties.SetHelpText(Box, string.Empty);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void Search()
    {
        _typing.Stop();
        _search = SearchAsync(++_asked);
    }

    private async Task SearchAsync(int asked)
    {
        var text = Box.Text.Trim();

        if (text.Length == 0)
        {
            _found = [];
            List.Visibility = Visibility.Collapsed;
            return;
        }

        var read = await _read.RunAsync(_user, new StudentFilter(Status: null, Text: text));

        // Only the answer to the last question is shown.
        if (asked != _asked)
        {
            return;
        }

        _lines.Children.Clear();
        _found = [];
        _at = 0;
        List.Visibility = Visibility.Visible;

        if (!read.IsSuccess)
        {
            _lines.Children.Add(ResultLine.Words(read.Error!.Message));
            return;
        }

        var all = read.Value.Rows
            .OrderByDescending(row => string.Equals(row.AdmissionNo, text, StringComparison.OrdinalIgnoreCase))
            .ThenBy(row => row.Status)
            .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _found = all.Take(MostShown).ToList();

        if (_found.Count == 0)
        {
            _lines.Children.Add(ResultLine.Words("No student matches. Check the name, number or phone."));
            return;
        }

        foreach (var row in _found)
        {
            _lines.Children.Add(Line(row));
        }

        if (all.Count > MostShown)
        {
            _lines.Children.Add(ResultLine.Words($"And {IndianFormat.Count(all.Count - MostShown)} more. Type more to find them."));
        }

        Point(0);
    }

    private Border Line(StudentRow row)
    {
        var line = ResultLine.Make(
            Of(row).ToString(),
            [row.Status == StudentStatus.Active ? null : StudentWords.Of(row.Status), row.Parent, row.Phone],
            share: 2);
        line.MouseEnter += (_, _) => Point(_lines.Children.IndexOf(line));
        line.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Take(row);
        };
        return line;
    }

    private static Payer Of(StudentRow row) => new(row.Id, row.Name, row.AdmissionNo, row.ClassName);

    private void Point(int at)
    {
        for (var i = 0; i < _found.Count; i++)
        {
            ResultLine.Mark((Border)_lines.Children[i], i == at);
        }

        _at = at;
        AutomationProperties.SetHelpText(Box, Of(_found[at]).ToString());
    }

    private void Take(StudentRow row)
    {
        Show(Of(row));
        Taken?.Invoke(this, Chosen!);
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up && _found.Count > 0)
        {
            e.Handled = true;
            Point((_at + (e.Key == Key.Down ? 1 : _found.Count - 1)) % _found.Count);
        }
        else if (e.Key == Key.Escape && (List.IsVisible || _typing.IsEnabled || !_search.IsCompleted))
        {
            e.Handled = true;
            GoBack();
            Box.SelectAll();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;

            if (!e.IsRepeat)
            {
                await EnterAsync();
            }
        }
    }

    private async Task EnterAsync()
    {
        // Pressed before the app has looked for the last letters.
        if (_typing.IsEnabled)
        {
            Search();
        }

        var asked = _asked;
        await _search;

        if (asked != _asked)
        {
            return;
        }

        if (_found.Count > 0)
        {
            Take(_found[_at]);
        }
        else if (Chosen is not null && Box.Text == Chosen.ToString())
        {
            NextAsked?.Invoke(this, EventArgs.Empty);
        }
    }
}
