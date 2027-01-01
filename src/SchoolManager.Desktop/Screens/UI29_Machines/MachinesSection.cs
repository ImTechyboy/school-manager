using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI29_Machines;

/// <summary>
/// UI-29 Machines and shifts, a section of Settings (TASK-056): Machines, Shifts, Staff shifts and Leave. "Test
/// connection" is stage 3. The rules are in the actions.
/// </summary>
public sealed class MachinesSection : UserControl, IPageFooter, IUnsavedWork
{
    private readonly SegmentedChoice _choice = new() { Name = "MachineTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly List<UserControl> _tabs;
    private int _shown = -1;

    public MachinesSection(IUnitOfWorkFactory work, IClock clock, CurrentUser user, MachineLinkServices? link = null)
    {
        Focusable = false;
        _tabs = [new MachinesTab(work, clock, user, link), new ShiftsTab(work, clock, user), new StaffShiftsTab(work, clock, user), new LeaveSetupTab(work, clock, user)];

        foreach (var name in new[] { "Machines", "Shifts", "Staff shifts", "Leave" })
        {
            _choice.Items.Add(name);
        }

        foreach (var tab in _tabs.OfType<SetupTab>())
        {
            tab.AskToLeave = () => (AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))();
        }

        foreach (var tab in _tabs.OfType<LeaveSetupTab>())
        {
            tab.AskToLeave = () => (AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))();
        }

        _choice.SelectionChanged += (_, _) => Choose(_choice.SelectedIndex);
        _choice.SelectedIndex = 0;
        var page = new StackPanel();
        _choice.Margin = new Thickness(0, 0, 0, 12);
        page.Children.Add(_choice);
        page.Children.Add(_body);
        Content = page;
    }

    public event EventHandler? MainButtonChanged
    {
        add { }
        remove { }
    }

    public Button? MainButton => null;

    /// <summary>Asks "Leave without saving?" before a tab is left with typed work. False if the user stays. Replaced only by checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    public bool HasUnsavedWork => (_body.Content as IUnsavedWork)?.HasUnsavedWork == true;

    private void Choose(int tab)
    {
        if (tab < 0 || tab == _shown)
        {
            return;
        }

        if (_body.Content is IUnsavedWork { HasUnsavedWork: true }
            && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _choice.SelectedIndex = _shown;
            return;
        }

        _shown = tab;
        _body.Content = _tabs[tab];
    }

    /// <summary>The four tabs. A check chooses one.</summary>
    public SegmentedChoice Tabs => _choice;

    /// <summary>The tab that is shown.</summary>
    public UserControl? Shown => _body.Content as UserControl;
}

/// <summary>
/// What the tabs share: a message line, a table in the look of the app, and a form below it. A box with a
/// mistake shows it under the box and gets the cursor. Typed work is not lost without a question.
/// </summary>
public abstract class SetupTab : UserControl, IUnsavedWork
{
    private readonly PagedRows<object> _rows = new([]);
    private readonly List<FieldLabel> _fields = [];
    private readonly Button _again;
    private string? _baseline;

