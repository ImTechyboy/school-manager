using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Desktop.Screens.UI25_MarkAttendance;

/// <summary>
/// UI-25: mark a section's students for a day (TASK-054). Everyone starts Present. P, A, L, H and V set the mark of the
/// student you are on and move to the next one. Nothing is saved until Save is pressed, and a second press while saving does nothing.
/// The rules are in the actions: this page only shows what they say.
/// </summary>
public sealed class AttendancePage : UserControl, IUnsavedWork
{
    public const string NoSections = "There is no class to mark yet.";
    public const string Saved = "Saved.";
    public const string Reasoning = "Reason for the change";

    private static readonly AttendanceStatus[] Statuses =
        [AttendanceStatus.Present, AttendanceStatus.Absent, AttendanceStatus.Late, AttendanceStatus.HalfDay, AttendanceStatus.Leave];

    private readonly IAttendanceStore _store;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly ComboBox _section = FormParts.List([]);
    private readonly DatePicker _day = FormParts.Date();
    private readonly MessageBar _message = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel _rows = new() { Name = "AttendanceRows" };
    private readonly TextBlock _footer = FormParts.Text(string.Empty, "Body");
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly StackPanel _reasonPart = new() { Visibility = Visibility.Collapsed };
    private readonly Button _save = new() { Content = "Save" };
    private readonly List<(AttendanceStudent Student, SegmentedChoice Choice)> _lines = [];
    private long? _openSection;
    private AttendanceSheet? _sheet;
    private bool _filling;
    private bool _busy;
    private bool _changed;

