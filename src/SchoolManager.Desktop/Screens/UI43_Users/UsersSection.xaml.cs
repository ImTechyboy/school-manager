using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI43_Users;

/// <summary>One line of the table.</summary>
public sealed record UserLine(UserRow Row)
{
    public string Name => Row.DisplayName;

    public string Username => Row.Username;

    public string Role => UserRules.NameOf(Row.Role);

    public string Staff => Row.StaffName ?? string.Empty;

    public string Status => Row.IsActive ? "Active" : "Switched off";

    public StatusKind Kind => Row.IsActive ? StatusKind.Success : StatusKind.Neutral;
}

/// <summary>A line of a drop-down list.</summary>
public sealed record Pick<T>(T Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>UI-43: the list of users, and a drawer to add or change one. The rules are in the actions.</summary>
public partial class UsersSection : UserControl, IUnsavedWork
{
    private const double SmallestHeight = 300;
    private const double RoomBelow = 16;

    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<UserLine> _rows = new PagedRows<UserLine>([])
        .SortBy(nameof(UserLine.Name), line => line.Name)
        .SortBy(nameof(UserLine.Username), line => line.Username)
        .SortBy(nameof(UserLine.Role), line => line.Role)
        .SortBy(nameof(UserLine.Staff), line => line.Staff)
        .SortBy(nameof(UserLine.Status), line => line.Status);

    private IReadOnlyList<StaffChoice> _staff = [];
    private UserRow? _editing;
    private UserDetails? _asOpened;
    private Window? _window;
    private ScrollViewer? _scroll;
    private bool _filling;
    private bool _busy;
    private bool _toAddButton;

    public UsersSection(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        InitializeComponent();

        AddButton = new Button { Content = "Add user", IsEnabled = false };
        AddButton.SetResourceReference(StyleProperty, "MainButton");
        AddButton.Click += (_, _) => Open(null);
        List.Table = Table();
        List.Source = _rows;
        List.RetryClicked += async (_, _) => await LoadAsync();
        Save.Click += async (_, _) => await SaveAsync();
        Reset.Click += async (_, _) => await ResetAsync();
        SwitchOff.Click += async (_, _) => await SwitchOffAsync();
        SwitchOn.Click += async (_, _) => await SwitchOnAsync();
        Noted.Click += (_, _) => Side.IsOpen = false;
        Side.Closed += (_, _) => OnClosed();

        PersonName.TextChanged += (_, _) => Typed();
        Username.TextChanged += (_, _) => Typed();
        RoleBox.SelectionChanged += (_, _) => Typed();
        StaffBox.SelectionChanged += (_, _) => Typed();
        PersonName.LostKeyboardFocus += (_, _) => Left(PersonName, NameField, UserRules.NoName);
        Username.LostKeyboardFocus += (_, _) => Left(Username, UsernameField, UserRules.NoUsername);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>The page's main button. The window shows it in the footer.</summary>
    public Button AddButton { get; }

    public bool HasUnsavedWork => _busy || ((IUnsavedWork)Side).HasUnsavedWork;

    /// <summary>Asks before something that is hard to undo. Replaced only by checks.</summary>
    public Func<string, string, string, string, bool> Ask { get; set; } = null!;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Ask ??= (heading, message, act, keep) => ConfirmBox.Ask(Window.GetWindow(this), heading, message, act, keep);
        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.PreviewKeyDown += OnWindowKey;
        }

        _scroll = Above<ScrollViewer>(this);
        LayoutUpdated += OnLayout;
        await LoadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        LayoutUpdated -= OnLayout;

        if (_window is not null)
        {
            _window.PreviewKeyDown -= OnWindowKey;
            _window = null;
        }
    }

    // As high as the room on the page, so the table's headings and the drawer's buttons stay in view.
    private void OnLayout(object? sender, EventArgs e)
    {
        if (_scroll is not { Content: UIElement content } || !IsVisible || !content.IsAncestorOf(this))
        {
            return;
        }

        var height = Math.Max(SmallestHeight, _scroll.ViewportHeight - TranslatePoint(default, content).Y - RoomBelow);

        if (double.IsNaN(Height) || Math.Abs(Height - height) > 1)
        {
            Height = height;
        }
    }

    // While the drawer is open Ctrl+S is its Save. Otherwise the window presses the footer's button.
    private async void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
        {
            return;
        }

        if (e.Key == Key.S && Side.IsOpen && Save.IsVisible && Save.IsEnabled)
        {
            e.Handled = true;
            await SaveAsync();
        }
        else if (e.Key == Key.N && AddButton.IsEnabled)
        {
            e.Handled = true;
            Open(null);
        }
    }

    private async Task LoadAsync()
    {
        List.State = ListState.Loading;
        var read = await new ReadUsersAction(_work).RunAsync(_user);

        if (!read.IsSuccess)
        {
            AddButton.IsEnabled = false;
            List.State = ListState.Error;
            return;
        }

        _staff = read.Value.Staff;
        _rows.Replace(read.Value.Users.Select(row => new UserLine(row)));
        List.State = _rows.Count == 0 ? ListState.Empty : ListState.Rows;
        AddButton.IsEnabled = !Side.IsOpen;
    }

    private void Open(UserRow? row)
    {
        // The list stays in view beside the drawer, so another row can be pressed.
        if (_busy || (Side.IsOpen && !Side.RequestClose()))
        {
            return;
        }

        _filling = true;
        _editing = row;
        _toAddButton = row is null;
        Done.Text = string.Empty;
        ShowGiven(null);
        ClearErrors();
        var own = row?.Id == _user.Id;
        var mayEdit = row is null || UserRules.MayManage(_user, EditUserAction.Permission, row.Role);

        PersonName.Text = row?.DisplayName ?? string.Empty;
        Username.Text = row?.Username ?? string.Empty;

        // The role somebody has is offered even if this user could not give it.
        RoleBox.ItemsSource = UserRules.RolesFor(_user)
            .Concat(row is null ? [] : [row.Role])
            .Distinct()
            .Select(role => new Pick<Role>(role, UserRules.NameOf(role)))
            .ToList();
        RoleBox.SelectedItem = row is null ? null : new Pick<Role>(row.Role, UserRules.NameOf(row.Role));

        var staff = new List<Pick<long?>> { new(null, "Nobody") };
        staff.AddRange(_staff.Where(s => s.UserId is null || s.UserId == row?.Id).Select(s => new Pick<long?>(s.Id, s.Name)));

        if (row?.StaffId is { } linked && staff.All(s => s.Value != linked))
        {
            staff.Add(new Pick<long?>(linked, row.StaffName ?? string.Empty));
        }

        StaffBox.ItemsSource = staff;
        StaffBox.SelectedItem = staff.First(s => s.Value == row?.StaffId);

        PersonName.IsEnabled = Username.IsEnabled = StaffBox.IsEnabled = mayEdit;
        RoleBox.IsEnabled = mayEdit && !own;
        Save.Visibility = Shown(mayEdit);
        Reset.Visibility = Shown(row is not null);
        Reset.IsEnabled = row is { IsActive: true } && !own && UserRules.MayReset(_user, row.Role);
        SwitchOff.Visibility = Shown(row is { IsActive: true } && mayEdit);
        SwitchOff.IsEnabled = !own;
        SwitchOn.Visibility = Shown(row is { IsActive: false } && mayEdit);
        Note.Text = row switch
        {
            null => "The app makes the first password and shows it once.",
            { IsActive: false } => UserRules.IsOff,
            _ when own => UserRules.OwnPassword,
            _ when !mayEdit => "Only the principal can change this user. You can reset the password.",
            _ => string.Empty,
        };
        Side.Title = row is null ? "Add user" : row.DisplayName;
        _asOpened = Read();
        _filling = false;
        AddButton.IsEnabled = false;
        Side.IsOpen = true;

        if (!mayEdit)
        {
            // No box can take the cursor. After the drawer has looked for one.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Reset.Focus());
        }
    }

    // An empty role box reads as System, which no action accepts.
    private UserDetails Read() => new(
        Username.Text,
        PersonName.Text,
        (RoleBox.SelectedItem as Pick<Role>)?.Value ?? Role.System,
        (StaffBox.SelectedItem as Pick<long?>)?.Value);

    private void Typed()
    {
        if (!_filling)
        {
            Side.HasChanges = Read() != _asOpened;
        }
    }

    private void Left(TextBox box, FieldLabel field, string message)
    {
        if (Side.IsOpen && !_filling)
        {
            field.Error = string.IsNullOrWhiteSpace(box.Text) ? message : string.Empty;
        }
    }

    private async Task SaveAsync()
    {
        ClearErrors();
        var typed = Read();
        NameField.Error = string.IsNullOrWhiteSpace(typed.DisplayName) ? UserRules.NoName : string.Empty;
        UsernameField.Error = string.IsNullOrWhiteSpace(typed.Username) ? UserRules.NoUsername : string.Empty;
        RoleField.Error = typed.Role == Role.System ? UserRules.NoRole : string.Empty;

        if (FocusFirstError())
        {
            return;
        }

        await WorkAsync(async () =>
        {
            if (_editing is not { } row)
            {
                var added = await new AddUserAction(_work).RunAsync(_user, typed);

                if (Refused(added))
                {
                    return;
                }

                await LoadAsync();
                // As it was saved, so that it can be written down from here.
                var (name, username) = (TextCleaner.Clean(typed.DisplayName), TextCleaner.Clean(typed.Username));
                ShowGiven(added.Value, $"{name} can log in as \"{username}\" with this password:");
                Done.Text = "Saved.";
                return;
            }

            if (!Refused(await new EditUserAction(_work, _clock).RunAsync(_user, row.Id, row.Version, typed)))
            {
                await FinishAsync("Saved.");
            }
        });
    }

    private async Task ResetAsync()
    {
        if (_busy || _editing is not { } row || !MayDropChanges()
            || !Ask($"Reset the password of {row.DisplayName}?", "The old password stops working at once.", "Reset password", "Keep password"))
        {
            return;
        }

        await WorkAsync(async () =>
        {
            var reset = await new ResetPasswordAction(_work, _clock).RunAsync(_user, row.Id, row.Version);

            if (Refused(reset))
            {
                return;
            }

            await LoadAsync();
            ShowGiven(reset.Value, $"The new password of {row.DisplayName}, username \"{row.Username}\":");
            Done.Text = "The password was reset.";
        });
    }

    private async Task SwitchOffAsync()
    {
        if (_busy || _editing is not { } row || !MayDropChanges()
            || !Ask(
                $"Switch off {row.DisplayName}?",
                "They cannot log in any more. Their old records stay.",
                "Switch off",
                "Keep user"))
        {
            return;
        }

        await WorkAsync(async () =>
        {
            if (!Refused(await new SwitchOffUserAction(_work, _clock).RunAsync(_user, row.Id, row.Version)))
            {
                await FinishAsync($"{row.DisplayName} is switched off.");
            }
        });
    }

    private async Task SwitchOnAsync()
    {
        if (_busy || _editing is not { } row || !MayDropChanges()
            || !Ask(
                $"Switch on {row.DisplayName}?",
                "They can log in again, with a new password. The old password stops working.",
                "Switch on",
                "Keep switched off"))
        {
            return;
        }

        await WorkAsync(async () =>
        {
            var on = await new SwitchOnUserAction(_work, _clock).RunAsync(_user, row.Id, row.Version);

            if (Refused(on))
            {
                return;
            }

            await LoadAsync();
            ShowGiven(on.Value, $"The new password of {row.DisplayName}, username \"{row.Username}\":");
            Done.Text = $"{row.DisplayName} is switched on.";
        });
    }

    // These buttons end the edit, so what was typed and not saved is asked about first.
    private bool MayDropChanges() => !Side.HasChanges || Side.AskToLeave(Window.GetWindow(this));

    // The boxes are off while the app works (DEC-52), and the keyboard comes back afterwards (DEC-48).
    // The buttons stay on, so that they keep the keyboard, but a second press does nothing.
    private async Task WorkAsync(Func<Task> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        var box = new Control[] { PersonName, Username, RoleBox, StaffBox }.FirstOrDefault(KeyboardPlace.IsOn);
        Fields.IsEnabled = false;

        try
        {
            await work();

            if (Problem.Text == UserRules.SomeoneElse)
            {
                // The list is read again. The drawer still shows the old user until it is closed.
                _toAddButton = true;
                await LoadAsync();
            }
        }
        finally
        {
            _busy = false;
            Fields.IsEnabled = true;

            if (Side.IsOpen && Fields.IsVisible && !FocusFirstError() && box is not null)
            {
                KeyboardPlace.Return(box, box);
            }
        }
    }

    private async Task FinishAsync(string message)
    {
        // The rows are new, so the row the drawer came from is gone.
        _toAddButton = true;
        await LoadAsync();
        Side.IsOpen = false;
        Done.Text = message;
    }

    private bool Refused(Result result)
    {
        if (result.IsSuccess)
        {
            return false;
        }

        var message = result.Error!.Message;
        var field = message switch
        {
            UserRules.NoName => NameField,
            UserRules.NoUsername or UserRules.UsernameUsed => UsernameField,
            UserRules.NoRole or UserRules.LastPrincipalRole or UserRules.NotYourRole => RoleField,
            UserRules.StaffUsed => StaffField,
            _ => null,
        };

        if (field is null)
        {
            Problem.Text = message;
            Problem.BringIntoView();
        }
        else
        {
            // The cursor goes there once the boxes are on again.
            field.Error = message;
        }

        return true;
    }

    private bool FocusFirstError()
    {
        var wrong = new[] { NameField, UsernameField, RoleField, StaffField }.FirstOrDefault(field => field.ShownError.Length > 0);
        (wrong?.Content as UIElement)?.Focus();
        return wrong is not null;
    }

    private void ClearErrors()
    {
        Problem.Text = string.Empty;

        foreach (var field in new[] { NameField, UsernameField, RoleField, StaffField })
        {
            field.Error = string.Empty;
        }
    }

    // The new password takes the place of the fields, and is forgotten when the drawer closes.
    private void ShowGiven(string? password, string whose = "")
    {
        var given = password is not null;
        NewPassword.Text = password ?? string.Empty;
        GivenTo.Text = whose;
        Fields.Visibility = EditButtons.Visibility = Shown(!given);
        Given.Visibility = Noted.Visibility = Shown(given);

        if (given)
        {
            _toAddButton = true;
            Side.HasChanges = false;
            // It may have been closed while the app worked, and the password is shown only here.
            Side.IsOpen = true;
            Noted.UpdateLayout();
            Noted.Focus();
        }
    }

    private void OnClosed()
    {
        ShowGiven(null);
        AddButton.IsEnabled = List.State is ListState.Rows or ListState.Empty;

        if (_toAddButton)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!Side.IsOpen)
                {
                    AddButton.Focus();
                }
            });
        }
    }

    private ListTable Table()
    {
        var table = new ListTable { Source = _rows };
        table.Columns.Add(Column("Name", nameof(UserLine.Name), 3));
        table.Columns.Add(Column("Username", nameof(UserLine.Username), 2));
        table.Columns.Add(Column("Role", nameof(UserLine.Role), 2));
        table.Columns.Add(Column("Staff member", nameof(UserLine.Staff), 3));

        var pill = new FrameworkElementFactory(typeof(StatusPill));
        pill.SetBinding(ContentProperty, new Binding(nameof(UserLine.Status)));
        pill.SetBinding(StatusPill.KindProperty, new Binding(nameof(UserLine.Kind)));
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Status",
            SortMemberPath = nameof(UserLine.Status),
            CanUserSort = true,
            HeaderStyle = Look("ColumnHeading"),
            CellTemplate = new DataTemplate { VisualTree = pill },
            Width = new DataGridLength(150),
        });
        table.RowOpened += (_, row) => Open(((UserLine)row).Row);
        return table;
    }

    private static DataGridTextColumn Column(string heading, string property, int share) => new()
    {
        Header = heading,
        Binding = new Binding(property) { Mode = BindingMode.OneWay },
        SortMemberPath = property,
        ElementStyle = Look("CellText"),
        HeaderStyle = Look("ColumnHeading"),
        Width = new DataGridLength(share, DataGridLengthUnitType.Star),
    };

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    private static T? Above<T>(DependencyObject from)
        where T : DependencyObject
    {
        var at = VisualTreeHelper.GetParent(from);

        while (at is not null and not T)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        return at as T;
    }
}