    protected SetupTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user, double tableHeight = 240)
    {
        Work = work;
        Clock = clock;
        User = user;
        Focusable = false;
        Done = new MessageBar { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
        Problem = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
        _again = new Button { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
        _again.SetResourceReference(StyleProperty, "SecondButton");
        _again.Click += async (_, _) => await ReloadAsync();
        Table = new ListTable { Source = _rows, MaxHeight = tableHeight };
        Table.RowOpened += (_, row) =>
        {
            if (MayLeave())
            {
                Chosen(row);
            }
            else
            {
                Table.SelectedItem = null;
            }
        };
        Form = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var page = new StackPanel();
        page.Children.Add(Done);
        page.Children.Add(Problem);
        page.Children.Add(_again);
        page.Children.Add(Table);
        page.Children.Add(Form);
        Content = page;
        Loaded += async (_, _) => await ReloadAsync();
    }

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Set by the section.</summary>
    public Func<bool>? AskToLeave { get; set; }

    public bool HasUnsavedWork => Busy || Typed;

    /// <summary>The boxes hold what is not saved. Unlike <see cref="HasUnsavedWork"/> it is not true while a button runs (BUG-552).</summary>
    protected bool Typed => _baseline is not null && Snapshot() != _baseline;

    /// <summary>The message line and the table, for a check.</summary>
    public MessageBar ProblemBar => Problem;

    public ListTable ListTable => Table;

    protected IUnitOfWorkFactory Work { get; }

    protected IClock Clock { get; }

    protected CurrentUser User { get; }

    protected MessageBar Done { get; }

    protected MessageBar Problem { get; }

    protected ListTable Table { get; }

    protected StackPanel Form { get; }

    protected bool Busy { get; private set; }

    protected bool MayEdit => RolePermissions.For(User.Role, new Permission(Area.MachinesAndShifts, Verb.Edit)) == Grant.Yes;

    protected abstract Task ReloadAsync();

    protected abstract void Chosen(object? row);

    /// <summary>Everything typed or chosen in the form, as one text. It is compared with how the form was opened.</summary>
    protected abstract string Snapshot();

    /// <summary>The message that belongs under a box, or null for a message that belongs on the bar.</summary>
    protected virtual FieldLabel? Blame(string message) => null;

    /// <summary>Remembers how the form looks now, as the saved state.</summary>
    protected void Saved() => _baseline = Snapshot();

    protected void Columns(params (string Heading, string Property, double Share)[] columns) => Columns(wrapLast: false, columns);

    /// <param name="wrapLast">Kept for the callers: every column goes onto several lines now, so that a long text is never cut off.</param>
    protected void Columns(bool wrapLast, params (string Heading, string Property, double Share)[] columns)
    {
        foreach (var (heading, property, share) in columns)
        {
            Table.Columns.Add(new DataGridTextColumn
            {
                Header = heading,
                Binding = new Binding(property) { Mode = BindingMode.OneWay },
                CanUserSort = false,
                ElementStyle = Look("CellWrap"),
                HeaderStyle = Look("ColumnHeading"),
                Width = new DataGridLength(share, DataGridLengthUnitType.Star),
            });
        }
    }

    /// <summary>
    /// The least width of each column, and which ones go when the window is too narrow for all, in the order they go (DEC-155):
    /// the ones that are also in the form below go first, and the name, the status and the key column stay.
    /// Names and words go onto a second line, they are never cut with dots (Issue 253).
    /// </summary>
    protected void Fit(int[] goFirst, params double[] least)
    {
        for (var at = 0; at < least.Length && at < Table.Columns.Count; at++)
        {
            Table.Columns[at].MinWidth = least[at];
        }

        foreach (var at in goFirst)
        {
            Table.Spare.Add(Table.Columns[at]);
        }
    }

    /// <summary>Buttons in a row that goes on to a second row when the window is narrow.</summary>
    protected static WrapPanel Buttons(params UIElement[] parts)
    {
        var row = new WrapPanel();

        foreach (var part in parts)
        {
            row.Children.Add(part);
        }

        return row;
    }

    protected void Fill<T>(IEnumerable<T> rows)
        where T : class => _rows.Replace(rows);

    /// <summary>True if the form may be replaced: nothing typed, or the user chose to leave it.</summary>
    protected bool MayLeave() => !HasUnsavedWork || Ask();

    /// <summary>Asks "Leave without saving?". True if the user chooses to leave.</summary>
    protected bool Ask() => (AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))();

    protected FieldLabel Field(string label, UIElement box, bool optional = false)
    {
        var field = new FieldLabel { Label = label, IsOptional = optional, Content = box, Margin = new Thickness(0, 0, 0, 8) };
        _fields.Add(field);
        Form.Children.Add(field);
        return field;
    }

    /// <param name="loses">Says whether pressing the button would lose typed work. Then it asks first.</param>
    protected Button AddButton(string text, Func<Task> click, string style = "SecondButton", bool asksFirst = false, Func<bool>? loses = null)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(StyleProperty, style);
        button.Click += async (_, _) =>
        {
            if (Busy)
            {
                return;
            }

            var lost = asksFirst ? HasUnsavedWork : loses?.Invoke() == true;

            if (!lost || Ask())
            {
                await Run(click);
            }
        };
        return button;
    }

    /// <summary>The list could not be read: the bar says so, and Try again reads it again.</summary>
    protected void ReadFailed(string message)
    {
        Problem.Text = message;
        _again.Visibility = Visibility.Visible;
    }

    /// <summary>The list was read: the old message and Try again go away, and the keyboard goes to the table (BUG-278).</summary>
    protected void ReadWorked()
    {
        if (_again.Visibility == Visibility.Visible)
        {
            _again.Visibility = Visibility.Collapsed;
            Problem.Text = string.Empty;
            Table.Focus();
        }
    }

    /// <summary>Shows a mistake under its box, with the cursor there, or on the bar if no box is to blame.</summary>
    protected void Fail(string message, FieldLabel? field = null)
    {
        field ??= Blame(message);

        if (field is null)
        {
            Problem.Text = message;
            return;
        }

        field.Error = message;
        (field.Content as UIElement)?.Focus();
    }

    /// <summary>Runs one save. A second press while it works does nothing, and the answer is shown here.</summary>
    protected async Task Run(Func<Task> work)
    {
        if (Busy)
        {
            return;
        }

        Busy = true;
        Done.Text = Problem.Text = string.Empty;

        foreach (var field in _fields)
        {
            field.Error = string.Empty;
        }

        try
        {
            await work();
        }
        finally
        {
            Busy = false;
        }
    }

    protected async Task<bool> Finished(Result result, string saved)
    {
        if (!result.IsSuccess)
        {
            Fail(result.Error!.Message);
            return false;
        }

        Done.Text = saved;
        await ReloadAsync();
        return true;
    }

    protected static DateOnly? DayOf(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    protected static string Days(IEnumerable<int> days) => string.Join(", ", days.Select(day => DayNames[day - 1]));

    protected static readonly string[] DayNames = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);
}