    public AttendancePage(IAttendanceStore store, IClock clock, CurrentUser user, long? openSection = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _clock, _user, _openSection) = (store, clock, user, openSection);
        Focusable = false;
        (_section.Name, _day.Name, _rows.Name, _footer.Name, _reason.Name, _save.Name) =
            ("AttendanceSection", "AttendanceDay", "AttendanceRows", "AttendanceFooter", "AttendanceReason", "SaveAttendance");
        _save.SetResourceReference(StyleProperty, "MainButton");
        AutomationProperties.SetName(_section, "Class");
        AutomationProperties.SetName(_day, "Day");
        AutomationProperties.SetName(_reason, Reasoning);
        _day.SelectedDate = clock.Today.ToDateTime(TimeOnly.MinValue);
        _day.DisplayDateEnd = clock.Today.ToDateTime(TimeOnly.MinValue);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(Labelled("Class", _section));
        top.Children.Add(Labelled("Day", _day));
        _reasonPart.Children.Add(FormParts.Text(Reasoning, "Label", 2));
        _reasonPart.Children.Add(_reason);
        _reasonPart.Margin = new Thickness(0, 8, 0, 0);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows, MaxHeight = 320 };
        var page = new StackPanel();
        page.Children.Add(FormParts.Text("Mark attendance", "SectionTitle", 8));
        page.Children.Add(top);
        page.Children.Add(_message);
        page.Children.Add(scroll);
        page.Children.Add(_footer);
        page.Children.Add(_reasonPart);
        _save.HorizontalAlignment = HorizontalAlignment.Left;
        _save.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(_save);
        Content = page;
        _footer.Margin = new Thickness(0, 8, 0, 0);

        _section.SelectionChanged += async (_, _) => await ShowAsync();
        _day.SelectedDateChanged += async (_, _) => await ShowAsync();
        _save.Click += async (_, _) => await SaveAsync();
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>The words on the page when something is wrong or done, or empty.</summary>
    public string Problem => _message.Text;

    /// <summary>Marks were changed on the screen and not saved.</summary>
    public bool HasUnsavedWork => _changed;

    private DateOnly Day => DateOnly.FromDateTime(_day.SelectedDate ?? _clock.Today.ToDateTime(TimeOnly.MinValue));

    /// <summary>The footer under the list, such as "38 present, 3 absent, 1 late".</summary>
    public static string Footer(IEnumerable<AttendanceStatus> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var all = marks.ToList();
        var parts = Statuses
            .Select(status => (Status: status, Count: all.Count(one => one == status)))
            .Where(one => one.Count > 0 || one.Status is AttendanceStatus.Present or AttendanceStatus.Absent)
            .Select(one => $"{IndianFormat.Count(one.Count)} {AttendanceStatusText.Words(one.Status).ToLowerInvariant()}");

        return string.Join(", ", parts);
    }

    public async Task LoadAsync()
    {
        var read = await new ReadAttendanceSectionsAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            Say(read.Error!.Message, MessageKind.Problem);
            _save.IsEnabled = false;
            return;
        }

        _filling = true;
        _section.ItemsSource = read.Value.Select(one => new Pick<long>(one.Id, one.Name)).ToList();
        _section.SelectedItem = _section.Items.Cast<Pick<long>>().FirstOrDefault(one => one.Value == _openSection)
            ?? _section.Items.Cast<Pick<long>>().FirstOrDefault();
        _filling = false;

        if (read.Value.Count == 0)
        {
            Say(NoSections, MessageKind.Problem);
            _save.IsEnabled = false;
            return;
        }

        await ShowAsync();
    }

    private async Task ShowAsync()
    {
        if (_filling || _section.SelectedItem is not Pick<long> section)
        {
            return;
        }

        var read = await new ReadAttendanceAction(_store, _clock).RunAsync(_user, section.Value, Day);
        _rows.Children.Clear();
        _lines.Clear();
        _changed = false;
        _reason.Text = string.Empty;
        _sheet = null;

        if (!read.IsSuccess)
        {
            Say(read.Error!.Message, MessageKind.Problem);
            _footer.Text = string.Empty;
            _save.IsEnabled = false;
            _reasonPart.Visibility = Visibility.Collapsed;
            return;
        }

        _sheet = read.Value;
        var locked = _sheet.Closed ?? _sheet.Locked;
        Say(locked ?? string.Empty, MessageKind.Problem);
        _reasonPart.Visibility = _sheet.NeedsReason ? Visibility.Visible : Visibility.Collapsed;
        _save.IsEnabled = locked is null && _sheet.Students.Count > 0;

        foreach (var student in _sheet.Students)
        {
            AddLine(student, locked is null);
        }

        if (_sheet.Students.Count == 0 && locked is null)
        {
            _rows.Children.Add(FormParts.Text("No students in this class on this day."));
        }

        ShowFooter();
    }

    private void AddLine(AttendanceStudent student, bool enabled)
    {
        var choice = new SegmentedChoice { IsEnabled = enabled, Margin = new Thickness(8, 2, 0, 2) };

        foreach (var status in Statuses)
        {
            choice.Items.Add(AttendanceStatusText.Words(status));
        }

        choice.SelectedIndex = Array.IndexOf(Statuses, student.Status);
        choice.Name = $"Mark{student.EnrolmentId}";
        AutomationProperties.SetName(choice, $"{student.Name}, mark");
        choice.SelectionChanged += (_, _) =>
        {
            _changed = true;
            ShowFooter();
        };
        choice.PreviewKeyDown += (_, e) => OnKey(choice, e);

        var roll = FormParts.Text(student.RollNo?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, "Label");
        roll.Width = 40;
        roll.VerticalAlignment = VerticalAlignment.Center;
        var name = FormParts.Text(student.Name);
        name.Width = 240;
        name.VerticalAlignment = VerticalAlignment.Center;
        _rows.Children.Add(FormParts.Row(roll, name, choice));
        _lines.Add((student, choice));
    }

    // P, A, L, H and V set the mark and go to the next student (UI-25).
    private void OnKey(SegmentedChoice choice, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || KeyChar(e.Key) is not { } letter
            || AttendanceStatusText.FromKey(letter) is not { } status)
        {
            return;
        }

        choice.SelectedIndex = Array.IndexOf(Statuses, status);
        e.Handled = true;
        var at = _lines.FindIndex(one => one.Choice == choice);

        if (at >= 0 && at + 1 < _lines.Count)
        {
            FocusOn(_lines[at + 1].Choice);
        }
    }

    // A list box may not take the focus itself, so the line that is chosen does.
    private static void FocusOn(SegmentedChoice choice)
    {
        choice.UpdateLayout();

        if (choice.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, choice.SelectedIndex)) is ListBoxItem item && item.Focus())
        {
            return;
        }

        choice.Focus();
    }

    private static char? KeyChar(Key key) => key switch
    {
        Key.P => 'P',
        Key.A => 'A',
        Key.L => 'L',
        Key.H => 'H',
        Key.V => 'V',
        _ => null,
    };

    private void ShowFooter() =>
        _footer.Text = Footer(_lines.Select(one => Statuses[Math.Max(0, one.Choice.SelectedIndex)]));

    private async Task SaveAsync()
    {
        if (_busy || _sheet is not { } sheet || _section.SelectedItem is not Pick<long> section)
        {
            return;
        }

        _busy = true;
        _save.IsEnabled = false;

        try
        {
            var marks = _lines.Select(one => new AttendanceMark(one.Student.EnrolmentId, Statuses[Math.Max(0, one.Choice.SelectedIndex)])).ToList();
            var saved = await new MarkAttendanceAction(_store, _clock).RunAsync(_user, section.Value, sheet.Date, sheet.Version, marks, _reason.Text);

            if (!saved.IsSuccess)
            {
                Say(saved.Error!.Message, MessageKind.Problem);
                return;
            }

            _changed = false;
            await ShowAsync();
            Say(Saved, MessageKind.Success);
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = _sheet is { Closed: null, Locked: null, Students.Count: > 0 };
            _ = _save.IsEnabled && _save.Focus();
        }
    }

    private void Say(string text, MessageKind kind)
    {
        _message.Kind = kind;
        _message.Text = text;
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static StackPanel Labelled(string label, FrameworkElement box)
    {
        var part = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        part.Children.Add(FormParts.Text(label, "Label", 2));
        part.Children.Add(box);
        return part;
    }
}
