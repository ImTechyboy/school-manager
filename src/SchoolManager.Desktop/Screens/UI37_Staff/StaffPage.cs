using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI38_SalarySetup;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>One line of the table.</summary>
public sealed record StaffLine(StaffRow Row)
{
    public string StaffNo => Row.StaffNo;

    public string Name => Row.FullName;

    public string Job => Row.Details.Designation;

    public string Phone => Row.Details.Phone ?? string.Empty;

    public string Login => Row.Username ?? string.Empty;

    public string Status => Row.HasLeft ? "Left" : "Working";

    public StatusKind Kind => Row.HasLeft ? StatusKind.Neutral : StatusKind.Success;
}

/// <summary>
/// UI-37 Staff: the list and the Details tab (TASK-052). The salary, attendance, leave, advance and
/// payslip tabs come with later tickets. Bank and tax boxes are not even built for a role that may not
/// see them (ARCHITECTURE.md section 8). The rules are in the actions.
/// </summary>
public sealed class StaffPage : UserControl, IPageFooter, IUnsavedWork, IFitsNarrow
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<StaffLine> _rows = new PagedRows<StaffLine>([])
        .SortBy(nameof(StaffLine.StaffNo), line => line.StaffNo)
        .SortBy(nameof(StaffLine.Name), line => line.Name)
        .SortBy(nameof(StaffLine.Job), line => line.Job)
        .SortBy(nameof(StaffLine.Phone), line => line.Phone)
        .SortBy(nameof(StaffLine.Login), line => line.Login)
        .SortBy(nameof(StaffLine.Status), line => line.Status);

    private readonly ListPage _list = new() { EmptyText = "No staff yet", LoadingText = "Loading staff..." };
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _pageProblem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    // Four tabs of 100 pixels each are wider than the usual drawer, so this one is wider (TASK-074).
    private readonly Drawer _side = new() { Width = 480 };
    private readonly Button _add = new() { Content = "Add staff", IsEnabled = false };

    private readonly TextBox _name = FormParts.Box();
    private readonly TextBox _hindi = FormParts.Box();
    private readonly TextBox _job = FormParts.Box();
    private readonly TextBox _phone = FormParts.Box(longest: 20);
    private readonly TextBox _address = FormParts.Box(longest: 200);
    private readonly DatePicker _born = FormParts.Date();
    private readonly DatePicker _joined = FormParts.Date();
    private readonly ComboBox _login = FormParts.List([]);
    private readonly TextBox _bankName = FormParts.Box();
    private readonly TextBox _account = FormParts.Box(longest: 30);
    private readonly TextBox _ifsc = FormParts.Box(longest: 15);
    private readonly TextBox _pan = FormParts.Box(longest: 12);
    private readonly TextBox _uan = FormParts.Box(longest: 15);
    private readonly TextBox _esi = FormParts.Box(longest: 20);
    private readonly DatePicker _leftOn = FormParts.Date();
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly CheckBox _switchOff = FormParts.Tick("Switch off their login");
    private readonly TextBlock _loginNote = FormParts.Text("This person may have a login that only the principal can switch off.", "Body", 8);
    private readonly DatePicker _backOn = FormParts.Date();

    private readonly StackPanel _details = new();
    private readonly StackPanel _bankPart = new();
    private readonly StackPanel _leavePart = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _backPart = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private readonly LeaveTab _leaveTab;
    private readonly PayslipsTab? _payslipsTab;
    private readonly SalaryTab _salaryTab;
    private readonly AdvancesTab _advancesTab;
    private readonly SalarySetupView? _setup;
    private readonly SegmentedChoice _payroll = new() { Name = "PayrollTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
    private Grid _staffView = new();
    private bool _setupLoaded;
    private bool _onParts;
    private readonly SegmentedChoice _tabs = new() { Name = "StaffTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
    private bool _saveShown;
    private readonly Dictionary<string, FieldLabel> _fields = [];
    private readonly Button _save = new() { Content = "Save" };
    private readonly Button _leave = new() { Content = "Mark as left", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _rejoin = new() { Content = "Rejoin", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _confirm = new() { Content = "Mark as left" };
    private readonly Button _confirmBack = new() { Content = "Rejoin" };
    private readonly Button _cancel = new() { Content = "Cancel", Margin = new Thickness(0, 0, 8, 0) };

    private StaffList _staff = new([], [], false, false);
    private StaffRow? _editing;
    private long? _openedLogin;
    private string _bankReadProblem = string.Empty;
    private string? _asOpened;
    private bool _filling;
    private bool _busy;
    private Window? _window;

    public StaffPage(IUnitOfWorkFactory work, IClock clock, CurrentUser user, IPayrollStore? payroll = null)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        Ask = (heading, message, act, keep) => ConfirmBox.Ask(Window.GetWindow(this), heading, message, act, keep);
        _add.SetResourceReference(StyleProperty, "MainButton");
        _save.SetResourceReference(StyleProperty, "MainButton");
        _confirm.SetResourceReference(StyleProperty, "MainButton");
        _confirmBack.SetResourceReference(StyleProperty, "MainButton");
        _leave.SetResourceReference(StyleProperty, "SecondButton");
        _rejoin.SetResourceReference(StyleProperty, "SecondButton");
        _cancel.SetResourceReference(StyleProperty, "SecondButton");
        _leaveTab = new LeaveTab(work, clock, user) { Visibility = Visibility.Collapsed };
        _leaveTab.Changed += (_, _) => Typed();
        _payslipsTab = payroll is null ? null : new PayslipsTab(payroll, user) { Visibility = Visibility.Collapsed };
        _salaryTab = new SalaryTab(work, clock, user) { Visibility = Visibility.Collapsed };
        _salaryTab.Changed += (_, _) => Typed();
        _advancesTab = new AdvancesTab(work, clock, user) { Visibility = Visibility.Collapsed };
        _advancesTab.Changed += (_, _) => Typed();
        _setup = _salaryTab.MayView ? new SalarySetupView(work, clock, user) { Visibility = Visibility.Collapsed } : null;
        _name.Name = "StaffName";
        _add.Name = "AddStaff";

        BuildForm();
        BuildPage();

        _add.Click += (_, _) => Open(null);
        _save.Click += async (_, _) => await SaveAsync();
        _leave.Click += (_, _) => ShowPart(_leavePart);
        _rejoin.Click += (_, _) => ShowPart(_backPart);
        _cancel.Click += (_, _) => ShowPart(_details);
        _confirm.Click += async (_, _) => await LeaveAsync();
        _confirmBack.Click += async (_, _) => await RejoinAsync();
        _list.RetryClicked += async (_, _) => await LoadAsync();
        _side.Closed += (_, _) => _add.IsEnabled = _list.State is ListState.Rows or ListState.Empty;

        foreach (var box in new[] { _name, _hindi, _job, _phone, _address, _bankName, _account, _ifsc, _pan, _uan, _esi })
        {
            box.TextChanged += (_, _) => Typed();
        }

        foreach (var day in new[] { _born, _joined })
        {
            day.SelectedDateChanged += (_, _) => Typed();
        }

        _login.SelectionChanged += (_, _) => Typed();
        _name.LostKeyboardFocus += (_, _) => Missing(_name, "name", StaffRules.NoName);
        _job.LostKeyboardFocus += (_, _) => Missing(_job, "job", StaffRules.NoDesignation);
        PageRoom.Fill(this);
        Loaded += async (_, _) =>
        {
            _window = Window.GetWindow(this);
            await LoadAsync();
        };
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>Asks before something that is hard to undo. Replaced only by checks.</summary>
    public Func<string, string, string, string, bool> Ask { get; set; }

    // The parts a check needs to reach, as this page is made in code and has no names to find them by.
    public Drawer Side => _side;

    public ListTable? StaffTable => _list.Table as ListTable;

    public ListPage List => _list;

    public MessageBar PageProblem => _pageProblem;

    public MessageBar Problem => _problem;

    public TextBox NameBox => _name;

    public TextBox PhoneBox => _phone;

    public TextBox JobBox => _job;

    public ComboBox LoginBox => _login;

    public Button SaveButton => _save;

    public Button LeaveButton => _leave;

    public Button ConfirmLeaveButton => _confirm;

    public Button RejoinButton => _rejoin;

    public IReadOnlyDictionary<string, FieldLabel> Fields => _fields;

    public Button? MainButton => _onParts ? null : _add;

    public Button? NewButton => _onParts ? null : _add;

    public bool HasUnsavedWork => _busy || ((IUnsavedWork)_side).HasUnsavedWork || _setup is { HasUnsavedWork: true };

    private DateOnly Today => _clock.Today;

    private void BuildPage()
    {
        _list.Table = Table();
        _list.Source = _rows;

        _buttons.Children.Add(_leave);
        _buttons.Children.Add(_rejoin);
        _buttons.Children.Add(_save);
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        both.Children.Add(_cancel);
        both.Children.Add(_confirm);
        both.Children.Add(_confirmBack);
        var buttons = new Grid();
        buttons.Children.Add(_buttons);
        buttons.Children.Add(both);
        both.Visibility = Visibility.Collapsed;
        _side.Buttons = buttons;
        _shownButtons = both;

        var form = new StackPanel();

        _tabs.Items.Add("Details");
        _tabs.Items.Add("Leave");

        // The Salary tab is for the roles that may see salaries. It is after Leave so that the tabs that are there keep their places.
        if (_salaryTab.MayView)
        {
            _tabs.Items.Add("Salary");
            _tabs.Items.Add("Advances");
        }

        if (_payslipsTab is { MayView: true })
        {
            _tabs.Items.Add("Payslips");
        }

        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, _) => ShowTabs();
        form.Children.Add(_tabs);
        form.Children.Add(_problem);
        form.Children.Add(_details);
        form.Children.Add(_leavePart);
        form.Children.Add(_backPart);
        form.Children.Add(_leaveTab);
        form.Children.Add(_salaryTab);
        form.Children.Add(_advancesTab);

        if (_payslipsTab is not null)
        {
            form.Children.Add(_payslipsTab);
        }

        _side.Content = form;

        var top = new DockPanel();
        DockPanel.SetDock(_done, Dock.Top);
        DockPanel.SetDock(_pageProblem, Dock.Top);
        top.Children.Add(_done);
        top.Children.Add(_pageProblem);
        top.Children.Add(_list);
        var grid = new Grid();
        grid.Children.Add(top);
        grid.Children.Add(_side);
        _staffView = grid;

        // UI-38 Salary setup is the second part of this page, for the roles that may see salaries.
        if (_setup is null)
        {
            Content = grid;
            return;
        }

        _payroll.Items.Add("Staff");
        _payroll.Items.Add("Salary parts");
        _payroll.SelectedIndex = 0;
        _payroll.Visibility = Visibility.Visible;
        _payroll.SelectionChanged += async (_, _) => await ShowPayrollAsync();
        var shell = new DockPanel();
        DockPanel.SetDock(_payroll, Dock.Top);
        shell.Children.Add(_payroll);
        shell.Children.Add(_staffView);
        shell.Children.Add(_setup);
        Content = shell;
    }

    private StackPanel? _shownButtons;

    private void BuildForm()
    {
        Field(_details, "name", "Name", _name);
        Field(_details, "hindi", "Name in Hindi", _hindi, optional: true);
        Field(_details, "job", "Job", _job);
        Field(_details, "phone", "Phone", _phone, optional: true);
        Field(_details, "address", "Address", _address, optional: true);
        Field(_details, "born", "Date of birth", _born, optional: true);
        Field(_details, "joined", "Joined on", _joined);
        Field(_details, "login", "Login", _login, optional: true);
        _details.Children.Add(_bankPart);

        Field(_bankPart, "bankName", "Bank", _bankName, optional: true);
        Field(_bankPart, "account", "Account number", _account, optional: true);
        Field(_bankPart, "ifsc", "IFSC code", _ifsc, optional: true);
        Field(_bankPart, "pan", "PAN", _pan, optional: true);
        Field(_bankPart, "uan", "UAN", _uan, optional: true);
        Field(_bankPart, "esi", "ESI number", _esi, optional: true);

        _leavePart.Children.Add(FormParts.Text(
            "The staff member stays in the records. Their salary and attendance are kept.", below: 12));
        Field(_leavePart, "leftOn", "Day they left", _leftOn);
        Field(_leavePart, "reason", "Reason", _reason, optional: true);
        _leavePart.Children.Add(_switchOff);
        _leavePart.Children.Add(_loginNote);

        _backPart.Children.Add(FormParts.Text(
            "They keep their staff number and old records. A login that was switched off stays off until it is switched on in Settings.",
            below: 12));
        Field(_backPart, "backOn", "Day they rejoin", _backOn);
    }

    private void Field(Panel into, string key, string label, UIElement box, bool optional = false)
    {
        var field = new FieldLabel { Label = label, IsOptional = optional, Content = box, Margin = new Thickness(0, 0, 0, 8) };
        _fields[key] = field;
        into.Children.Add(field);
    }

    private async Task LoadAsync()
    {
        _list.State = ListState.Loading;
        var read = await new ReadStaffAction(_work).RunAsync(_user);

        if (!read.IsSuccess)
        {
            _add.IsEnabled = false;
            _list.State = ListState.Error;
            return;
        }

        _staff = read.Value;
        _rows.Replace(read.Value.Staff.Select(row => new StaffLine(row)));
        _list.State = _rows.Count == 0 ? ListState.Empty : ListState.Rows;
        _add.IsEnabled = !_side.IsOpen && RolePermissions.For(_user.Role, AddStaffAction.Permission) == Grant.Yes;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void Open(StaffRow? row)
    {
        if (_busy || (_side.IsOpen && !_side.RequestClose()))
        {
            return;
        }

        _done.Text = _pageProblem.Text = string.Empty;
        var bank = row is null ? null : await ReadBankAsync(row.Id);

        // Without the numbers the boxes would be empty, and a save would erase them (BUG-249).
        if (row is not null && _staff.SeesBank && bank is null)
        {
            _pageProblem.Text = _bankReadProblem;
            return;
        }

        _filling = true;
        _editing = row;
        _problem.Text = string.Empty;
        ClearErrors();
        _openedLogin = row?.UserId;
        var mayEdit = RolePermissions.For(_user.Role, row is null ? AddStaffAction.Permission : EditStaffAction.Permission) == Grant.Yes;

        _name.Text = row?.Details.FullName ?? string.Empty;
        _hindi.Text = row?.Details.NameHindi ?? string.Empty;
        _job.Text = row?.Details.Designation ?? string.Empty;
        _phone.Text = row?.Details.Phone ?? string.Empty;
        _address.Text = row?.Details.Address ?? string.Empty;
        _born.SelectedDate = row?.Details.DateOfBirth?.ToDateTime(TimeOnly.MinValue);
        _joined.SelectedDate = (row?.Details.JoinedOn ?? Today).ToDateTime(TimeOnly.MinValue);

        // A login that is already linked stays offered, also if the person may not give it to somebody else.
        var logins = new List<Pick<long?>> { new(null, "No login") };
        logins.AddRange(_staff.Logins
            .Where(login => login.StaffId is null || login.StaffId == row?.Id)
            .Select(login => new Pick<long?>(login.UserId, $"{login.DisplayName} ({login.Username})")));
        _login.ItemsSource = logins;
        _login.SelectedItem = logins.FirstOrDefault(pick => pick.Value == row?.UserId) ?? logins[0];

        _bankPart.Visibility = _staff.SeesBank ? Visibility.Visible : Visibility.Collapsed;
        var mayEditBank = _staff.MayEditBank;
        _bankName.Text = bank?.BankName ?? string.Empty;
        _account.Text = bank?.BankAccount ?? string.Empty;
        _ifsc.Text = bank?.BankIfsc ?? string.Empty;
        _pan.Text = bank?.Pan ?? string.Empty;
        _uan.Text = bank?.Uan ?? string.Empty;
        _esi.Text = bank?.EsiNo ?? string.Empty;

        foreach (var box in new[] { _bankName, _account, _ifsc, _pan, _uan, _esi })
        {
            box.IsEnabled = mayEditBank;
        }

        foreach (var box in new Control[] { _name, _hindi, _job, _phone, _address, _born, _joined, _login })
        {
            box.IsEnabled = mayEdit && row?.HasLeft != true;
        }

        // Someone who left keeps their bank boxes, so the final salary can be right.
        _saveShown = mayEdit && (row?.HasLeft != true || mayEditBank);
        _save.Visibility = Shown(_saveShown);
        _leave.Visibility = Shown(mayEdit && row is { HasLeft: false });
        _rejoin.Visibility = Shown(mayEdit && row is { HasLeft: true });
        _leftOn.SelectedDate = Today.ToDateTime(TimeOnly.MinValue);
        _backOn.SelectedDate = Today.ToDateTime(TimeOnly.MinValue);
        _reason.Text = string.Empty;
        _switchOff.Visibility = Shown(row is { LoginActive: true });
        _switchOff.IsChecked = true;
        _loginNote.Visibility = Shown(row is { UserId: null } && _user.Role != Role.Principal);
        _side.Title = row is null ? "Add staff" : $"{row.FullName} ({row.StaffNo})";
        _tabs.SelectedIndex = 0;
        ShowPart(_details);

        if (row is not null)
        {
            var mayChange = RolePermissions.For(_user.Role, AddLeaveAction.Permission) == Grant.Yes;
            await _leaveTab.ShowAsync(row.Id, mayChange && !row.HasLeft, mayChange);
            if (_salaryTab.MayView)
            {
                await _salaryTab.ShowAsync(row.Id, !row.HasLeft);
                await _advancesTab.ShowAsync(row.Id);
            }

            if (_payslipsTab is { MayView: true })
            {
                await _payslipsTab.ShowAsync(row.Id);
            }
        }

        _asOpened = Snapshot();
        _filling = false;
        _side.HasChanges = false;
        _add.IsEnabled = false;
        _side.IsOpen = true;
    }

    // Staff and Salary parts (UI-38) are two parts of this page. Nothing is left behind in the drawer.
    private async Task ShowPayrollAsync()
    {
        var toParts = _payroll.SelectedIndex == 1;

        if (toParts && _side.IsOpen && !_side.RequestClose())
        {
            _payroll.SelectedIndex = 0;
            return;
        }

        _onParts = toParts;
        _staffView.Visibility = Shown(!toParts);
        _setup!.Visibility = Shown(toParts);
        MainButtonChanged?.Invoke(this, EventArgs.Empty);

        if (toParts && !_setupLoaded)
        {
            _setupLoaded = true;
            await _setup.LoadAsync();
        }
    }

    private async Task<StaffBank?> ReadBankAsync(long id)
    {
        if (!_staff.SeesBank)
        {
            return null;
        }

        var profile = await new ReadStaffProfileAction(_work).RunAsync(_user, id);
        _bankReadProblem = profile.IsSuccess ? string.Empty : profile.Error!.Message;
        return profile.IsSuccess ? profile.Value.Bank : null;
    }

    private void ShowPart(StackPanel part)
    {
        _tabs.Visibility = Shown(part == _details && _editing is not null && (_leaveTab.MayView || _salaryTab.MayView));
        _details.Visibility = Shown(part == _details);
        _leavePart.Visibility = Shown(part == _leavePart);
        _backPart.Visibility = Shown(part == _backPart);
        _buttons.Visibility = Shown(part == _details);
        _shownButtons!.Visibility = Shown(part != _details);
        _confirm.Visibility = Shown(part == _leavePart);
        _confirmBack.Visibility = Shown(part == _backPart);
        ShowTabs();
        ClearErrors();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            if (_side.IsOpen && !_busy)
            {
                (part == _details ? _name : part == _leavePart ? (FrameworkElement)_leftOn : _backOn).Focus();
            }
        });
    }

    // The Details tab holds the form, the Leave tab the leave of this staff member (UI-37, DEC-114).
    private void ShowTabs()
    {
        var shown = _tabs.Visibility == Visibility.Visible && _tabs.SelectedIndex >= 0 ? _tabs.Items[_tabs.SelectedIndex] as string : null;
        var onLeave = shown == "Leave";
        var onSalary = shown == "Salary";
        var onAdvances = shown == "Advances";
        var onPayslips = shown == "Payslips";
        _leaveTab.Visibility = Shown(onLeave);
        _salaryTab.Visibility = Shown(onSalary);
        _advancesTab.Visibility = Shown(onAdvances);

        if (_payslipsTab is not null)
        {
            _payslipsTab.Visibility = Shown(onPayslips);
        }

        _save.Visibility = Shown(_saveShown && !onLeave && !onSalary && !onAdvances && !onPayslips);

        if (_tabs.Visibility == Visibility.Visible)
        {
            _details.Visibility = Shown(!onLeave && !onSalary && !onAdvances && !onPayslips);
        }
    }

    /// <summary>The list and the Salary parts fit a window down to 540 (Issue 253). The drawer of one person still scrolls sideways.</summary>
    public bool FitsNarrow => !Side.IsOpen;

    /// <summary>The Details and Leave tabs of the drawer, for a check.</summary>
    public SegmentedChoice Tabs => _tabs;

    /// <summary>The Salary tab and Salary parts (UI-38), for a check.</summary>
    public SalaryTab SalaryTab => _salaryTab;

    /// <summary>The Advances tab (UI-37), for a check.</summary>
    public AdvancesTab AdvancesTab => _advancesTab;

    public SalarySetupView? SalarySetup => _setup;

    public SegmentedChoice PayrollTabs => _payroll;

    private string Snapshot() => string.Join(
        '|',
        _name.Text, _hindi.Text, _job.Text, _phone.Text, _address.Text, _born.SelectedDate, _joined.SelectedDate,
        (_login.SelectedItem as Pick<long?>)?.Value, _bankName.Text, _account.Text, _ifsc.Text, _pan.Text, _uan.Text, _esi.Text,
        _leaveTab.Snapshot);

    private void Typed()
    {
        if (!_filling)
        {
            _side.HasChanges = Snapshot() != _asOpened || _salaryTab.HasChanges || _advancesTab.HasChanges;
        }
    }

    private void Missing(TextBox box, string key, string message)
    {
        if (_side.IsOpen && !_filling && _details.IsVisible)
        {
            _fields[key].Error = string.IsNullOrWhiteSpace(box.Text) ? message : string.Empty;
        }
    }

    private static DateOnly? DayOf(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private StaffDetails ReadDetails() => new(
        _name.Text, _hindi.Text, _job.Text, _phone.Text, _address.Text, DayOf(_born), DayOf(_joined));

    private StaffBank ReadBank() => new(_bankName.Text, _account.Text, _ifsc.Text, _pan.Text, _uan.Text, _esi.Text);

    private async Task SaveAsync()
    {
        ClearErrors();
        var typed = ReadDetails();
        var bank = _staff.MayEditBank ? ReadBank() : null;
        var login = (_login.SelectedItem as Pick<long?>)?.Value;

        // Only a changed login is sent. A login this user may not see is not shown, so it must not be dropped.
        var loginSet = login == _openedLogin ? null : new LoginSet(login);

        await WorkAsync(async () =>
        {
            Result saved = _editing is { } row
                ? await new EditStaffAction(_work, _clock).RunAsync(_user, row.Id, row.Version, typed, bank, loginSet)
                : await new AddStaffAction(_work, _clock).RunAsync(_user, typed, bank, loginSet);

            if (!Refused(saved))
            {
                await FinishAsync("Saved.");
            }
        });
    }

    private async Task LeaveAsync()
    {
        if (_editing is not { } row)
        {
            return;
        }

        if (!MayDropChanges())
        {
            return;
        }

        ClearErrors();
        var heading = row.LoginActive && _switchOff.IsChecked == true
            ? $"Mark {row.FullName} as left and switch off their login?"
            : $"Mark {row.FullName} as left?";

        if (!Ask(heading, "The staff member and their records are kept.", "Mark as left", "Keep working"))
        {
            return;
        }

        await WorkAsync(async () =>
        {
            var left = await new MarkStaffLeftAction(_work, _clock).RunAsync(
                _user, row.Id, row.Version, DayOf(_leftOn), _reason.Text, row.LoginActive && _switchOff.IsChecked == true);

            if (!Refused(left))
            {
                await FinishAsync($"{row.FullName} is marked as left.");
            }
        });
    }

    private async Task RejoinAsync()
    {
        if (_editing is not { } row || !MayDropChanges())
        {
            return;
        }

        ClearErrors();

        await WorkAsync(async () =>
        {
            var back = await new RejoinStaffAction(_work, _clock).RunAsync(_user, row.Id, row.Version, DayOf(_backOn));

            if (!Refused(back))
            {
                await FinishAsync($"{row.FullName} is back.");
            }
        });
    }

    // Leaving and rejoining end the edit, so what was typed and not saved is asked about first (BUG-253).
    private bool MayDropChanges() => !_side.HasChanges || _side.AskToLeave(_window);

    // The boxes are off while the app works (DEC-52), and the keyboard comes back afterwards (DEC-48).
    private async Task WorkAsync(Func<Task> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        var parts = new FrameworkElement[] { _details, _leavePart, _backPart };
        var holder = new Control[] { _name, _hindi, _job, _phone, _address, _born, _joined, _login, _leftOn, _reason, _backOn }
            .FirstOrDefault(KeyboardPlace.IsOn);
        var pressed = new[] { _save, _confirm, _confirmBack }.FirstOrDefault(KeyboardPlace.IsOn);

        foreach (var part in parts)
        {
            part.IsEnabled = false;
        }

        try
        {
            await work();

            if (_problem.Text == StaffRules.SomeoneElse)
            {
                await LoadAsync();
            }
        }
        finally
        {
            _busy = false;

            foreach (var part in parts)
            {
                part.IsEnabled = true;
            }

            if (_side.IsOpen)
            {
                // The first box with a problem, else where the keyboard was, else the first box of what is shown.
                if (FirstWrongBox() is { } wrong)
                {
                    wrong.Focus();
                }
                else if (holder is not null || pressed is not null)
                {
                    KeyboardPlace.Return((FrameworkElement)(holder ?? (Control?)pressed)!, holder ?? FirstBoxOfShownPart());
                }
            }
        }
    }

    private FrameworkElement? FirstWrongBox() =>
        _fields.Values.FirstOrDefault(field => field.IsVisible && field.ShownError.Length > 0)?.Content as FrameworkElement;

    private FrameworkElement FirstBoxOfShownPart() =>
        _leavePart.IsVisible ? _leftOn : _backPart.IsVisible ? _backOn : _name;

    private async Task FinishAsync(string message)
    {
        await LoadAsync();
        _side.IsOpen = false;
        _done.Text = message;
    }

    private bool Refused(Result result)
    {
        if (result.IsSuccess)
        {
            return false;
        }

        var message = result.Error!.Message;
        var field = FieldFor(message);

        if (field is null)
        {
            _problem.Text = message;
            _problem.BringIntoView();
        }
        else
        {
            // The cursor goes there once the boxes are on again.
            field.Error = message;
        }

        return true;
    }

    private FieldLabel? FieldFor(string message)
    {
        var key = message switch
        {
            StaffRules.NoName or StaffRules.WrongLetters => "name",
            StaffRules.NoDesignation => "job",
            StaffRules.WrongPhone => "phone",
            StaffRules.NoJoinDate => _backPart.IsVisible ? "backOn" : "joined",
            StaffRules.FutureBirthDate or StaffRules.BornAfterJoining => "born",
            StaffRules.WrongAccount => "account",
            StaffRules.WrongIfsc => "ifsc",
            StaffRules.WrongPan => "pan",
            StaffRules.WrongUan => "uan",
            StaffRules.WrongEsi => "esi",
            StaffRules.NoLeaveDate or StaffRules.FutureLeaveDate or StaffRules.LeftBeforeJoining => "leftOn",
            StaffRules.BackBeforeLeaving => "backOn",
            StaffRules.LoginUsed or StaffRules.LeftCannotLink => "login",
            _ => null,
        };

        return key is null ? null : _fields[key];
    }

    private void ClearErrors()
    {
        _problem.Text = string.Empty;

        foreach (var field in _fields.Values)
        {
            field.Error = string.Empty;
        }
    }

    private ListTable Table()
    {
        var table = new ListTable { Source = _rows };
        var job = Column("Job", nameof(StaffLine.Job), 2, 90);
        var phone = Column("Phone", nameof(StaffLine.Phone), 2, 100);
        var login = Column("Login", nameof(StaffLine.Login), 2, 90);
        table.Columns.Add(Column("Number", nameof(StaffLine.StaffNo), 1, 75));
        table.Columns.Add(Column("Name", nameof(StaffLine.Name), 3, 120));
        table.Columns.Add(job);
        table.Columns.Add(phone);
        table.Columns.Add(login);

        // In a window of half a screen Login goes first, then Phone, then Job (DEC-155). Number, Name and Status stay.
        table.Spare.Add(login);
        table.Spare.Add(phone);
        table.Spare.Add(job);

        var pill = new FrameworkElementFactory(typeof(StatusPill));
        pill.SetBinding(ContentProperty, new Binding(nameof(StaffLine.Status)));
        pill.SetBinding(StatusPill.KindProperty, new Binding(nameof(StaffLine.Kind)));
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Status",
            SortMemberPath = nameof(StaffLine.Status),
            CanUserSort = true,
            HeaderStyle = Look("ColumnHeading"),
            CellTemplate = new DataTemplate { VisualTree = pill },
            Width = new DataGridLength(120),
        });
        table.RowOpened += (_, row) => Open(((StaffLine)row).Row);
        return table;
    }

    private static DataGridTextColumn Column(string heading, string property, int share, double least) => new()
    {
        MinWidth = least,
        Header = heading,
        Binding = new Binding(property) { Mode = BindingMode.OneWay },
        SortMemberPath = property,
        ElementStyle = Look("CellText"),
        HeaderStyle = Look("ColumnHeading"),
        Width = new DataGridLength(share, DataGridLengthUnitType.Star),
    };

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