public sealed class MachinesTab : SetupTab
{
    private readonly TextBox _name = FormParts.Box();
    private readonly TextBox _ip = FormParts.Box(longest: 15);
    private readonly TextBox _port = FormParts.Box(longest: 5);
    private readonly TextBox _userId = FormParts.Box(longest: 20);
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly PagedRows<object> _userRows = new([]);
    private readonly ListTable _users;
    private readonly Button _off = new() { Content = "Switch off", Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _how = FormParts.List([FileWords, LanWords]);
    private readonly TextBox _number = FormParts.Box(longest: 5);
    private readonly TextBox _minutes = FormParts.Box(longest: 2);
    private readonly TextBlock _linkStatus = FormParts.Text(string.Empty, "Label", 8);
    private readonly MachineLinkServices? _services;
    private readonly FieldLabel _nameField;
    private readonly FieldLabel _ipField;
    private readonly FieldLabel _portField;
    private readonly FieldLabel _howField;
    private readonly FieldLabel _numberField;
    private readonly FieldLabel _minutesField;
    private Button? _test;
    private Button? _switchLink;
    private Button? _fix;
    private readonly FieldLabel _userIdField;
    private readonly FieldLabel _staffField;
    private MachineList _list = new([], [], [], []);
    private MachineRow? _machine;
    private string _upper = string.Empty;

    private const string FileWords = "File import";
    private const string LanWords = "Realtime T-52 on the network";

    public MachinesTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user, MachineLinkServices? services = null)
        : base(work, clock, user)
    {
        _services = services;
        Columns(
            ("Machine", nameof(MachineLine.Name), 2), ("Type", nameof(MachineLine.Type), 1), ("IP address", nameof(MachineLine.Address), 1.3),
            ("Port", nameof(MachineLine.Port), 0.7), ("Status", nameof(MachineLine.Status), 1));
        Fit([3, 2], 120, 90, 140, 70, 100);
        _users = SmallTable.Make(_userRows, 160, ("Machine User ID", nameof(MachineUserLine.MachineUserId), 1), ("Staff member", nameof(MachineUserLine.Staff), 2));
        _users.Margin = new Thickness(0, 0, 0, 12);
        _users.Columns[0].MinWidth = 140;
        _users.Columns[1].MinWidth = 140;

        _nameField = Field("Name", _name);
        _ipField = Field("IP address", _ip, optional: true);
        _portField = Field("Port", _port, optional: true);
        _howField = Field("How this machine is read", _how);
        _numberField = Field("Machine number (not used yet)", _number);
        _minutesField = Field("Check every (minutes)", _minutes);
        _off.SetResourceReference(StyleProperty, "SecondButton");
        _off.Click += async (_, _) =>
        {
            if (!Busy && (!HasUnsavedWork || Ask()))
            {
                await Run(SwitchAsync);
            }
        };
        Form.Children.Add(Buttons(AddButton("New machine", () => { Show(null); return Task.CompletedTask; }, asksFirst: true), _off, AddButton("Save", SaveAsync, "MainButton")));
        _test = AddButton("Test connection", TestAsync);
        _switchLink = AddButton("Switch link on", SwitchLinkAsync);
        _fix = AddButton("Fix clock", FixClockAsync);
        _fix.Name = "FixClock";
        Form.Children.Add(Buttons(_test, _switchLink, _fix));
        Form.Children.Add(_linkStatus);
        Form.Children.Add(FormParts.Text("Files from the machine can always be imported. With the type Realtime T-52 on the network the app also reads the machine by itself while it is open, once the Principal switches the link on. A new address or port switches the link off.", "Label", 8));
        Form.Children.Add(FormParts.Text("Machine User IDs", "SectionTitle", 4));
        Form.Children.Add(_users);
        _userIdField = Field("Machine User ID", _userId);
        _staffField = Field("Staff member", _staff);
        Form.Children.Add(Buttons(AddButton("Match", MatchAsync, "MainButton", loses: UpperChanged), AddButton("Remove match", UnmatchAsync, loses: () => HasUnsavedWork)));
    }

