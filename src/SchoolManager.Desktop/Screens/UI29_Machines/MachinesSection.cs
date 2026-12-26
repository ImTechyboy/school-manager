using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI29_Machines;

/// <summary>
/// UI-29 Machines and shifts, a section of Settings (TASK-056): Machines, Shifts, Staff shifts and Leave. "Test
/// connection" is stage 3. The rules are in the actions.
/// </summary>
public sealed class MachinesSection : UserControl, IPageFooter, IUnsavedWork
{
    private readonly SegmentedChoice _choice = new() { Name = "MachineTabs", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly List<UserControl> _tabs;

    public MachinesSection(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        Focusable = false;
        _tabs = [new MachinesTab(work, clock, user), new ShiftsTab(work, clock, user), new StaffShiftsTab(work, clock, user), new LeaveSetupTab(work, clock, user)];

        foreach (var name in new[] { "Machines", "Shifts", "Staff shifts", "Leave" })
        {
            _choice.Items.Add(name);
        }

        _choice.SelectionChanged += (_, _) =>
        {
            if (_choice.SelectedIndex >= 0)
            {
                _body.Content = _tabs[_choice.SelectedIndex];
            }
        };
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

    public bool HasUnsavedWork => (_body.Content as IUnsavedWork)?.HasUnsavedWork == true;

    /// <summary>The four tabs. A check chooses one.</summary>
    public SegmentedChoice Tabs => _choice;

    /// <summary>The tab that is shown.</summary>
    public UserControl? Shown => _body.Content as UserControl;
}

/// <summary>What the three tabs share: a message line, a table, and a form below it.</summary>
public abstract class SetupTab : UserControl, IUnsavedWork
{
    protected SetupTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        Work = work;
        Clock = clock;
        User = user;
        Focusable = false;
        Done = new MessageBar { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
        Problem = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
        Table = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, MaxHeight = 280 };
        Table.SelectionChanged += (_, _) =>
        {
            if (Table.SelectedItem is { } row && !Filling)
            {
                Chosen(row);
            }
        };
        Form = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var page = new StackPanel();
        page.Children.Add(Done);
        page.Children.Add(Problem);
        page.Children.Add(Table);
        page.Children.Add(Form);
        Content = page;
        Loaded += async (_, _) => await ReloadAsync();
    }

    public bool HasUnsavedWork => Busy;

    protected IUnitOfWorkFactory Work { get; }

    protected IClock Clock { get; }

    protected CurrentUser User { get; }

    protected MessageBar Done { get; }

    protected MessageBar Problem { get; }

    protected DataGrid Table { get; }

    protected StackPanel Form { get; }

    protected bool Filling { get; set; }

    protected bool Busy { get; private set; }

    protected bool MayEdit => RolePermissions.For(User.Role, new Permission(Area.MachinesAndShifts, Verb.Edit)) == Grant.Yes;

    protected abstract Task ReloadAsync();

    protected abstract void Chosen(object? row);

    protected static DataGridTextColumn Column(string heading, string property, double share = 1) => new()
    {
        Header = heading,
        Binding = new Binding(property) { Mode = BindingMode.OneWay },
        Width = new DataGridLength(share, DataGridLengthUnitType.Star),
    };

    protected FieldLabel Field(string label, UIElement box, bool optional = false)
    {
        var field = new FieldLabel { Label = label, IsOptional = optional, Content = box, Margin = new Thickness(0, 0, 0, 8) };
        Form.Children.Add(field);
        return field;
    }

    protected Button AddButton(string text, Func<Task> click, string style = "SecondButton")
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.Click += async (_, _) => await Run(click);
        return button;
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
            Problem.Text = result.Error!.Message;
            return false;
        }

        Done.Text = saved;
        await ReloadAsync();
        return true;
    }

    protected static DateOnly? DayOf(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;
}

