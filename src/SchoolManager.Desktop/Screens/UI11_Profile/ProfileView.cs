using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI19_Discounts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>
/// UI-11: one student, with a tab for each part the role may see, and one drawer for every form. What
/// the role may not see was never read (ReadProfileAction), so there is nothing here to hide.
/// </summary>
public sealed class ProfileView : UserControl, IUnsavedWork, IFitsNarrow
{
    private static readonly string[] Later = ["Attendance"];

    private bool ShowsAttendance => ShowsLaterTabs || (_parts.Attendance is not null && RolePermissions.For(_user.Role, ReadStudentAttendanceAction.Permission) != Grant.No);

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly long _studentId;
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Border _photo = new() { Margin = new Thickness(0, 0, 16, 0) };
    private readonly TextBlock _name = FormParts.Text(string.Empty, "PageTitle");
    private readonly TextBlock _where = FormParts.Text(string.Empty, "Label", 6);
    private readonly StatusPill _status = new() { HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    private readonly SegmentedChoice _tabs = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 12) };
    private readonly ScrollViewer _body = new() { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Drawer _side = new() { Name = "Side" };
    private readonly DiscountDrawer? _give;
    private readonly Button _save;
    private readonly Button _copy;
    private readonly Button _change;
    private readonly Button _leave;
    private readonly Button _back;
    private readonly Button _again;

    private StudentProfile? _profile;
    private IReadOnlyList<SectionChoice> _sections = [];
    private IReadOnlyList<HouseChoice>? _houses;
    private IReadOnlyList<GivenDiscount> _discounts = [];
    private StudentForm? _form;
    private DocumentContent? _viewed;
    private Button? _opener;
    private Window? _window;
    private bool _busy;
    private bool _stale;
    private bool _filling;

    /// <param name="backText">Names the page that is behind this one.</param>
    public ProfileView(StudentParts parts, CurrentUser user, long studentId, string backText = "Back to students")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _studentId = studentId;
        Focusable = false;

        if (May(EditStudentAction.Permission))
        {
            EditButton = Opener("Edit", "MainButton", () => new EditForm(_parts, _user, _profile!, _sections, _houses) { ChooseFile = ChooseFile });
            EditButton.IsEnabled = false;
        }

        var toList = FormParts.Button(backText, "QuietButton", GoBack);
        toList.Name = "ToList";
        _change = Opener("Change section", "SecondButton", () => new SectionForm(_parts, _user, _profile!, _sections));
        _change.Name = "ChangeSection";
        _leave = Opener("Mark as left", "SecondButton", () => new LeaveForm(_parts, _user, _profile!));
        _leave.Name = "MarkLeft";
        _back = Opener("Take back", "SecondButton", () => new BackForm(_parts, _user, _profile!));
        _back.Name = "TakeBack";
        _change.Visibility = _leave.Visibility = _back.Visibility = Visibility.Collapsed;
        _save = FormParts.Button("Save", "MainButton", async () => await SaveAsync());
        _save.Name = "SaveForm";
        _copy = FormParts.Button("Save a copy", "MainButton", () => Copy(_viewed!));
        _copy.Name = "SaveCopy";
        _again = FormParts.Button("Try again", "SecondButton", async () => await LoadAsync());
        _again.HorizontalAlignment = HorizontalAlignment.Left;
        _again.Visibility = Visibility.Collapsed;

        // The buttons wrap, and stand under the name when the window is narrow (Issue 253, DEC-155).
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Top };

        foreach (var button in new[] { toList, _change, _leave, _back })
        {
            button.Margin = new Thickness(button == toList ? 0 : 8, 0, 0, 4);
            buttons.Children.Add(button);
        }

        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(_name);
        who.Children.Add(_where);
        who.Children.Add(_status);

        // A long name wraps; it is never cut with dots (DEC-155).
        _name.TextWrapping = TextWrapping.Wrap;

        var named = new DockPanel();
        DockPanel.SetDock(_photo, Dock.Left);
        named.Children.Add(_photo);
        named.Children.Add(who);
        var head = new BesideOrBelow(named, buttons) { WordsLeast = 240 };

        var page = new DockPanel();

        foreach (var part in new UIElement[] { _done, _problem, _again, head, _tabs })
        {
            DockPanel.SetDock(part, Dock.Top);
            page.Children.Add(part);
        }

        page.Children.Add(_body);
        var all = new Grid();
        all.Children.Add(page);
        all.Children.Add(_side);

        // The accountant gives discounts up to a limit, and above it the drawer asks the principal.
        if (RolePermissions.For(_user.Role, AddDiscountAction.Permission) != Grant.No)
        {
            _give = new DiscountDrawer(_parts.Discounts, _parts.Approval, _user, _parts.Clock);
            _give.Given += async (_, _) => await AfterGivingAsync();
            _give.Side.Closed += (_, _) => AfterClosing();
            all.Children.Add(_give);
        }

        Content = all;

        _tabs.Name = "Tabs";
        _tabs.WrapAsTabs();
        _tabs.SelectionChanged += (_, _) =>
        {
            if (!_filling)
            {
                ShowTab();
            }
        };
        _side.Closed += (_, _) => OnClosed();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public event EventHandler? BackAsked;

    /// <summary>The profile fits a window down to 540 (Issue 253): the buttons wrap under the name, the tabs wrap, and every tab keeps to the room it has.</summary>
    public bool FitsNarrow => true;

    public event EventHandler<long>? CollectAsked;

    /// <summary>The page's main button. Null for a role that may not edit students.</summary>
    public Button? EditButton { get; }

    public bool HasUnsavedWork => _busy || ((IUnsavedWork)_side).HasUnsavedWork || _give is { HasUnsavedWork: true };

    /// <summary>True once the student is on the screen.</summary>
    public bool IsReady => _profile is not null && !_busy;

    /// <summary>The form in the open drawer.</summary>
    public StudentForm? Form => _side.IsOpen ? _form : null;

    /// <summary>The drawer that gives a discount. Null for a role that may not.</summary>
    public DiscountDrawer? Discount => _give;

    /// <summary>
    /// The tabs of later stages. Off, so that a school does not see them. Only checks turn it on.
    /// </summary>
    public bool ShowsLaterTabs { get; init; }

    /// <summary>Asks for a file to open, given the kinds. Replaced only by checks.</summary>
    public Func<string, string?> ChooseFile { get; set; } = kinds =>
    {
        var box = new OpenFileDialog { Filter = kinds };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Asks where to save a file, given its name. Replaced only by checks.</summary>
    public Func<string, string?> ChoosePlace { get; set; } = name =>
    {
        var box = new SaveFileDialog { FileName = name, Filter = "All files|*.*" };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Asks before a fee is owed again. Replaced only by checks.</summary>
    public Func<string, string, string, string, bool>? Ask { get; set; }

    /// <summary>Shows the principal's approval box for a fine above the limit. Replaced only by checks.</summary>
    public Func<Approval?>? AskPrincipal { get; set; }

    private Approval? Approve() =>
        AskPrincipal is { } ask ? ask() : ApprovalBox.Ask(Window.GetWindow(this), _parts.Approval);

    private bool May(Permission permission) => RolePermissions.For(_user.Role, permission) == Grant.Yes;

    private Button Opener(string text, string style, Func<StudentForm> form)
    {
        Button? button = null;
        button = FormParts.Button(text, style, () => Open(button!, form()));
        return button;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.PreviewKeyDown += OnWindowKey;
        }

        await LoadAsync();

        if (_profile is not null)
        {
            FocusTab();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.PreviewKeyDown -= OnWindowKey;
            _window = null;
        }
    }

    // While the drawer is open Ctrl+S is its Save. Otherwise the window presses Edit in the footer.
    private async void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && _side.IsOpen && _form is not null)
        {
            e.Handled = true;
            await SaveAsync();
        }
    }

    private void GoBack()
    {
        if (!_busy && CloseDrawers())
        {
            BackAsked?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task LoadAsync()
    {
        _again.Visibility = Visibility.Collapsed;
        _problem.Text = string.Empty;
        var reading = ReadAsync();

        // Nothing is said about a short wait (UI_GUIDE.md section 6).
        if (_profile is null && await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading)
        {
            _where.Text = "Loading the student...";
        }

        if ((await reading).Error is { } error)
        {
            _where.Text = string.Empty;
            _problem.Text = error.Message;
            _again.Visibility = Visibility.Visible;

            // What is on the screen may be old by now, so nothing more is changed from it.
            _change.Visibility = _leave.Visibility = _back.Visibility = Visibility.Collapsed;
            _tabs.IsEnabled = _body.IsEnabled = false;
            _profile = null;
            SetEdit();
            return;
        }

        _tabs.IsEnabled = _body.IsEnabled = true;
        Show();
    }

    private async Task<Result> ReadAsync()
    {
        var read = await new ReadProfileAction(_parts.Queries).RunAsync(_user, _studentId);

        if (!read.IsSuccess)
        {
            return read;
        }

        if (May(ChangeSectionAction.Permission))
        {
            var sections = await new ReadStudentsAction(_parts.Queries).SectionsAsync(_user);

            if (!sections.IsSuccess)
            {
                return sections;
            }

            _sections = sections.Value;
        }

        // The pick-list of houses, with the student's own house even if it is not in use any more.
        if (_parts.Houses is { } houses && May(EditStudentAction.Permission))
        {
            var choices = await new ReadHouseChoicesAction(houses).RunAsync(_user, read.Value.Student.HouseId);

            if (!choices.IsSuccess)
            {
                return choices;
            }

            _houses = choices.Value;
        }

        // Whoever sees the fees also sees who gave which discount.
        if (_give is not null)
        {
            var discounts = await new ReadDiscountsAction(_parts.Discounts).RunAsync(_user, _studentId);

            if (!discounts.IsSuccess)
            {
                return discounts;
            }

            _discounts = discounts.Value;
        }

        _profile = read.Value;
        return read;
    }

    private void Show()
    {
        var student = _profile!;
        _name.Text = student.Student.FullName;
        _name.ToolTip = student.Student.FullName;
        _where.Text = string.Join("  ·  ", new[]
        {
            $"Admission no. {student.AdmissionNo}",
            student.Place is { } place ? place.IsThisYear ? place.ClassName : $"{place.ClassName} in {place.Year}" : null,
            student.Place?.RollNo is { } roll ? $"Roll no. {IndianFormat.Count(roll)}" : null,
        }.Where(part => part is not null));
        _status.Content = student.LeftOn is { } left && student.Status == StudentStatus.Left
            ? $"Left on {IndianFormat.Date(left)}"
            : StudentWords.Of(student.Status);
        _status.Kind = StudentWords.KindOf(student.Status);
        _status.Visibility = Visibility.Visible;
        _photo.Child = student.Documents is null ? null : StudentWords.Photo(student.Photo, 72);
        _photo.Visibility = student.Documents is null ? Visibility.Collapsed : Visibility.Visible;

        var active = student is { Status: StudentStatus.Active, Place.IsThisYear: true };
        _change.Visibility = Shown(active && May(ChangeSectionAction.Permission));
        _leave.Visibility = Shown(student.Status == StudentStatus.Active && May(MarkLeftAction.Permission));
        _back.Visibility = Shown(
            student is { Status: StudentStatus.Left, Place.IsThisYear: true } && May(TakeBackAction.Permission));
        SetEdit();

        var tabs = new List<string> { "Details" };
        tabs.AddRange(student.Money is null ? [] : ["Fees"]);
        tabs.AddRange(ShowsAttendance ? Later[..1] : []);
        tabs.AddRange(student.Results is null ? [] : ["Results"]);
        tabs.AddRange(student.Documents is null ? [] : ["Documents"]);
        tabs.AddRange(_parts.HasCertificates && RolePermissions.For(_user.Role, CertificateRules.View) != Grant.No ? ["Certificates"] : []);
        tabs.AddRange(student.History is null ? [] : ["History"]);
        var chosen = _tabs.SelectedItem as string ?? tabs[0];
        _filling = true;

        if (!_tabs.Items.Cast<string>().SequenceEqual(tabs))
        {
            _tabs.Items.Clear();
            tabs.ForEach(tab => _tabs.Items.Add(tab));
        }

        _tabs.SelectedItem = tabs.Contains(chosen) ? chosen : tabs[0];
        _filling = false;
        ShowTab();
    }

    private void ShowTab()
    {
        if (_profile is not { } student)
        {
            return;
        }

        _body.Content = _tabs.SelectedItem switch
        {
            "Details" => May(LinkSiblingAction.Permission)
                ? new DetailsTab(student, button => Open(button, new LinkForm(_parts, _user, student, Asks)), RemoveSiblingAsync)
                : new DetailsTab(student, null, null),
            "Fees" => new FeesTab(
                student, _parts.Clock.Today, May(OptOutAction.Permission) && student.Status == StudentStatus.Active,
                button => Open(button, new OptOutForm(_parts, _user, student)), UndoOptOutAsync,
                StudentsPage.MayCollect(_user) ? () => CollectAsked?.Invoke(this, _studentId) : null,
                _give is null ? null : new DiscountButtons(
                    _discounts,
                    May(CancelDiscountAction.Permission),
                    async button => await GiveAsync(button),
                    (button, discount, cancel) => Open(button, new DiscountEndForm(_parts, _user, discount, cancel))),
                May(PreviousDuesAction.Permission)
                    ? button => Open(button, new PreviousDuesForm(_parts, _user, student))
                    : null,
                RolePermissions.For(_user.Role, RemoveFineAction.Permission) != Grant.No
                    ? (button, fine) => Open(button, new RemoveFineForm(_parts, _user, student, fine, Approve))
                    : null),
            "Documents" => new DocumentsTab(
                student.Documents!,
                May(new Permission(Area.StudentDocuments, Verb.Edit))
                    ? button => Open(button, new DocumentForm(_parts, _user, student) { ChooseFile = ChooseFile })
                    : null,
                async (button, document) => await ViewAsync(button, document),
                async document => await CopyAsync(document)),
            "Results" => new ResultsTab(student.Results!),
            "Certificates" => new CertificatesTab(
                _parts, _user, student.Id,
                May(CertificateRules.Issue) ? button => Open(button, new IssueCertificateForm(_parts, _user, student)) : null,
                May(CertificateRules.Cancel)
                    ? (button, certificate) => Open(button, new CancelCertificateForm(_parts, _user, certificate))
                    : null),
            "History" => new HistoryTab(student.History!),
            "Attendance" when _parts.Attendance is { } attendance => new AttendanceTab(() => attendance.RunAsync(_user, _studentId)),
            _ => FormParts.Text("Coming in a later stage"),
        };

        // A side panel leaves the list of fees its room, so it never lies over a total (DEC-152).
        var room = _body.Content as FeesTab;
        _side.Beside = room;

        if (_give is not null)
        {
            _give.Side.Beside = room;
        }

        _body.ScrollToTop();
    }

    private void Open(Button opener, StudentForm form)
    {
        // The page stays in view beside the drawer, so another button can be pressed.
        if (_busy || _profile is null || !CloseDrawers())
        {
            return;
        }

        // Closing the drawer can have found that the student must be read again.
        if (_stale)
        {
            return;
        }

        _done.Text = _problem.Text = string.Empty;
        _opener = opener;
        _form = form;
        form.Changed += (_, _) =>
        {
            _side.HasChanges = form.HasChanges;
            _save.IsEnabled = form.CannotSave is null;
        };
        _save.Content = form.SaveText;
        _save.IsEnabled = form.CannotSave is null;
        _side.Buttons = _save;
        _side.Title = form.Title;
        _side.Content = form;
        _side.HasChanges = false;
        _side.IsOpen = true;
        SetEdit();
    }

    /// <summary>False when the user keeps editing, or while a discount is being saved.</summary>
    private bool CloseDrawers() =>
        (!_side.IsOpen || _side.RequestClose())
        && (_give is null || (!_give.IsBusy && (!_give.Side.IsOpen || _give.Side.RequestClose())));

    private async Task GiveAsync(Button opener)
    {
        if (_busy || !CloseDrawers() || _stale)
        {
            return;
        }

        _done.Text = _problem.Text = string.Empty;
        _opener = opener;
        _busy = true;

        try
        {
            if ((await _give!.OpenAsync(_studentId)).Error is { } error)
            {
                _problem.Text = error.Message;
            }
        }
        finally
        {
            _busy = false;
            SetEdit();
        }
    }

    private async Task AfterGivingAsync()
    {
        _busy = true;

        try
        {
            await LoadAsync();
            _done.Text = _profile is null ? string.Empty : "The discount was given.";
        }
        finally
        {
            _busy = false;
            AfterClosing();
        }
    }

    private async Task SaveAsync()
    {
        if (_busy || _form is not { } form || !form.Check())
        {
            return;
        }

        _busy = true;
        var box = Window.GetWindow(this) is { } window
            && FocusManager.GetFocusedElement(window) is FrameworkElement focused && form.IsAncestorOf(focused)
                ? focused
                : null;

        // The boxes are off while the app saves (DEC-52). The button keeps the keyboard, but a second
        // press does nothing.
        form.IsEnabled = false;
        _tabs.IsEnabled = _body.IsEnabled = false;

        try
        {
            var saved = await form.SaveAsync();

            if (saved.IsSuccess)
            {
                _stale = false;
                await LoadAsync();
                _side.IsOpen = false;
                _done.Text = form.DoneText;
                return;
            }

            form.Refuse(saved.Error!.Message);
            _stale = form.MeansOld(saved.Error.Message);
        }
        finally
        {
            _busy = false;
            form.IsEnabled = true;
            _tabs.IsEnabled = _body.IsEnabled = _profile is not null;

            if (_side.IsOpen && !form.FocusFirstError())
            {
                if (box is not null)
                {
                    KeyboardPlace.Return(box, box);
                }
                else if (!_save.IsEnabled)
                {
                    form.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }
            }
        }
    }

    private async void OnClosed()
    {
        _stale |= _form is { IsOld: true };
        _form = null;
        _viewed = null;
        _side.Content = null;

        // The boxes held an old student, so the page shows the new one before anything else is changed.
        if (_stale)
        {
            await LoadAsync();
            _stale = false;
        }

        AfterClosing();
    }

    // The keyboard goes back to the button that opened the drawer.
    private async void AfterClosing()
    {
        SetEdit();
        var opener = _opener;

        await Dispatcher.InvokeAsync(
            () =>
            {
                if (_side.IsOpen || _give is { Side.IsOpen: true })
                {
                    return;
                }

                // A button in a tab is gone once the tab was drawn again.
                if (opener is { IsVisible: true, IsEnabled: true })
                {
                    opener.Focus();
                }
                else
                {
                    FocusTab();
                }
            },
            DispatcherPriority.Input);
    }

    private void SetEdit()
    {
        if (EditButton is not null)
        {
            EditButton.IsEnabled = _profile is not null && !_side.IsOpen && _give is not { Side.IsOpen: true };
        }
    }

    private void FocusTab()
    {
        _tabs.UpdateLayout();
        (_tabs.ItemContainerGenerator.ContainerFromItem(_tabs.SelectedItem) as UIElement)?.Focus();
    }

    private bool Asks(string heading, string message, string act, string keep) =>
        Ask?.Invoke(heading, message, act, keep) ?? ConfirmBox.Ask(Window.GetWindow(this), heading, message, act, keep);

    private Task RemoveSiblingAsync(StudentSummary sibling) => ConfirmAsync(
        $"Remove {sibling.Name}?",
        $"{sibling.Name} is then no longer a brother or sister of {_profile?.Student.FullName}, or of the others in this list. "
            + "The sibling discount changes in fees that are not billed yet.",
        "Remove",
        "Keep",
        () => new RemoveSiblingAction(_parts.Siblings).RunAsync(_user, _studentId, sibling.Id),
        $"{sibling.Name} was removed from the brothers and sisters.");

    private Task UndoOptOutAsync(StudentOptOut optOut) => ConfirmAsync(
        $"Charge {optOut.FeeType} again?",
        "The student owes this fee again, from the month or term that is running now.",
        "Undo opt-out",
        "Keep opt-out",
        () => new OptOutAction(_parts.Charges).UndoAsync(_user, _studentId, optOut.FeeTypeId),
        $"The student pays {optOut.FeeType} again.");

    // A change that needs no form, only a yes.
    private async Task ConfirmAsync(
        string heading, string message, string act, string keep, Func<Task<Result>> change, string doneText)
    {
        if (_busy || !CloseDrawers() || _stale || !Asks(heading, message, act, keep))
        {
            return;
        }

        _done.Text = _problem.Text = string.Empty;
        _busy = true;
        _body.IsEnabled = false;

        try
        {
            var changed = await change();
            await LoadAsync();

            if (changed.IsSuccess)
            {
                _done.Text = doneText;
            }
            else
            {
                _problem.Text = changed.Error!.Message;
            }
        }
        finally
        {
            _busy = false;
            _body.IsEnabled = _profile is not null;
            FocusTab();
        }
    }

    private async Task ViewAsync(Button opener, StudentDocument document)
    {
        if (_busy || !CloseDrawers() || await ReadDocumentAsync(document) is not { } file)
        {
            return;
        }

        if (Pictures.From(file.Content) is not { } picture)
        {
            _problem.Text = "This picture cannot be shown. Save a copy and open it with another program.";
            return;
        }

        _opener = opener;
        _viewed = file;
        _side.Title = document.Title;
        _side.Content = new Image { Source = picture, Stretch = System.Windows.Media.Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        _side.Buttons = _copy;
        _side.IsOpen = true;
        SetEdit();
        await Dispatcher.InvokeAsync(() => _copy.Focus(), DispatcherPriority.Background);
    }

    private async Task CopyAsync(StudentDocument document)
    {
        if (!_busy && await ReadDocumentAsync(document) is { } file)
        {
            Copy(file);
        }
    }

    private async Task<DocumentContent?> ReadDocumentAsync(StudentDocument document)
    {
        _done.Text = _problem.Text = string.Empty;
        var read = await new ReadDocumentAction(_parts.Queries).RunAsync(_user, _studentId, document.Id);

        if (read.IsSuccess)
        {
            return read.Value;
        }

        _problem.Text = read.Error!.Message;
        return null;
    }

    private void Copy(DocumentContent file)
    {
        _done.Text = _problem.Text = string.Empty;
        var name = string.Concat(file.FileName.Split(Path.GetInvalidFileNameChars()));

        if (ChoosePlace(name) is not { } path)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(path, file.Content);
            _done.Text = "The copy was saved.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _problem.Text = "The copy could not be saved there. Choose another folder and try again.";
        }
    }

    private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
}