    protected override async Task ReloadAsync()
    {
        var read = await new ReadMachinesAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            ReadFailed(read.Error!.Message);
            return;
        }

        ReadWorked();
        _list = read.Value;
        Fill(_list.Machines.Select(machine => new MachineLine(machine)));
        _staff.ItemsSource = _list.Staff.Where(staff => !staff.HasLeft).Select(staff => new Pick<long>(staff.Id, $"{staff.FullName} ({staff.StaffNo})")).ToList();
        Show(_machine is null ? null : _list.Machines.FirstOrDefault(machine => machine.Id == _machine.Id));
    }

    protected override void Chosen(object? row) => Show((row as MachineLine)?.Row);

    protected override string Snapshot() =>
        string.Join('|', _machine?.Id, _name.Text, _ip.Text, _port.Text, _how.SelectedIndex, _number.Text, _minutes.Text, _userId.Text, (_staff.SelectedItem as Pick<long>)?.Value);

    // Match and Remove match read the list again, so the boxes above them are lost if they were changed (BUG-246).
    private bool UpperChanged() => string.Join('|', _machine?.Id, _name.Text, _ip.Text, _port.Text, _how.SelectedIndex, _number.Text, _minutes.Text) != _upper;

    protected override FieldLabel? Blame(string message) => message switch
    {
        AttendanceRules.NoName or AttendanceRules.NameUsed => _nameField,
        AttendanceRules.WrongAddress => _ipField,
        AttendanceRules.WrongPort => _portField,
        MachineLinkRules.WrongType => _howField,
        MachineLinkRules.WrongNumber => _numberField,
        MachineLinkRules.WrongMinutes => _minutesField,
        AttendanceRules.NoMachineUser or AttendanceRules.MachineUserUsed => _userIdField,
        AttendanceRules.NoStaff or AttendanceRules.StaffLeft => _staffField,
        _ => null,
    };

    private void Show(MachineRow? machine)
    {
        _machine = machine;
        _name.Text = machine?.Details.Name ?? string.Empty;
        _ip.Text = machine?.Details.IpAddress ?? string.Empty;
        _port.Text = machine?.Details.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        var link = machine is null ? null : _list.Links?.FirstOrDefault(one => one.MachineId == machine.Id);
        _how.SelectedIndex = machine?.AdapterCode == GetFromMachineAction.LanCodeText ? 1 : 0;
        _number.Text = (link?.MachineNumber ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _minutes.Text = (link?.CheckMinutes ?? 5).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _linkStatus.Text = LinkWords(machine, link);
        _linkStatus.Visibility = machine is null ? Visibility.Collapsed : Visibility.Visible;
        _test!.Visibility = machine is { AdapterCode: GetFromMachineAction.LanCodeText } && _services is not null && MayEdit ? Visibility.Visible : Visibility.Collapsed;
        _fix!.Visibility = machine is { AdapterCode: GetFromMachineAction.LanCodeText } && _services is not null && MayEdit ? Visibility.Visible : Visibility.Collapsed;
        _switchLink!.Visibility = machine is not null && User.Role == Role.Principal ? Visibility.Visible : Visibility.Collapsed;
        _switchLink.Content = link is { LinkOn: true } ? "Switch link off" : "Switch link on";
        _userId.Text = string.Empty;
        _staff.SelectedItem = null;
        _upper = string.Join('|', _machine?.Id, _name.Text, _ip.Text, _port.Text, _how.SelectedIndex, _number.Text, _minutes.Text);
        _off.Content = machine is { IsActive: false } ? "Switch on" : "Switch off";
        _off.Visibility = machine is null ? Visibility.Collapsed : Visibility.Visible;
        _userRows.Replace(machine is null
            ? []
            : _list.Users.Where(one => one.MachineId == machine.Id).Select(one => new MachineUserLine(
                one, _list.Staff.FirstOrDefault(staff => staff.Id == one.StaffId)?.FullName ?? string.Empty)).ToList());
        Saved();
    }

    private async Task SaveAsync()
    {
        int? port = int.TryParse(_port.Text, out var number) ? number : string.IsNullOrWhiteSpace(_port.Text) ? null : 0;
        var settings = new MachineLinkSettings(
            _how.SelectedIndex == 1 ? GetFromMachineAction.LanCodeText : MachineLinkRules.FileCode,
            int.TryParse(_number.Text, out var machineNumber) ? machineNumber : 0,
            int.TryParse(_minutes.Text, out var minutes) ? minutes : 0);

        // Every box is checked before anything is saved, so a mistake in the link leaves the machine as it was.
        if (MachineLinkRules.Problem(settings) is { } wrong)
        {
            Fail(wrong);
            return;
        }

        var saved = await new SaveMachineAction(Work, Clock).RunAsync(User, _machine?.Id, new MachineDetails(_name.Text, _ip.Text, port));

        if (!saved.IsSuccess)
        {
            await Finished(saved, "Saved.");
            return;
        }

        var link = await new SaveMachineLinkAction(Work, Clock).RunAsync(User, saved.Value, settings);

        if (!link.IsSuccess)
        {
            // The machine itself is saved. The reload shows it, and the mistake of the link stays under its box.
            _machine = null;
            await ReloadAsync();
            Fail(link.Error!.Message);
            return;
        }

        await Finished(link, "Saved.");
    }

    private async Task TestAsync()
    {
        if (_machine is not { } machine || _services is null)
        {
            Problem.Text = AttendanceRules.NoMachine;
            return;
        }

        if (Typed)
        {
            Problem.Text = "Save the machine first, then test the connection.";
            return;
        }

        var test = await new TestMachineAction(Work, _services.Link, _services.Gate, Clock).RunAsync(User, machine.Id);

        if (!test.IsSuccess)
        {
            Problem.Text = test.Error!.Message;
            return;
        }

        var words = $"{test.Value.Message} {test.Value.ClockWords}";

        // A machine that is more than 2 minutes wrong is a warning. The app never fixes it by itself (DEC-129).
        if (test.Value.Succeeded && !test.Value.ClockIsWrong)
        {
            Done.Text = words;
        }
        else
        {
            Problem.Text = test.Value.ClockIsWrong ? $"{words} Press Fix clock to set it right." : words;
        }
    }

    /// <summary>Asked before the clock is set, with the words that show both times. Tests answer it.</summary>
    public Func<string, bool>? AskToFix { get; set; }

    private async Task FixClockAsync()
    {
        if (_machine is not { } machine || _services is null)
        {
            Problem.Text = AttendanceRules.NoMachine;
            return;
        }

        if (Typed)
        {
            Problem.Text = "Save the machine first, then fix the clock.";
            return;
        }

        var test = await new TestMachineAction(Work, _services.Link, _services.Gate, Clock).RunAsync(User, machine.Id);

        if (!test.IsSuccess || !test.Value.Succeeded)
        {
            Problem.Text = test.IsSuccess ? $"The clock was not changed. {test.Value.Message}" : test.Error!.Message;
            return;
        }

        var text = $"{test.Value.ClockWords} The clock of the machine will be set to the time of this PC. Is the time of this PC right?";
        var sure = (AskToFix ?? (words => ConfirmBox.Ask(Window.GetWindow(this), "Set the clock of the machine", words, "The PC time is right: set it", "Cancel")))(text);

        if (!sure)
        {
            return;
        }

        var fix = await new FixMachineClockAction(Work, _services.Link, _services.Gate, Clock).RunAsync(User, machine.Id, true);

        if (fix.IsSuccess)
        {
            Done.Text = $"{fix.Value.Message} The machine shows {MachineTest.Stamp(fix.Value.MachineTime)}.";
        }
        else
        {
            Problem.Text = fix.Error!.Message;
        }
    }

    private async Task SwitchLinkAsync()
    {
        if (_machine is not { } machine)
        {
            Problem.Text = AttendanceRules.NoMachine;
            return;
        }

        if (Typed)
        {
            Problem.Text = "Save the machine first.";
            return;
        }

        var on = _list.Links?.FirstOrDefault(one => one.MachineId == machine.Id) is not { LinkOn: true };
        await Finished(await new SetMachineLinkAction(Work, Clock).RunAsync(User, machine.Id, on), on ? "The link is on." : "The link is off.");
    }

    private static string LinkWords(MachineRow? machine, MachineLinkRow? link)
    {
        if (machine is null || link is null || machine.AdapterCode != GetFromMachineAction.LanCodeText)
        {
            return machine is null ? string.Empty : "This machine is read from files.";
        }

        var lines = new List<string>
        {
            link.LinkOn ? $"The link is on: the machine is read every {link.CheckMinutes} minutes while the app is open." : "The link is off. Only the Principal can switch it on.",
            link.LastReadOkAt is { } at ? $"Last good read: {at.ToLocalTime():dd MMM yyyy, HH:mm}. Punches on the machine then: {link.LastRecordCount}." : "Not read yet.",
        };

        if (link.LastError is { } error)
        {
            lines.Add($"The last read did not work: {error}");
        }

        if (link.LastWarning is { } warning)
        {
            lines.Add(warning);
        }

        lines.Add(MachineLinkRules.NotProven);
        return string.Join(" ", lines);
    }

    private async Task SwitchAsync()
    {
        if (_machine is { } machine)
        {
            await Finished(await new SetMachineActiveAction(Work, Clock).RunAsync(User, machine.Id, !machine.IsActive), "Saved.");
        }
    }

    private async Task MatchAsync()
    {
        if (_machine is null || _staff.SelectedItem is not Pick<long> staff)
        {
            Fail(_machine is null ? AttendanceRules.NoMachine : AttendanceRules.NoStaff, _machine is null ? null : _staffField);
            return;
        }

        if (await Finished(await new MatchMachineUserAction(Work, Clock).RunAsync(User, _machine.Id, _userId.Text, staff.Value), "Matched."))
        {
            _userId.Text = string.Empty;
        }
    }

    private async Task UnmatchAsync()
    {
        if (_users.SelectedItem is MachineUserLine line)
        {
            await Finished(await new UnmatchMachineUserAction(Work, Clock).RunAsync(User, line.Row.Id), "The match was removed.");
            return;
        }

        Problem.Text = "Choose the match to remove.";
    }

    private sealed record MachineLine(MachineRow Row)
    {
        public string Name => Row.Name;

        public string Type => Row.AdapterCode == "FILE_ONLY" ? "File import" : Row.AdapterCode;

        public string Address => Row.Details.IpAddress ?? string.Empty;

        public string Port => Row.Details.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

        public string Status => Row.IsActive ? "On" : "Switched off";
    }

    private sealed record MachineUserLine(MachineUserRow Row, string Staff)
    {
        public string MachineUserId => Row.MachineUserId;
    }
}

