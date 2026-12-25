using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI43_Users;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// UI-42, so far with "Classes and subjects" (TASK-021 adds the other sections), and the way to
/// UI-43, Users. Each form has its own Save.
/// </summary>
public sealed class SettingsPage : UserControl, IPageFooter
{
    private readonly SegmentedChoice _tabs = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { IsTabStop = false, Margin = new Thickness(0, 12, 0, 0) };
    private readonly List<Func<FrameworkElement>> _sections = [];
    private int _shown = -1;

    public SettingsPage(
        IClassStore classes, ISubjectStore subjects, IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        // An admin sees only the settings marked A, and classes and subjects are not.
        var all = RolePermissions.For(user.Role, SaveClassesAction.Permission) == Grant.Yes;

        void Section(string name, bool shown, Func<FrameworkElement> make)
        {
            if (shown)
            {
                _tabs.Items.Add(name);
                _sections.Add(make);
            }
        }

        Section("Classes", all, () => new ClassesSection(new ClassesViewModel(classes, user)));
        Section("Subjects", all, () => new SubjectsSection(new SubjectsViewModel(classes, subjects, user)));
        Section(
            "Users",
            RolePermissions.For(user.Role, ReadUsersAction.Permission) != Grant.No,
            () => new UsersSection(work, clock, user));

        _tabs.SelectionChanged += (_, _) => Choose(_tabs.SelectedIndex);
        var page = new StackPanel();
        page.Children.Add(_tabs);
        page.Children.Add(_body);
        Content = page;
        _tabs.SelectedIndex = 0;
    }

    public Button? MainButton => _body.Content switch
    {
        ClassesSection classes => classes.SaveButton,
        SubjectsSection subjects => subjects.SaveButton,
        UsersSection users => users.AddButton,
        _ => null,
    };

    public event EventHandler? MainButtonChanged;

    /// <summary>Asks before one form is left with changes not saved. False if the user stays.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private void Choose(int tab)
    {
        if (tab == _shown || tab < 0)
        {
            return;
        }

        if (_body.Content is IUnsavedWork { HasUnsavedWork: true }
            && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _tabs.SelectedIndex = _shown;
            return;
        }

        _shown = tab;
        _body.Content = _sections[tab]();
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