public sealed class MachinesTab : SetupTab
{
    private readonly TextBox _name = FormParts.Box();
    private readonly TextBox _ip = FormParts.Box(longest: 15);
    private readonly TextBox _port = FormParts.Box(longest: 5);
    private readonly TextBox _userId = FormParts.Box(longest: 20);
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly DataGrid _users = new() { AutoGenerateColumns = false, IsReadOnly = true, MaxHeight = 220, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _off = new() { Content = "Switch off", Margin = new Thickness(0, 0, 8, 0) };
    private MachineList _list = new([], [], [], []);
    private MachineRow? _machine;

    public MachinesTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
        : base(work, clock, user)
    {
        Table.Columns.Add(Column("Machine", nameof(MachineLine.Name), 2));
        Table.Columns.Add(Column("Type", nameof(MachineLine.Type)));
        Table.Columns.Add(Column("IP address", nameof(MachineLine.Address)));
        Table.Columns.Add(Column("Port", nameof(MachineLine.Port)));
        Table.Columns.Add(Column("Status", nameof(MachineLine.Status)));
        _users.Columns.Add(Column("Machine User ID", nameof(MachineUserLine.MachineUserId)));
        _users.Columns.Add(Column("Staff member", nameof(MachineUserLine.Staff), 2));

        Field("Name", _name);
        Field("IP address", _ip, optional: true);
        Field("Port", _port, optional: true);
        _off.SetResourceReference(StyleProperty, "SecondButton");
        _off.Click += async (_, _) => await Run(SwitchAsync);
        Form.Children.Add(FormParts.Row(AddButton("New machine", async () => { Chosen(null!); await Task.CompletedTask; }), _off, AddButton("Save", SaveAsync, "MainButton")));
        Form.Children.Add(FormParts.Text("Files from the machine are always imported in the main app. The address and port are for the direct link in a later stage.", "Label"));
        Form.Children.Add(FormParts.Text("Machine User IDs", "SectionTitle", 4));
        Form.Children.Add(_users);
        Field("Machine User ID", _userId);
        Field("Staff member", _staff);
        Form.Children.Add(FormParts.Row(AddButton("Match", MatchAsync, "MainButton"), AddButton("Remove match", UnmatchAsync)));
    }

    protected override async Task ReloadAsync()
    {
        var read = await new ReadMachinesAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            Problem.Text = read.Error!.Message;
            return;
        }

        _list = read.Value;
        Filling = true;
        Table.ItemsSource = _list.Machines.Select(machine => new MachineLine(machine)).ToList();
        _staff.ItemsSource = _list.Staff.Where(staff => !staff.HasLeft).Select(staff => new Pick<long>(staff.Id, $"{staff.FullName} ({staff.StaffNo})")).ToList();
        Filling = false;
        Show(_machine is null ? null : _list.Machines.FirstOrDefault(machine => machine.Id == _machine.Id));
    }

    protected override void Chosen(object? row) => Show((row as MachineLine)?.Row);

    private void Show(MachineRow? machine)
    {
        _machine = machine;
        _name.Text = machine?.Details.Name ?? string.Empty;
        _ip.Text = machine?.Details.IpAddress ?? string.Empty;
        _port.Text = machine?.Details.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        _off.Content = machine is { IsActive: false } ? "Switch on" : "Switch off";
        _off.Visibility = machine is null ? Visibility.Collapsed : Visibility.Visible;
        _users.ItemsSource = machine is null
            ? null
            : _list.Users.Where(one => one.MachineId == machine.Id).Select(one => new MachineUserLine(
                one, _list.Staff.FirstOrDefault(staff => staff.Id == one.StaffId)?.FullName ?? string.Empty)).ToList();
    }