public sealed class ShiftsTab : SetupTab
{
    private readonly TextBox _name = FormParts.Box();
    private readonly TextBox _start = FormParts.Box(longest: 5);
    private readonly TextBox _end = FormParts.Box(longest: 5);
    private readonly TextBox _grace = FormParts.Box(longest: 3);
    private readonly TextBox _half = FormParts.Box(longest: 4);
    private readonly TextBox _tap = FormParts.Box(longest: 3);
    private readonly List<CheckBox> _off = [];
    private readonly Button _switch = new() { Content = "Switch off", Margin = new Thickness(0, 0, 8, 0) };
    private readonly FieldLabel _nameField;
    private readonly FieldLabel _startField;
    private readonly FieldLabel _endField;
    private readonly FieldLabel _graceField;
    private readonly FieldLabel _halfField;
    private readonly FieldLabel _tapField;
    private readonly FieldLabel _offField;
    private ShiftRow? _shift;
    private IReadOnlyList<ShiftRow> _shifts = [];

    public ShiftsTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
        : base(work, clock, user)
    {
        Columns(
            ("Shift", nameof(ShiftLine.Name), 2), ("Start", nameof(ShiftLine.Start), 0.8), ("End", nameof(ShiftLine.End), 0.8),
            ("Grace", nameof(ShiftLine.Grace), 0.8), ("Half-day limit", nameof(ShiftLine.Half), 1.2), ("Days off", nameof(ShiftLine.Off), 1.8),
            ("Status", nameof(ShiftLine.Status), 1.6));
        Fit([3, 4, 5], 110, 70, 70, 80, 120, 130, 100);

        var week = new WrapPanel();

        foreach (var name in DayNames)
        {
            var tick = FormParts.Tick(name);
            tick.Margin = new Thickness(0, 0, 12, 0);
            _off.Add(tick);
            week.Children.Add(tick);
        }

        _nameField = Field("Name", _name);
        _startField = Field("Start (24-hour, like 08:30)", _start);
        _endField = Field("End (24-hour, like 14:00)", _end);
        _graceField = Field("Grace minutes", _grace);
        _halfField = Field("Half day if worked less than (minutes)", _half);
        _tapField = Field("Ignore a second tap within (minutes)", _tap);
        _offField = Field("Days off", week, optional: true);
        _switch.SetResourceReference(StyleProperty, "SecondButton");
        _switch.Click += async (_, _) =>
        {
            if (!Busy && (!HasUnsavedWork || Ask()))
            {
                await Run(SwitchAsync);
            }
        };
        Form.Children.Add(Buttons(AddButton("New shift", () => { Show(null); return Task.CompletedTask; }, asksFirst: true), _switch, AddButton("Save", SaveAsync, "MainButton")));
        Form.Children.Add(FormParts.Text("A shift marked \"Check these times\" is not used until you save it once. Shifts cannot pass midnight.", "Label"));
        Form.Children.Add(FormParts.Text("Changing the hours changes days that are not finalised yet.", "Label"));
    }

