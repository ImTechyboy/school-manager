using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;

namespace SchoolManager.Desktop.Screens.UI35_IdCards;

/// <summary>
/// UI-35: choose a class or search, tick the students and print their ID cards, 10 to an A4 page. Students with
/// no photo are listed first and marked, so that they are not forgotten. It is a tab of the Certificates page.
/// </summary>
public sealed class IdCardsView : UserControl
{
    private const int MostShown = 300;

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly MessageBar _message = new() { KeepsInView = true, Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _class = FormParts.List([]);
    private readonly TextBox _find = FormParts.Box(longest: 100);
    private readonly StackPanel _lines = new();
    private readonly TextBlock _count = FormParts.Text(string.Empty, "Label");
    private readonly Button _print;
    private readonly Button _show;
    private readonly List<(CheckBox Box, IdCardStudent Student)> _rows = [];
    private IReadOnlyList<SectionChoice> _sections = [];
    private bool _busy;
    private bool _prepared;
    private bool _sectionsRead;

    public IdCardsView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _class.Name = "IdCardClass";
        _class.Width = 220;
        _find.Name = "FindIdCards";
        _find.Width = 260;
        _show = FormParts.Button("Show students", "SecondButton", () => _ = ShowAsync());
        _show.Name = "ShowIdCards";
        _show.Margin = new Thickness(8, 0, 0, 0);
        _print = FormParts.Button("Print cards", "MainButton", () => _ = PrintAsync());
        _print.Name = "PrintIdCards";
        _print.IsEnabled = false;
        _class.SelectionChanged += (_, _) =>
        {
            // The list shows the students of the class that was chosen when it was made. A new class empties it, so that
            // nobody prints the old students under the name of the new class (BUG-446).
            if (_prepared && _rows.Count > 0)
            {
                _lines.Children.Clear();
                _rows.Clear();
                _message.Text = string.Empty;
                Update();
            }
        };
        _find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = ShowAsync();
            }
        };

        var all = FormParts.Button("Tick all", "QuietButton", () => Tick(true));
        all.Name = "TickAll";
        var none = FormParts.Button("Tick none", "QuietButton", () => Tick(false));
        none.Margin = new Thickness(8, 0, 0, 0);
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(_message);
        page.Children.Add(FormParts.Text(
            "Choose a class or type a name, tick the students and print. 10 cards go on each A4 page, 85.6 x 54 mm, with a line to cut along. "
            + "Students with no photo are listed first.", "Label", 8));
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8),
            Children = { _class, new FrameworkElement { Width = 8 }, _find, _show },
        });
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8),
            Children = { all, none, new FrameworkElement { Width = 16 }, _print },
        });
        page.Children.Add(_count);
        page.Children.Add(_lines);
        Content = page;
        Loaded += async (_, _) => await PrepareAsync();
    }

    /// <summary>The keyboard goes to the class box (DEC-48).</summary>
    public void FocusStart() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _class.Focus());

    private async Task PrepareAsync()
    {
        if (_prepared)
        {
            return;
        }

        _prepared = true;
        _sectionsRead = false;
        var sections = await new ReadStudentsAction(_parts.Queries).SectionsAsync(_user);
        _sections = sections.IsSuccess ? [.. sections.Value.Where(one => one.InUse)] : [];
        var choices = new List<object> { "All classes" };
        choices.AddRange(_sections.Select(Words));
        _class.ItemsSource = choices;
        _class.SelectedIndex = 0;

        if (!sections.IsSuccess)
        {
            // Show students tries again to read the classes.
            _prepared = false;
            ShowProblem(sections.Error!.Message + " Press Show students to try again.");
        }
        else
        {
            _sectionsRead = true;
        }
    }

    private static string Words(SectionChoice section) => $"{section.GroupName} {section.Name}";

    private async Task ShowAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _show.IsEnabled = false;
        _message.Text = string.Empty;

        try
        {
            if (!_sectionsRead)
            {
                await PrepareAsync();
            }

            var chosenClass = _class.SelectedIndex;
            var section = _class.SelectedIndex > 0 ? _sections[_class.SelectedIndex - 1] : null;
            var text = _find.Text.Trim();
            var read = await new ReadIdCardStudentsAction(_parts.IdCards!)
                .RunAsync(_user, new StudentFilter(SectionId: section?.Id, Text: text.Length == 0 ? null : text));

            // Another class was chosen while it read: these students belong to the old choice, so they are not shown.
            if (_class.SelectedIndex != chosenClass)
            {
                return;
            }

            // A reading that failed leaves the list and the ticks as they were (BUG-466).
            if (!read.IsSuccess)
            {
                ShowProblem(read.Error!.Message);
                Update();
                return;
            }

            // The students who are ticked stay, above the ones found now, so that a search never drops them (BUG-446).
            var kept = _rows.Where(row => row.Box.IsChecked == true).Select(row => row.Student).ToList();

            // Cleared after the reading, so that a student is never listed twice.
            _lines.Children.Clear();
            _rows.Clear();

            if (read.Value.Count == 0)
            {
                _lines.Children.Add(FormParts.Text("No student was found.", below: 8));
            }

            var listed = kept.Select(student => (Student: student, Ticked: true))
                .Concat(read.Value.Where(student => kept.All(one => one.Id != student.Id)).Take(MostShown).Select(student => (Student: student, Ticked: false)));

            foreach (var (student, ticked) in listed)
            {
                var box = new CheckBox
                {
                    Content = $"{(student.HasPhoto ? string.Empty : "No photo  ·  ")}{student.Name}  ·  {student.ClassName}  ·  Adm. no. {student.AdmissionNo}",
                    Margin = new Thickness(0, 0, 0, 6),
                    IsChecked = ticked,
                }.With("Tick");
                System.Windows.Automation.AutomationProperties.SetName(box, $"Card of {student.Name}, admission no. {student.AdmissionNo}");
                box.Checked += OnTick;
                box.Unchecked += OnTick;
                _rows.Add((box, student));
                _lines.Children.Add(box);
            }

            if (read.Value.Count > MostShown)
            {
                _lines.Children.Add(FormParts.Text($"Only the first {MostShown} are shown. Choose a class or type more of the name.", "Label"));
            }

            Update();
        }
        finally
        {
            _busy = false;
            _show.IsEnabled = true;
            Update();

            // The button was switched off while it read, so the keyboard goes to the first tick box, or back to the button (DEC-48).
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (_rows.Count > 0 ? (UIElement)_rows[0].Box : _show).Focus());
        }
    }

    private void OnTick(object? sender, RoutedEventArgs e) => Changed();

    // A tick that changes makes the last message old: it no longer says what will be printed (BUG-444).
    private void Changed()
    {
        _message.Text = string.Empty;
        Update();
    }

    private void Tick(bool on)
    {
        foreach (var (box, _) in _rows)
        {
            box.IsChecked = on;
        }
    }

    private void Update()
    {
        var chosen = _rows.Count(row => row.Box.IsChecked == true);
        var pages = IdCardRules.Pages(chosen);
        _print.IsEnabled = chosen > 0 && !_busy;
        _count.Text = _rows.Count == 0
            ? string.Empty
            : $"{chosen} chosen of {_rows.Count}  ·  {pages} {(pages == 1 ? "page" : "pages")}"
                + (_rows.Any(row => !row.Student.HasPhoto) ? $"  ·  {_rows.Count(row => !row.Student.HasPhoto)} with no photo" : string.Empty);
    }

    private async Task PrintAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _print.IsEnabled = false;
        _show.IsEnabled = false;

        try
        {
            var ids = _rows.Where(row => row.Box.IsChecked == true).Select(row => row.Student.Id).ToList();
            var printed = await new PrintIdCardsAction(_parts.IdCards!, _parts.Pc!, _parts.IdCardPaper!).RunAsync(_user, ids);
            var worked = printed is { IsSuccess: true, Value.Printed: true };
            _message.Kind = worked ? MessageKind.Success : MessageKind.Problem;

            // After a good print nobody stays ticked, so that the next search never prints the same students again (BUG-466).
            if (worked)
            {
                foreach (var (box, _) in _rows)
                {
                    box.Checked -= OnTick;
                    box.Unchecked -= OnTick;
                    box.IsChecked = false;
                    box.Checked += OnTick;
                    box.Unchecked += OnTick;
                }
            }

            _message.Text = worked
                ? $"{ids.Count} {(ids.Count == 1 ? "card was" : "cards were")} sent to the printer ({IdCardRules.Pages(ids.Count)} A4 {(ids.Count <= IdCardRules.PerPage ? "page" : "pages")})."
                : printed.IsSuccess ? printed.Value.Message : printed.Error!.Message;
        }
        finally
        {
            _busy = false;
            _show.IsEnabled = true;
            Update();
            // After a good print nobody is ticked, so Print cards is off: the keyboard goes to the first tick box, or the button (BUG-474, DEC-48).
            _ = Dispatcher.BeginInvoke(
                DispatcherPriority.Input, () => (_print.IsEnabled ? _print : _rows.Count > 0 ? (UIElement)_rows[0].Box : _show).Focus());
        }
    }

    private void ShowProblem(string text)
    {
        _message.Kind = MessageKind.Problem;
        _message.Text = text;
    }
}