    private async Task SaveAsync()
    {
        int? port = int.TryParse(_port.Text, out var number) ? number : string.IsNullOrWhiteSpace(_port.Text) ? null : 0;
        var saved = await new SaveMachineAction(Work, Clock).RunAsync(User, _machine?.Id, new MachineDetails(_name.Text, _ip.Text, port));

        await Finished(saved, "Saved.");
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
            Problem.Text = _machine is null ? AttendanceRules.NoMachine : AttendanceRules.NoStaff;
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
            await Finished(await new UnmatchMachineUserAction(Work).RunAsync(User, line.Row.Id), "The match was removed.");
        }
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
    private readonly TextBox _off = FormParts.Box(longest: 20);
    private readonly Button _switch = new() { Content = "Switch off", Margin = new Thickness(0, 0, 8, 0) };
    private ShiftRow? _shift;
    private IReadOnlyList<ShiftRow> _shifts = [];

    public ShiftsTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
        : base(work, clock, user)
    {
        Table.Columns.Add(Column("Shift", nameof(ShiftLine.Name), 2));
        Table.Columns.Add(Column("Start", nameof(ShiftLine.Start)));
        Table.Columns.Add(Column("End", nameof(ShiftLine.End)));
        Table.Columns.Add(Column("Grace", nameof(ShiftLine.Grace)));
        Table.Columns.Add(Column("Half-day limit", nameof(ShiftLine.Half)));
        Table.Columns.Add(Column("Days off", nameof(ShiftLine.Off)));
        Table.Columns.Add(Column("Status", nameof(ShiftLine.Status), 2));

        Field("Name", _name);
        Field("Start (24-hour, like 08:30)", _start);
        Field("End (24-hour, like 14:00)", _end);
        Field("Grace minutes", _grace);
        Field("Half day if worked less than (minutes)", _half);
        Field("Ignore a second tap within (minutes)", _tap);
        Field("Days off (1 is Monday, 7 is Sunday)", _off, optional: true);
        _switch.SetResourceReference(StyleProperty, "SecondButton");
        _switch.Click += async (_, _) => await Run(SwitchAsync);
        Form.Children.Add(FormParts.Row(AddButton("New shift", () => { Show(null); return Task.CompletedTask; }), _switch, AddButton("Save", SaveAsync, "MainButton")));
        Form.Children.Add(FormParts.Text("A shift marked \"Check these times\" is not used until you save it once. Shifts cannot pass midnight.", "Label"));
        Form.Children.Add(FormParts.Text("Changing the hours changes days that are not finalised yet.", "Label"));
    }

    protected override async Task ReloadAsync()
    {
        var read = await new ReadShiftsAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            Problem.Text = read.Error!.Message;
            return;
        }