    /// <summary>The seven day boxes, Monday first, for a check.</summary>
    public IReadOnlyList<CheckBox> OffBoxes => _off;

    protected override async Task ReloadAsync()
    {
        var read = await new ReadShiftsAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            ReadFailed(read.Error!.Message);
            return;
        }

        ReadWorked();
        _shifts = read.Value.Shifts;
        Fill(_shifts.Select(shift => new ShiftLine(shift)));
        Show(_shift is null ? null : _shifts.FirstOrDefault(shift => shift.Id == _shift.Id));
    }

    protected override void Chosen(object? row) => Show((row as ShiftLine)?.Row);

    protected override string Snapshot() => string.Join(
        '|', _shift?.Id, _name.Text, _start.Text, _end.Text, _grace.Text, _half.Text, _tap.Text, string.Concat(_off.Select(tick => tick.IsChecked == true ? '1' : '0')));

    protected override FieldLabel? Blame(string message) => message switch
    {
        AttendanceRules.NoName or AttendanceRules.NameUsed => _nameField,
        AttendanceRules.NightShift => _endField,
        AttendanceRules.NoDays or AttendanceRules.AllDaysOff => _offField,
        AttendanceRules.WrongGrace or AttendanceRules.GraceTooLong => _graceField,
        AttendanceRules.WrongHalf or AttendanceRules.HalfTooLong => _halfField,
        AttendanceRules.WrongTap or AttendanceRules.TapTooLong => _tapField,
        _ => null,
    };

    private void Show(ShiftRow? shift)
    {
        _shift = shift;
        var details = shift?.Details;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        _name.Text = details?.Name ?? string.Empty;
        _start.Text = details?.Start.ToString("HH:mm", ci) ?? "08:00";
        _end.Text = details?.End.ToString("HH:mm", ci) ?? "14:00";
        _grace.Text = (details?.GraceMinutes ?? 10).ToString(ci);
        _half.Text = (details?.HalfDayBelowMinutes ?? 240).ToString(ci);
        _tap.Text = (details?.DoubleTapMinutes ?? 2).ToString(ci);
        var off = details?.WeeklyOffDays ?? [7];

        for (var day = 0; day < _off.Count; day++)
        {
            _off[day].IsChecked = off.Contains(day + 1);
        }

        _switch.Content = shift is { IsActive: false } ? "Switch on" : "Switch off";
        _switch.Visibility = shift is null ? Visibility.Collapsed : Visibility.Visible;
        Saved();
    }

    private async Task SaveAsync()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;

        if (!TimeOnly.TryParseExact(_start.Text.Trim(), "H:mm", ci, System.Globalization.DateTimeStyles.None, out var start))
        {
            Fail("Type the start like 08:30.", _startField);
            return;
        }

        if (!TimeOnly.TryParseExact(_end.Text.Trim(), "H:mm", ci, System.Globalization.DateTimeStyles.None, out var end))
        {
            Fail("Type the end like 14:00.", _endField);
            return;
        }

        if (!int.TryParse(_grace.Text, ci, out var grace))
        {
            Fail("Minutes are a whole number.", _graceField);
            return;
        }

        if (!int.TryParse(_half.Text, ci, out var half))
        {
            Fail("Minutes are a whole number.", _halfField);
            return;
        }

        if (!int.TryParse(_tap.Text, ci, out var tap))
        {
            Fail("Minutes are a whole number.", _tapField);
            return;
        }

        var days = Enumerable.Range(1, 7).Where(day => _off[day - 1].IsChecked == true).ToArray();
        var details = new ShiftDetails(_name.Text, start, end, grace, half, tap, days);
        await Finished(await new SaveShiftAction(Work, Clock).RunAsync(User, _shift?.Id, details), "Saved.");
    }

    private async Task SwitchAsync()
    {
        if (_shift is { } shift)
        {
            await Finished(await new SetShiftActiveAction(Work, Clock).RunAsync(User, shift.Id, !shift.IsActive), "Saved.");
        }
    }

    private sealed record ShiftLine(ShiftRow Row)
    {
        public string Name => Row.Name;

        public string Start => Row.Details.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        public string End => Row.Details.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        public int Grace => Row.Details.GraceMinutes;

        public int Half => Row.Details.HalfDayBelowMinutes;

        public string Off => Days(Row.Details.WeeklyOffDays);

        public string Status => !Row.IsConfirmed ? "Check these times" : Row.IsActive ? "In use" : "Switched off";
    }
}

