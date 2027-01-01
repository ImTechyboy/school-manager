using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Desktop.Screens.UI25_MarkAttendance;

/// <summary>
/// UI-25: mark a section's students for a day (TASK-054). Everyone starts Present. P, A, L, H and V set the mark of the
/// student you are on and move to the next one, Up and Down move without changing a mark. Nothing is saved until Save is
/// pressed (in the footer, with the count), and a second press while saving does nothing. The rules are in the actions:
/// this page only shows what they say.
/// </summary>
public sealed class AttendancePage : UserControl, IUnsavedWork, IPageFooter, IFitsNarrow
{
    public const string NoSections = "There is no class to mark yet.";
    public const string Saved = "Saved.";
    public const string Reasoning = "Reason for the change";
    public const string NoDay = "Choose a day.";
    public const string NeedsReason = "Give the reason for changing a day this old.";

    private static readonly AttendanceStatus[] Statuses =
        [AttendanceStatus.Present, AttendanceStatus.Absent, AttendanceStatus.Late, AttendanceStatus.HalfDay, AttendanceStatus.Leave];

    private readonly IAttendanceStore _store;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly ComboBox _section = FormParts.List([]);
    private readonly DatePicker _day = FormParts.Date();
    private readonly MessageBar _message = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly StackPanel _rows = new() { Name = "AttendanceRows", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly StackPanel _reasonPart = new() { Visibility = Visibility.Collapsed };
    private readonly Button _save = new() { Content = "Save" };
    private readonly Button _retry = new() { Content = "Try again", Visibility = Visibility.Collapsed };
    private readonly Button _reload = new() { Content = "Reload", Visibility = Visibility.Collapsed };
    private readonly List<(AttendanceStudent Student, SegmentedChoice Choice)> _lines = [];
    private readonly long? _openSection;
    private AttendanceSheet? _sheet;
    private Pick<long>? _shownSection;
    private DateTime? _shownDay;
    private string _status = string.Empty;
    private int _load;
    private bool _filling;
    private bool _busy;
    private bool _changed;
    private bool _loading;

    public AttendancePage(IAttendanceStore store, IClock clock, CurrentUser user, long? openSection = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _clock, _user, _openSection) = (store, clock, user, openSection);
        Focusable = false;
        (_section.Name, _day.Name, _rows.Name, _reason.Name, _save.Name, _retry.Name, _reload.Name) =
            ("AttendanceSection", "AttendanceDay", "AttendanceRows", "AttendanceReason", "SaveAttendance", "RetryAttendance", "ReloadAttendance");
        _save.SetResourceReference(StyleProperty, "MainButton");
        _retry.SetResourceReference(StyleProperty, "SecondButton");
        _reload.SetResourceReference(StyleProperty, "SecondButton");
        AutomationProperties.SetName(_section, "Class");
        AutomationProperties.SetName(_day, "Day");
        AutomationProperties.SetName(_reason, Reasoning);
        _day.SelectedDate = clock.Today.ToDateTime(TimeOnly.MinValue);
        _day.DisplayDateEnd = clock.Today.ToDateTime(TimeOnly.MinValue);
        _shownDay = _day.SelectedDate;
        _save.IsEnabled = false;

        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(Labelled("Class", _section));
        top.Children.Add(Labelled("Day", _day));
        _reasonPart.Children.Add(FormParts.Text(Reasoning, "Label", 2));
        _reasonPart.Children.Add(_reason);
        _reasonPart.Margin = new Thickness(0, 0, 0, 8);

        var buttons = new WrapPanel { Children = { _retry, _reload } };
        _retry.Margin = new Thickness(0, 0, 8, 8);
        _reload.Margin = new Thickness(0, 0, 8, 8);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows };
        var page = new DockPanel();
        var head = new StackPanel();
        head.Children.Add(FormParts.Text("Mark attendance", "SectionTitle", 8));
        head.Children.Add(top);
        head.Children.Add(_reasonPart);
        head.Children.Add(_message);
        head.Children.Add(buttons);
        DockPanel.SetDock(head, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(scroll);
        Content = page;

        _section.SelectionChanged += async (_, _) => await ChosenAsync();
        _day.SelectedDateChanged += async (_, _) => await ChosenAsync();
        _save.Click += async (_, _) => await SaveAsync();
        _retry.Click += async (_, _) => await TryAgainAsync();
        _reload.Click += async (_, _) => await ReloadAsync();
        Loaded += async (_, _) => await LoadAsync();
        Loaded += (_, _) => FollowWindowWidth();
        Unloaded += (_, _) => StopFollowing();
    }

    // Issue 242. In a window narrower than the page the page scrolls sideways. The rows are kept as wide as what is in view, so the
    // roll number, the name and the five buttons of a student are in view together, and the name wraps when it does not fit.
    private ScrollViewer? _outer;

    private void FollowWindowWidth()
    {
        StopFollowing();
        DependencyObject? at = this;

        while (at is not null && at is not ScrollViewer)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        if (at is not ScrollViewer scroll)
        {
            return;
        }

        _outer = scroll;
        scroll.ScrollChanged += OnOuterScrolled;
        FitRows(scroll);
    }

