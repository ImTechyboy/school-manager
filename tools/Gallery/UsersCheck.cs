using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI43_Users;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-018: UI-43, Users, on made-up people.</summary>
internal static class UsersCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            foreach (var (width, height) in new[] { (1366, 720), (1080, 560) })
            {
                problems.AddRange(Look(themes, theme, width, height, folder));
            }
        }

        problems.AddRange(Add(themes, folder));
        problems.AddRange(Change(themes));
        problems.AddRange(Admin(themes));
        problems.AddRange(Failure(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The list with the drawer beside it, inside the page, with nothing cut off.
    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, section) = Open(themes, new People(), Role.Principal, width, height, theme == AppTheme.Dark);
        var name = $"users-{theme}-{width}";
        var words = Words(section);

        foreach (var word in new[] { "Asha Principal", "ravi", "Admission Clerk", "सुनीता शर्मा", "Active", "Switched off" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the list does not show {word}";
            }
        }

        var scroll = (ScrollViewer)window.FindName("PageScroll");

        if (scroll.ScrollableHeight > 0.5)
        {
            yield return $"{name}: the page scrolls by {scroll.ScrollableHeight:0}";
        }

        if (width == 1366)
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-list.png"));
        }

        OpenRow(section, "Ravi Accountant");
        var save = Part<Button>(section, "Save");
        var bottom = save.TranslatePoint(new Point(save.ActualWidth, save.ActualHeight), scroll);

        if (bottom.Y > scroll.ActualHeight || bottom.X > scroll.ActualWidth)
        {
            yield return $"{name}: the drawer's Save is out of view";
        }

        if (FocusManager.GetFocusedElement(window) != Part<TextBox>(section, "PersonName"))
        {
            yield return $"{name}: the drawer does not take the cursor to the name";
        }

        if (width == 1366 || theme == AppTheme.Light)
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-drawer.png"));
        }

        foreach (var problem in GalleryCheck.Cut(section))
        {
            yield return $"{name}: {problem}";
        }

        window.Close();
    }

    private static IEnumerable<string> Add(ThemeService themes, string folder)
    {
        var people = new People();
        var (window, section) = Open(themes, people, Role.Principal);
        ShellCheck.Click(section.AddButton);
        Settle(window);
        var side = Part<Drawer>(section, "Side");

        // Nothing typed: every message, and the cursor in the first box.
        ShellCheck.Click(Part<Button>(section, "Save"));
        Settle(window);
        var words = Words(section);

        if (!words.Contains(UserRules.NoName) || !words.Contains(UserRules.NoUsername) || !words.Contains(UserRules.NoRole)
            || FocusManager.GetFocusedElement(window) != Part<TextBox>(section, "PersonName"))
        {
            yield return "Saving an empty user does not show what is missing";
        }

        var roles = Part<ComboBox>(section, "RoleBox");

        if (string.Join(", ", roles.Items.Cast<object>()) != "Principal, Admin, Accountant, Admission Clerk, Receptionist, Teacher")
        {
            yield return $"A principal can give the roles {string.Join(", ", roles.Items.Cast<object>())}";
        }

        Part<TextBox>(section, "PersonName").Text = "Meena Joshi";
        Part<TextBox>(section, "Username").Text = "RAVI";
        roles.SelectedIndex = 4;

        if (!section.HasUnsavedWork)
        {
            yield return "A half-typed user does not count as unsaved";
        }

        ShellCheck.Click(Part<Button>(section, "Save"));
        Until(() => Part<FieldLabel>(section, "UsernameField").ShownError == UserRules.UsernameUsed);

        if (FocusManager.GetFocusedElement(window) != Part<TextBox>(section, "Username"))
        {
            yield return "A used username does not take the cursor back to its box";
        }

        Part<TextBox>(section, "Username").Text = " meena  joshi ";
        ShellCheck.Click(Part<Button>(section, "Save"));
        var password = Part<TextBlock>(section, "NewPassword");
        Until(() => password.Text.Length > 0);
        Settle(window);

        if (password.Text.Length < LoginService.MinPasswordLength || !password.IsVisible || section.HasUnsavedWork
            || FocusManager.GetFocusedElement(window) != Part<Button>(section, "Noted"))
        {
            yield return "The first password is not shown after adding a user";
        }

        // BUG-139: the username as it was saved.
        if (!Part<TextBlock>(section, "GivenTo").Text.Contains("\"meena joshi\"", StringComparison.Ordinal))
        {
            yield return "The drawer does not show the username as it was saved";
        }

        // The picture must not depend on chance.
        password.Text = "abcde23456";
        window.UpdateLayout();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "users-password.png"));

        foreach (var problem in GalleryCheck.Cut(section))
        {
            yield return $"new password: {problem}";
        }

        ShellCheck.Click(Part<Button>(section, "Noted"));
        Settle(window);

        if (side.IsOpen || password.Text.Length > 0 || !Words(section).Contains("Meena Joshi")
            || FocusManager.GetFocusedElement(window) != section.AddButton)
        {
            yield return "Done does not close the drawer, forget the password and go back to Add user";
        }

        window.Close();
    }

    private static IEnumerable<string> Change(ThemeService themes)
    {
        var people = new People();
        var (window, section) = Open(themes, people, Role.Principal);

        // DEC-33: a principal's own row.
        OpenRow(section, "Asha Principal");

        if (Part<Button>(section, "Reset").IsEnabled || Part<Button>(section, "SwitchOff").IsEnabled
            || !Words(section).Contains(UserRules.OwnPassword))
        {
            yield return "A principal's own row does not keep Reset password off and say why";
        }

        Part<Drawer>(section, "Side").RequestClose();
        OpenRow(section, "Ravi Accountant");
        var asked = 0;
        var answer = false;
        section.Ask = (_, _, _, _) =>
        {
            asked++;
            return answer;
        };
        ShellCheck.Click(Part<Button>(section, "SwitchOff"));
        ShellCheck.Click(Part<Button>(section, "Reset"));
        ShellCheck.Pump();

        if (asked != 2 || people.Saves != 0)
        {
            yield return "Switch off and Reset password do not ask first";
        }

        answer = true;
        ShellCheck.Click(Part<Button>(section, "Reset"));
        Until(() => Part<TextBlock>(section, "NewPassword").Text.Length > 0);
        ShellCheck.Click(Part<Button>(section, "Noted"));
        Settle(window);
        OpenRow(section, "Ravi Accountant");
        Part<TextBox>(section, "PersonName").Text = "Ravi Kumar";
        ShellCheck.Click(Part<Button>(section, "Save"));
        Until(() => Words(section).Contains("Ravi Kumar") && !section.HasUnsavedWork);

        // The saved message is drawn at the next layout.
        Settle(window);

        if (!Words(section).Contains("Saved.") || Part<Drawer>(section, "Side").IsOpen)
        {
            yield return "A changed name is not saved";
        }

        OpenRow(section, "Ravi Kumar");
        ShellCheck.Click(Part<Button>(section, "SwitchOff"));
        Until(() => people.List().Single(user => user.Username == "ravi").IsActive == false && !section.HasUnsavedWork);
        Settle(window);

        if (!Words(section).Contains("Ravi Kumar is switched off."))
        {
            yield return "Switch off does not say that it is done";
        }

        // DEC-56: only Switch on for a user who is off. It asks, and shows the new password.
        OpenRow(section, "Ravi Kumar");
        var switchOn = Part<Button>(section, "SwitchOn");

        if (!switchOn.IsVisible || Part<Button>(section, "SwitchOff").IsVisible || Part<Button>(section, "Reset").IsEnabled)
        {
            yield return "A switched-off user does not get Switch on in place of Switch off";
        }

        foreach (var problem in GalleryCheck.Cut(section))
        {
            yield return $"switched-off user: {problem}";
        }

        answer = false;
        asked = 0;
        ShellCheck.Click(switchOn);
        ShellCheck.Pump();

        if (asked != 1 || people.List().Single(user => user.Username == "ravi").IsActive)
        {
            yield return "Switch on does not ask first";
        }

        answer = true;
        ShellCheck.Click(switchOn);
        Until(() => Part<TextBlock>(section, "NewPassword").Text.Length > 0);
        Settle(window);

        if (!people.List().Single(user => user.Username == "ravi").IsActive || !Words(section).Contains("Ravi Kumar is switched on.")
            || FocusManager.GetFocusedElement(window) != Part<Button>(section, "Noted"))
        {
            yield return "Switch on does not switch the user on and show the new password";
        }

        ShellCheck.Click(Part<Button>(section, "Noted"));
        Settle(window);
        OpenRow(section, "Ravi Kumar");

        if (switchOn.IsVisible || !Part<Button>(section, "SwitchOff").IsVisible)
        {
            yield return "A user who is on again does not get Switch off back";
        }

        window.Close();
    }

    // An admin sees no other admin, and can only reset the password of a principal.
    private static IEnumerable<string> Admin(ThemeService themes)
    {
        var (window, section) = Open(themes, new People(), Role.Admin);

        if (Words(section).Contains("Vikram Admin"))
        {
            yield return "An admin sees another admin";
        }

        OpenRow(section, "Asha Principal");

        if (Part<TextBox>(section, "PersonName").IsEnabled || Part<Button>(section, "Save").IsVisible
            || Part<Button>(section, "SwitchOff").IsVisible || !Part<Button>(section, "Reset").IsEnabled
            || FocusManager.GetFocusedElement(window) != Part<Button>(section, "Reset"))
        {
            yield return "An admin can do more, or less, than reset a principal's password";
        }

        window.Close();
    }

    private static IEnumerable<string> Failure(ThemeService themes)
    {
        var people = new People { Fails = true };
        var (window, section) = Open(themes, people, Role.Principal);

        if (section.AddButton.IsEnabled || Part<ListPage>(section, "List").State != ListState.Error)
        {
            yield return "A list that cannot be read is not said to be so";
        }

        people.Fails = false;
        ShellCheck.Click(GalleryCheck.Elements(section).OfType<Button>().Single(button => Equals(button.Content, "Try again")));
        Until(() => section.AddButton.IsEnabled);

        if (!section.AddButton.IsEnabled)
        {
            yield return "Try again does not read the users again";
        }

        window.Close();
    }

    private static (ShellWindow Window, UsersSection Section) Open(
        ThemeService themes, People people, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        // The principal is user 2 of the list. An admin is user 3.
        var section = new UsersSection(people, people, new CurrentUser(role == Role.Principal ? 2 : 3, "Test user", role));
        var window = ShellCheck.Open(
            themes, role, width, height, dark, at => at == PageId.Settings ? new Holder(section) : null);
        window.Go(PageId.Settings);
        // The list starts empty, and Add user is on once it has been read.
        Until(() => section.AddButton.IsEnabled || Part<ListPage>(section, "List").State == ListState.Error);
        Settle(window);
        return (window, section);
    }

    private static void OpenRow(UsersSection section, string name)
    {
        var table = (ListTable)Part<ListPage>(section, "List").Table!;
        var line = table.Items.Cast<UserLine>().Single(row => row.Name == name);
        table.SelectedItem = line;
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromItem(line);
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Settle(Window.GetWindow(section)!);
    }

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Until(
        Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) => SettingsCheck.Until(done, what, file, line);

    private static T Part<T>(FrameworkElement section, string name) => (T)section.FindName(name);

    private static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    // Gives the footer its button, as the Settings page does.
    private sealed class Holder : UserControl, IPageFooter
    {
        public Holder(UsersSection section)
        {
            Content = section;
            MainButton = section.AddButton;
        }

        public Button? MainButton { get; }

        // The button never changes.
        public event EventHandler? MainButtonChanged
        {
            add { }
            remove { }
        }
    }

    /// <summary>The people in memory. It stands in for the data, which the Gallery does not use.</summary>
    internal sealed class People : IUnitOfWorkFactory, IUnitOfWork, IUsers, IHistory, IClock
    {
        public SchoolManager.Application.Payroll.ISalaries Salaries => throw new NotSupportedException();

        private readonly List<UserRow> _users =
        [
            new(2, "principal", "Asha Principal", Role.Principal, null, null, true, 1),
            new(3, "admin", "Vikram Admin", Role.Admin, null, null, true, 1),
            new(4, "ravi", "Ravi Accountant", Role.Accountant, null, null, true, 1),
            new(5, "sunita", "सुनीता शर्मा", Role.AdmissionClerk, 1, "सुनीता शर्मा", true, 1),
            new(6, "old", "Old Receptionist", Role.Receptionist, null, null, false, 1),
        ];

        public bool Fails { get; set; }

        public int Saves { get; private set; }

        public IHistory History => this;

        public INumberSeries Numbers => throw new NotSupportedException();

        public ISettings Settings => throw new NotSupportedException();

        public IUsers Users => this;

        SchoolManager.Application.Payroll.IStaff SchoolManager.Application.Common.IUnitOfWork.Staff => throw new NotSupportedException();

        SchoolManager.Application.Attendance.IAttendanceSetup SchoolManager.Application.Common.IUnitOfWork.Attendance => throw new NotSupportedException();

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work) => Fails
            ? Result.Failure<T>(new AppError(AppErrorKind.Outside, "The data is busy. Please try again."))
            : work(this);

        public void Commit() => Saves++;

        public void Dispose()
        {
        }

        public UserAccount? Find(string username) => null;

        public UserAccount? Get(long id) => _users.Where(user => user.Id == id)
            .Select(user => new UserAccount(
                user.Id, user.Username, user.DisplayName, user.Role, "", null, false, 0, 0, null, user.IsActive))
            .FirstOrDefault();

        public IReadOnlyList<UserRow> List() => _users.ToList();

        public IReadOnlyList<StaffChoice> Staff() => [new(1, "सुनीता शर्मा", 5), new(2, "Meena Joshi", null)];

        public long Add(NewUser user, long by)
        {
            _users.Add(new(_users.Count + 2, user.Username, user.DisplayName, user.Role, user.StaffId, null, true, 1));
            return _users[^1].Id;
        }

        public void Change(long id, long version, UserDetails details, long by, DateTimeOffset at) => Put(id, user => user with
        {
            Username = details.Username, DisplayName = details.DisplayName, Role = details.Role, StaffId = details.StaffId,
        });

        public void SetActive(long id, long version, bool active, long by, DateTimeOffset at) =>
            Put(id, user => user with { IsActive = active });

        public void SetSecrets(
            long id, string passwordHash, string? pinHash, bool mustChangePassword, long by, DateTimeOffset at) =>
            Put(id, user => user);

        public void SetTries(long id, int failedPasswords, int failedPins, DateTimeOffset? waitUntil)
        {
        }

        public void LoggedIn(long id, DateTimeOffset at) => throw new NotSupportedException();

        public string? SchoolName() => throw new NotSupportedException();

        public string? PrincipalUsername() => throw new NotSupportedException();

        public bool LastLoginWasDark() => throw new NotSupportedException();

        public IReadOnlyList<PasswordReset> ResetsToTell(long id) => [];

        public string? ResetCodeHash() => throw new NotSupportedException();

        public void UseResetCode(string newHash, DateTimeOffset at) => throw new NotSupportedException();

        public void ReplaceResetCode(string hash, DateTimeOffset at)
        {
        }

        public void AddResetCode(string hash, DateTimeOffset at) => throw new NotSupportedException();

        public long Add(CurrentUser user, HistoryEntry entry) => 1;

        private void Put(long id, Func<UserRow, UserRow> change)
        {
            var at = _users.FindIndex(user => user.Id == id);
            _users[at] = change(_users[at]) with { Version = _users[at].Version + 1 };
        }
    }
}