public sealed class StaffShiftsTab : SetupTab
{
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly ComboBox _shift = FormParts.List([]);
    private readonly DatePicker _from = FormParts.Date();
    private readonly FieldLabel _staffField;
    private readonly FieldLabel _shiftField;
    private readonly FieldLabel _fromField;
    private ShiftList _list = new([], [], []);

    public StaffShiftsTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
        : base(work, clock, user)
    {
        Columns(
            wrapLast: true,
            ("Staff member", nameof(StaffShiftLine.Staff), 2), ("Shift now", nameof(StaffShiftLine.Shift), 1.4),
            ("Since", nameof(StaffShiftLine.SinceText), 1.2), ("Next", nameof(StaffShiftLine.NextText), 3));
        Fit([2], 120, 100, 100, 140);

        _staffField = Field("Staff member", _staff);
        _shiftField = Field("Shift", _shift);
        _fromField = Field("From", _from);
        Form.Children.Add(AddButton("Save", SaveAsync, "MainButton"));
        Form.Children.Add(FormParts.Text("Days before this date keep the shift they had. A staff member with no shift is not worked out yet. Later changes are shown under Next. A new change on the same day replaces the old one.", "Label"));
        _from.SelectedDate = clock.Today.ToDateTime(TimeOnly.MinValue);
        Saved();
    }