        _shifts = read.Value.Shifts;
        Filling = true;
        Table.ItemsSource = _shifts.Select(shift => new ShiftLine(shift)).ToList();
        Filling = false;
        Show(_shift is null ? null : _shifts.FirstOrDefault(shift => shift.Id == _shift.Id));
    }

    protected override void Chosen(object? row) => Show((row as ShiftLine)?.Row);

    private void Show(ShiftRow? shift)
    {
        _shift = shift;
        var details = shift?.Details;
        _name.Text = details?.Name ?? string.Empty;
        _start.Text = details?.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "08:00";
        _end.Text = details?.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "14:00";
        _grace.Text = (details?.GraceMinutes ?? 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _half.Text = (details?.HalfDayBelowMinutes ?? 240).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _tap.Text = (details?.DoubleTapMinutes ?? 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _off.Text = details is null ? "7" : string.Join(',', details.WeeklyOffDays);
        _switch.Content = shift is { IsActive: false } ? "Switch on" : "Switch off";
        _switch.Visibility = shift is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task SaveAsync()
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;

        if (!TimeOnly.TryParseExact(_start.Text.Trim(), "H:mm", ci, System.Globalization.DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(_end.Text.Trim(), "H:mm", ci, System.Globalization.DateTimeStyles.None, out var end))
        {
            Problem.Text = "Type the times like 08:30 or 14:00.";
            return;
        }

        var days = _off.Text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);

        if (!int.TryParse(_grace.Text, ci, out var grace) || !int.TryParse(_half.Text, ci, out var half)
            || !int.TryParse(_tap.Text, ci, out var tap) || days.Any(day => !int.TryParse(day, ci, out _)))
        {
            Problem.Text = "Minutes and days are whole numbers.";
            return;
        }

        var details = new ShiftDetails(_name.Text, start, end, grace, half, tap, [.. days.Select(day => int.Parse(day, ci))]);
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

        public string Off => string.Join(',', Row.Details.WeeklyOffDays);

        public string Status => !Row.IsConfirmed ? "Check these times" : Row.IsActive ? "In use" : "Switched off";
    }
}

public sealed class StaffShiftsTab : SetupTab
{
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly ComboBox _shift = FormParts.List([]);
    private readonly DatePicker _from = FormParts.Date();
    private ShiftList _list = new([], [], []);

    public StaffShiftsTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
        : base(work, clock, user)
    {
        Table.Columns.Add(Column("Staff member", nameof(StaffShiftLine.Staff), 2));
        Table.Columns.Add(Column("Shift now", nameof(StaffShiftLine.Shift), 2));
        Table.Columns.Add(Column("Since", nameof(StaffShiftLine.SinceText)));

        Field("Staff member", _staff);
        Field("Shift", _shift);
        Field("From", _from);
        Form.Children.Add(AddButton("Save", SaveAsync, "MainButton"));
        Form.Children.Add(FormParts.Text("Days before this date keep the shift they had. A staff member with no shift is not worked out yet.", "Label"));
        _from.SelectedDate = clock.Today.ToDateTime(TimeOnly.MinValue);
    }

    protected override async Task ReloadAsync()
    {
        var read = await new ReadShiftsAction(Work).RunAsync(User);

        if (!read.IsSuccess)
        {
            Problem.Text = read.Error!.Message;
            return;
        }

        _list = read.Value;
        var today = Clock.Today;
        Filling = true;
        Table.ItemsSource = _list.Staff.Where(staff => !staff.HasLeft).Select(staff =>
        {
            var current = _list.StaffShifts.Where(row => row.StaffId == staff.Id && row.FromDate <= today).MaxBy(row => row.FromDate);
            return new StaffShiftLine(
                staff, current is null ? "No shift" : _list.Shifts.First(shift => shift.Id == current.ShiftId).Name, current?.FromDate);
        }).ToList();
        _staff.ItemsSource = _list.Staff.Where(staff => !staff.HasLeft).Select(staff => new Pick<long>(staff.Id, $"{staff.FullName} ({staff.StaffNo})")).ToList();
        _shift.ItemsSource = _list.Shifts.Where(shift => shift.IsConfirmed && shift.IsActive).Select(shift => new Pick<long>(shift.Id, shift.Name)).ToList();
        Filling = false;
    }

    protected override void Chosen(object? row)
    {
        if (row is StaffShiftLine line)
        {
            _staff.SelectedItem = ((IEnumerable<Pick<long>>)_staff.ItemsSource).FirstOrDefault(pick => pick.Value == line.Row.Id);
        }
    }

    private async Task SaveAsync()
    {
        if (_staff.SelectedItem is not Pick<long> staff)
        {
            Problem.Text = AttendanceRules.NoStaff;
            return;
        }

        if (_shift.SelectedItem is not Pick<long> shift)
        {
            Problem.Text = _list.Shifts.Any(one => one.IsConfirmed) ? AttendanceRules.NoShift : AttendanceRules.NotConfirmed;
            return;
        }

        await Finished(await new AssignShiftAction(Work, Clock).RunAsync(User, staff.Value, shift.Value, DayOf(_from)), "Saved.");
    }

    private sealed record StaffShiftLine(StaffRow Row, string Shift, DateOnly? Since)
    {
        public string Staff => $"{Row.FullName} ({Row.StaffNo})";

        public string SinceText => Since?.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