    private void StopFollowing()
    {
        if (_outer is not null)
        {
            _outer.ScrollChanged -= OnOuterScrolled;
            _outer = null;
        }
    }

    private void OnOuterScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer scroll)
        {
            FitRows(scroll);
        }
    }

    private void FitRows(ScrollViewer scroll) =>
        _rows.MaxWidth = scroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled
            ? double.PositiveInfinity
            : Math.Max(300, scroll.ViewportWidth - 32);

    public event EventHandler? MainButtonChanged;

    /// <summary>Mark attendance fits a window down to 540 wide: the class and day boxes wrap, and a student's buttons go under the name (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>The words on the page when something is wrong or done, or empty.</summary>
    public string Problem => _message.Text;

    /// <summary>True once the list of the day is on the screen, or the reason there is none.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Marks were changed on the screen and not saved.</summary>
    public bool HasUnsavedWork => _changed;

    public Button? MainButton => _save;

    public string Status => _status;

    private DateOnly? Day => _day.SelectedDate is { } chosen ? DateOnly.FromDateTime(chosen) : null;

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
        _retry.Visibility = Visibility.Collapsed;

        if (!read.IsSuccess)
        {
            Fail(read.Error!.Message, retry: true);
            return;
        }

        _filling = true;
        _section.ItemsSource = read.Value.Select(one => new Pick<long>(one.Id, one.Name)).ToList();
        _section.SelectedItem = _section.Items.Cast<Pick<long>>().FirstOrDefault(one => one.Value == _openSection)
            ?? _section.Items.Cast<Pick<long>>().FirstOrDefault();
        _shownSection = _section.SelectedItem as Pick<long>;
        _filling = false;

        if (read.Value.Count == 0)
        {
            Fail(NoSections, retry: false);
            return;
        }

        await ShowAsync(focusFirst: true);
    }

    // The classes may be read already: then only the day of the chosen class is asked for again (BUG-338).
    private async Task TryAgainAsync()
    {
        if (_section.Items.Count > 0)
        {
            await ShowAsync(focusFirst: true);
            return;
        }

        await LoadAsync();
    }

    private void Fail(string text, bool retry)
    {
        Say(text, MessageKind.Problem);
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _rows.IsEnabled = true;
        _save.IsEnabled = false;
        IsReady = true;
        Changed();
    }

    // A class or day chosen while marks are not saved asks first, and the choice goes back if the user stays (BUG-288).
    private async Task ChosenAsync()
    {
        if (_filling)
        {
            return;
        }

        if (_changed && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _filling = true;
            _section.SelectedItem = _shownSection;
            _day.SelectedDate = _shownDay;
            _filling = false;
            return;
        }

        await ShowAsync();
    }

    /// <summary>Asks before marks that are not saved are dropped. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private async Task ReloadAsync()
    {
        if (_changed && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            return;
        }

        await ShowAsync(focusFirst: true);
    }

    private async Task ShowAsync(bool focusFirst = false)
    {
        if (_filling || _section.SelectedItem is not Pick<long> section)
        {
            return;
        }

        _reload.Visibility = Visibility.Collapsed;
        _retry.Visibility = Visibility.Collapsed;
        var mine = ++_load;

        if (Day is not { } day)
        {
            _loading = false;
            Clear();
            Fail(NoDay, retry: false);
            return;
        }

        // Only the answer to the last question is shown, and nothing can be saved while it is awaited (BUG-286).
        _loading = true;
        _save.IsEnabled = false;
        _rows.IsEnabled = false;
        var read = await new ReadAttendanceAction(_store, _clock).RunAsync(_user, section.Value, day);

        if (mine != _load)
        {
            return;
        }

        _loading = false;
        (_shownSection, _shownDay) = (section, _day.SelectedDate);
        Clear();

        if (!read.IsSuccess)
        {
            Fail(read.Error!.Message, retry: read.Error.Kind != AppErrorKind.Rule);
            return;
        }

        _rows.IsEnabled = true;
        _sheet = read.Value;
        var locked = _sheet.Closed ?? _sheet.Locked;
        Say(locked ?? string.Empty, MessageKind.Problem);
        _reasonPart.Visibility = _sheet.NeedsReason ? Visibility.Visible : Visibility.Collapsed;

        foreach (var student in _sheet.Students)
        {
            AddLine(student, locked is null);
        }

        if (_sheet.Students.Count == 0 && locked is null)
        {
            _rows.Children.Add(FormParts.Text("No students in this class on this day."));
        }

        _save.IsEnabled = locked is null && _sheet.Students.Count > 0;
        IsReady = true;
        ShowFooter();

        if (focusFirst && locked is null && _lines.Count > 0)
        {
            FocusOn(_lines[0].Choice);
        }
    }

    private void Clear()
    {
        _rows.Children.Clear();
        _lines.Clear();
        _changed = false;
        _reason.Text = string.Empty;
        _reasonPart.Visibility = Visibility.Collapsed;
        _sheet = null;
        _status = string.Empty;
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
        roll.Name = $"Roll{student.EnrolmentId}";
        var name = FormParts.Text(student.Name);
        name.TextWrapping = TextWrapping.Wrap;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Name = $"Name{student.EnrolmentId}";

        // The roll number and the name come first and the five buttons never shrink. In a window narrower than the page the row is as
        // wide as what is in view: when the name and the five buttons do not fit side by side, the buttons go to the line just under
        // the roll number and the name, never out of view, and a long name wraps onto a second line, never with dots (Issue 242).
        name.Width = 240;
        var who = FormParts.Row(roll, name);
        who.Margin = new Thickness(0, 0, 8, 0);
        choice.Margin = new Thickness(0, 2, 0, 2);
        var line = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        line.Children.Add(who);
        line.Children.Add(choice);

        // With the buttons under the name there is clear space under them, so the buttons are nearer to their own name than to the
        // next student's (BUG-727).
        line.SizeChanged += (_, _) =>
        {
            var under = choice.IsVisible && choice.TranslatePoint(default, line).Y > who.ActualHeight / 2;
            var room = under ? new Thickness(0, 0, 0, 14) : default;

            if (line.Margin != room)
            {
                line.Margin = room;
            }
        };

        // The keyboard (or a click) on a button brings the whole student into view, the roll number and the name too, also on the way
        // up the class, where the name is above its buttons (BUG-731).
        line.RequestBringIntoView += (_, e) =>
        {
            if (!ReferenceEquals(e.TargetObject, line))
            {
                e.Handled = true;
                line.BringIntoView(new Rect(line.RenderSize));
            }
        };
        _rows.Children.Add(line);
        _lines.Add((student, choice));
    }

    // P, A, L, H and V set the mark and go to the next student. Up and Down only move (UI-25). On the last student the
    // keyboard stays on that student, so the arrow keys cannot change its mark by mistake.
    private void OnKey(SegmentedChoice choice, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        var at = _lines.FindIndex(one => one.Choice == choice);

        if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            var to = Math.Clamp(at + (e.Key == Key.Down ? 1 : -1), 0, _lines.Count - 1);
            FocusOn(_lines[to].Choice);
            return;
        }

        if (KeyChar(e.Key) is not { } letter || AttendanceStatusText.FromKey(letter) is not { } status)
        {
            return;
        }

        choice.SelectedIndex = Array.IndexOf(Statuses, status);
        e.Handled = true;
        FocusOn(_lines[Math.Min(at + 1, _lines.Count - 1)].Choice);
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

    private void ShowFooter()
    {
        _status = Footer(_lines.Select(one => Statuses[Math.Max(0, one.Choice.SelectedIndex)]));
        Changed();
    }

    private void Changed() => MainButtonChanged?.Invoke(this, EventArgs.Empty);

    private async Task SaveAsync()
    {
        if (_busy || _loading || _sheet is not { } sheet || _section.SelectedItem is not Pick<long> section)
        {
            return;
        }

        if (sheet.NeedsReason && _reason.Text.Trim().Length == 0)
        {
            Say(NeedsReason, MessageKind.Problem);
            _reason.Focus();
            return;
        }

        // Nothing can be marked or chosen while it saves, so no mark is lost and "Saved." is true (BUG-290).
        _busy = true;
        _save.IsEnabled = false;
        _rows.IsEnabled = _section.IsEnabled = _day.IsEnabled = _reason.IsEnabled = false;
        var keepFocus = KeyboardPlace.IsOn(_save);

        try
        {
            var marks = _lines.Select(one => new AttendanceMark(one.Student.EnrolmentId, Statuses[Math.Max(0, one.Choice.SelectedIndex)])).ToList();
            var saved = await new MarkAttendanceAction(_store, _clock).RunAsync(_user, section.Value, sheet.Date, sheet.Version, marks, _reason.Text);

            if (!saved.IsSuccess)
            {
                _reload.Visibility = saved.Error!.Message == SchoolManager.Application.SchoolSettings.ConcurrentChange.Message
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                Say(saved.Error.Message, MessageKind.Problem);
                return;
            }

            _changed = false;
            await ShowAsync();
            Say(Saved, MessageKind.Success);
        }
        finally
        {
            _busy = false;
            _rows.IsEnabled = _section.IsEnabled = _day.IsEnabled = _reason.IsEnabled = true;
            _save.IsEnabled = !_loading && _sheet is { Closed: null, Locked: null, Students.Count: > 0 };

            if (keepFocus && _save.IsEnabled)
            {
                _save.Focus();
            }
        }
    }

    private void Say(string text, MessageKind kind)
    {
        _message.Kind = kind;
        _message.Text = text;
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        // After the layout has run, so the message and the button under it are both in sight (BUG-334).
        if (text.Length > 0)
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateLayout();
                _message.BringIntoView();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private static StackPanel Labelled(string label, FrameworkElement box)
    {
        var part = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        part.Children.Add(FormParts.Text(label, "Label", 2));
        part.Children.Add(box);
        return part;
    }
}