    protected override async Task ReloadAsync()
    {
        var read = await new ReadShiftsAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            ReadFailed(read.Error!.Message);
            return;
        }

        ReadWorked();
        _list = read.Value;
        var today = Clock.Today;
        Fill(_list.Staff.Where(staff => !staff.HasLeft).Select(staff =>
        {
            var current = _list.StaffShifts.Where(row => row.StaffId == staff.Id && row.FromDate <= today).MaxBy(row => row.FromDate);
            var next = _list.StaffShifts.Where(row => row.StaffId == staff.Id && row.FromDate > today).OrderBy(row => row.FromDate)
                .Select(row => (_list.Shifts.First(shift => shift.Id == row.ShiftId).Name, row.FromDate)).ToList();
            return new StaffShiftLine(
                staff,
                current is null ? "No shift" : _list.Shifts.First(shift => shift.Id == current.ShiftId).Name,
                current?.FromDate,
                next);
        }));
        _staff.ItemsSource = _list.Staff.Where(staff => !staff.HasLeft).Select(staff => new Pick<long>(staff.Id, $"{staff.FullName} ({staff.StaffNo})")).ToList();
        _shift.ItemsSource = _list.Shifts.Where(shift => shift.IsConfirmed && shift.IsActive).Select(shift => new Pick<long>(shift.Id, shift.Name)).ToList();
        _staff.SelectedItem = null;
        _shift.SelectedItem = null;
        Saved();
    }

    protected override void Chosen(object? row)
    {
        if (row is StaffShiftLine line)
        {
            _staff.SelectedItem = ((IEnumerable<Pick<long>>)_staff.ItemsSource).FirstOrDefault(pick => pick.Value == line.Row.Id);
        }
    }

    protected override string Snapshot() =>
        string.Join('|', (_staff.SelectedItem as Pick<long>)?.Value, (_shift.SelectedItem as Pick<long>)?.Value, _from.SelectedDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

    protected override FieldLabel? Blame(string message) => message switch
    {
        AttendanceRules.NoStaff or AttendanceRules.StaffLeft => _staffField,
        AttendanceRules.NoShift or AttendanceRules.NotConfirmed or AttendanceRules.ShiftOff => _shiftField,
        AttendanceRules.NoDay or AttendanceRules.FarDay or AttendanceRules.BeforeJoining => _fromField,
        _ => null,
    };

    private async Task SaveAsync()
    {
        if (_staff.SelectedItem is not Pick<long> staff)
        {
            Fail(AttendanceRules.NoStaff, _staffField);
            return;
        }

        if (_shift.SelectedItem is not Pick<long> shift)
        {
            Fail(_list.Shifts.Any(one => one.IsConfirmed) ? AttendanceRules.NoShift : AttendanceRules.NotConfirmed, _shiftField);
            return;
        }

        await Finished(await new AssignShiftAction(Work, Clock).RunAsync(User, staff.Value, shift.Value, DayOf(_from)), "Saved.");
    }

    private sealed record StaffShiftLine(StaffRow Row, string Shift, DateOnly? Since, IReadOnlyList<(string Shift, DateOnly From)> Next)
    {
        public string Staff => $"{Row.FullName} ({Row.StaffNo})";

        public string SinceText => Since is { } day ? IndianFormat.Date(day) : string.Empty;

        public string NextText => string.Join("; ", Next.Select(next => $"{next.Shift} from {IndianFormat.Date(next.From)}"));
    }
}
