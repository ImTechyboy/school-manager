using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// UI-42, so far with "Classes and subjects" only (TASK-021 adds the other sections). Its two forms
/// each have their own Save.
/// </summary>
public sealed class SettingsPage : UserControl, IPageFooter
{
    private readonly SegmentedChoice _tabs = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { IsTabStop = false, Margin = new Thickness(0, 12, 0, 0) };
    private readonly IClassStore _classes;
    private readonly ISubjectStore _subjects;
    private readonly CurrentUser _user;
    private int _shown = -1;

    public SettingsPage(IClassStore classes, ISubjectStore subjects, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        _classes = classes;
        _subjects = subjects;
        _user = user;

        // An admin sees only the settings marked A, and classes and subjects are not.
        if (RolePermissions.For(user.Role, SaveClassesAction.Permission) != Grant.Yes)
        {
            var none = new TextBlock { Text = "Only the principal can see classes and subjects." };
            none.SetResourceReference(StyleProperty, "Body");
            Content = none;
            return;
        }

        _tabs.Items.Add("Classes");
        _tabs.Items.Add("Subjects");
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
        _body.Content = tab == 0
            ? new ClassesSection(new ClassesViewModel(_classes, _user))
            : new SubjectsSection(new SubjectsViewModel(_classes, _subjects, _user));
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
