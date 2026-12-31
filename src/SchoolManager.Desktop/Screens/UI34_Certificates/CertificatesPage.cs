using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Desktop.Screens.UI35_IdCards;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI34_Certificates;

/// <summary>
/// UI-34 (pattern Report): choose a student and the kind of certificate and fill in the details, with a preview of
/// what will be printed beside them (the Issue tab); and the list of every certificate issued, with Print duplicate
/// and Cancel (the Issued tab). Both tabs use the actions and forms of the profile's Certificates tab.
/// </summary>
public sealed class CertificatesPage : UserControl, IUnsavedWork
{
    private const int MostFound = 20;
    private const int MostIssued = 50;
    private const double FormWidth = 520;

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly SegmentedChoice _tabs = new() { Name = "CertificateTabs" };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly MessageBar _message = new() { KeepsInView = true, Margin = new Thickness(0, 0, 0, 8), Kind = MessageKind.Success };
    private readonly TextBox _find = FormParts.Box(longest: 100);
    private readonly Button _findButton;
    private readonly StackPanel _found = new();
    private readonly StackPanel _issue = new();
    private readonly TextBox _findIssued = FormParts.Box(longest: 100);
    private readonly StackPanel _issuedList = new();
    private readonly StackPanel _issued = new();
    private LookView? _look;
    private IdCardsView? _idCards;
    private IReadOnlyList<IssuedCertificate> _all = [];
    private StudentForm? _form;
    private UIElement? _formHome;
    private UIElement? _formOpener;
    private bool _busy;
    private Action? _next;
    private bool _loaded = true;
    private bool _changingTab;

    public CertificatesPage(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        var tabs = new List<string>();

        if (RolePermissions.For(user.Role, CertificateRules.Issue) != Grant.No)
        {
            tabs.Add("Issue");
        }

        tabs.Add("Issued");

        if (parts.HasLook && RolePermissions.For(user.Role, CertificateLookRules.Change) == Grant.Yes)
        {
            tabs.Add("Look");
        }

        if (parts.HasIdCards)
        {
            tabs.Add("ID cards");
        }
        _findButton = FormParts.Button("Find", "SecondButton", () => _ = FindAsync());
        var page = new DockPanel();

        foreach (var part in new UIElement[] { _message, _tabs })
        {
            DockPanel.SetDock(part, Dock.Top);
            page.Children.Add(part);
        }

        page.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = page;
        _tabs.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _tabs.ItemMinWidth = 100;
        _tabs.ItemsSource = tabs;
        BuildIssue();
        BuildIssued();
        _tabs.SelectedItem = tabs[0];
        _tabs.SelectionChanged += async (_, e) => await TabChangedAsync(e);
        Loaded += async (_, _) =>
        {
            await ShowAsync();
            FocusStart();
        };
    }

    /// <summary>The text of the tab that is open, for the checks.</summary>
    public string Tab => (string)_tabs.SelectedItem;

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave { get; set; } = ConfirmBox.LeaveWithoutSaving;

    bool IUnsavedWork.HasUnsavedWork => _form is { HasChanges: true } || _look is { HasChanges: true };

    // ---- Tabs ----

    private async Task TabChangedAsync(SelectionChangedEventArgs e)
    {
        if (_changingTab)
        {
            return;
        }

        // The form that is open asks first. Keeping it puts the tab back (BUG-396).
        if ((_form is { HasChanges: true } || _look is { HasChanges: true }) && !AskToLeave(Window.GetWindow(this)))
        {
            _changingTab = true;
            _tabs.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : _tabs.SelectedItem;
            _changingTab = false;
            return;
        }

        _form = null;
        _look?.Discard();
        await ShowAsync();
        FocusStart();
    }

    private async Task ShowAsync()
    {
        if (_tabs.SelectedItem is not string tab)
        {
            return;
        }

        _message.Text = string.Empty;
        _form = null;

        if (tab == "Issue")
        {
            _body.Content = _issue;
            return;
        }

        if (tab == "Look")
        {
            _look ??= new LookView(_parts, _user);
            _body.Content = _look;
            return;
        }

        if (tab == "ID cards")
        {
            _idCards ??= new IdCardsView(_parts, _user);
            _body.Content = _idCards;
            return;
        }

        _body.Content = _issued;
        await LoadIssuedAsync();
    }

    // The keyboard goes to the first thing to do on the tab (DEC-48).
    private void FocusStart() => Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusStartNow);

    private void FocusStartNow()
    {
        if (_form is not null)
        {
            _form.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
        else if (Tab == "Look")
        {
            _look?.FocusStart();
        }
        else if (Tab == "ID cards")
        {
            _idCards?.FocusStart();
        }
        else
        {
            (Tab == "Issue" ? _find : _findIssued).Focus();
        }
    }

    // The page is off while it works. The keyboard goes back to where it was, or where the work says (DEC-48).
    private async Task WorkAsync(Func<Task> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        var had = Keyboard.FocusedElement as UIElement;
        _next = null;
        _tabs.IsEnabled = false;
        _body.IsEnabled = false;

        try
        {
            await work();
        }
        catch (Exception problem) when (problem is not OutOfMemoryException)
        {
            // A button never fails without a word (BUG-416).
            ShowProblem("Something went wrong. Please try again.");
            System.Diagnostics.Debug.WriteLine(problem.GetType().Name);
        }
        finally
        {
            _busy = false;
            _tabs.IsEnabled = true;
            _body.IsEnabled = true;
            var next = _next ?? (() =>
            {
                if (had is { IsVisible: true, IsEnabled: true })
                {
                    had.Focus();
                }
                else
                {
                    FocusStartNow();
                }
            });
            _next = null;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, next);
        }
    }

    // ---- Issue ----

    private void BuildIssue()
    {
        _find.Name = "FindStudent";
        _find.Width = 400;
        _findButton.Name = "FindButton";
        _findButton.Margin = new Thickness(8, 0, 0, 0);
        _issue.Children.Add(FormParts.Text(
            "Find the student by name, admission number or phone, and choose one. A Transfer Certificate also marks the student as left.",
            "Label", 8));
        _issue.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left,
            Children = { _find, _findButton },
        });
        _issue.Children.Add(_found);
        _find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = FindAsync();
            }
        };
    }

    private Task FindAsync() => WorkAsync(async () =>
    {
        _message.Text = string.Empty;
        var text = _find.Text.Trim();

        if (text.Length == 0)
        {
            _found.Children.Clear();
            ShowProblem("Type a name, an admission number or a phone number.");
            _next = () => _find.Focus();
            return;
        }

        // Students who left are found too: a Character certificate can be given to them.
        var read = await new ReadStudentsAction(_parts.Queries).RunAsync(_user, new StudentFilter(Status: null, Text: text));

        // Cleared after the reading, so that the list is never shown twice (BUG-402).
        _found.Children.Clear();

        _next = () => _find.Focus();

        if (!read.IsSuccess)
        {
            ShowProblem(read.Error!.Message);
            return;
        }

        if (read.Value.Rows.Count == 0)
        {
            _found.Children.Add(FormParts.Text("No student was found.", below: 8));
            return;
        }

        foreach (var row in read.Value.Rows.Take(MostFound))
        {
            var choose = FormParts.Button("Choose", "SecondButton", () => _ = ChooseAsync(row));
            System.Windows.Automation.AutomationProperties.SetName(choose, $"Choose {row.Name}, admission no. {row.AdmissionNo}");
            DockPanel.SetDock(choose, Dock.Right);
            var words = new StackPanel();
            words.Children.Add(FormParts.Text($"{row.Name}  ·  Admission no. {row.AdmissionNo}"));
            words.Children.Add(FormParts.Text(
                $"{row.ClassName}{(row.Status == StudentStatus.Active ? string.Empty : $"  ·  {StudentWords.Of(row.Status)}")}", "Label"));
            _found.Children.Add(Card(new DockPanel { Children = { choose, words } }));
        }

        if (read.Value.Rows.Count > MostFound)
        {
            _found.Children.Add(FormParts.Text($"Only the first {MostFound} are shown. Type more of the name.", "Label"));
        }

        // The keyboard goes to the first Choose.
        _next = () => GalleryFirst(_found)?.Focus();
    });

    private static Button? GalleryFirst(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);

            if (child is Button button || (button = GalleryFirst(child)!) is not null)
            {
                return button;
            }
        }

        return null;
    }

    private Task ChooseAsync(StudentRow row) => WorkAsync(async () =>
    {
        var profile = await new ReadProfileAction(_parts.Queries).RunAsync(_user, row.Id, quick: true);

        if (!profile.IsSuccess)
        {
            ShowProblem(profile.Error!.Message);
            return;
        }

        // The fees are read off the screen's thread.
        var fees = await Task.Run(() => _parts.Certificates!.ReadStudent(row.Id, _user));
        var form = new IssueCertificateForm(_parts, _user, profile.Value, fees);
        ShowForm(_issue, $"Certificate for {row.Name}", form, preview: true, onDone: () =>
        {
            _found.Children.Clear();
            _find.Text = string.Empty;
            return Task.CompletedTask;
        });
    });

    // ---- Issued ----

    private void BuildIssued()
    {
        _findIssued.Name = "FindIssued";
        _findIssued.Width = 400;
        _findIssued.TextChanged += (_, _) =>
        {
            _message.Text = _loaded ? string.Empty : _message.Text;
            ShowIssued();
        };
        _issued.Children.Add(FormParts.Text("Search by certificate number, student name or admission number.", "Label", 8));
        _findIssued.HorizontalAlignment = HorizontalAlignment.Left;
        _findIssued.Margin = new Thickness(0, 0, 0, 8);
        _issued.Children.Add(_findIssued);
        _issued.Children.Add(_issuedList);
    }

    private async Task LoadIssuedAsync()
    {
        var read = await new ReadCertificatesAction(_parts.Certificates!).RunAsync(_user);

        _loaded = read.IsSuccess;

        if (!read.IsSuccess)
        {
            _all = [];
            _issuedList.Children.Clear();
            ShowProblem(read.Error!.Message);
            var again = FormParts.Button("Try again", "SecondButton", () => _ = WorkAsync(async () =>
            {
                await LoadIssuedAsync();
                _next = () => _findIssued.Focus();
            }));
            again.Name = "TryAgain";
            again.HorizontalAlignment = HorizontalAlignment.Left;
            _issuedList.Children.Add(again);
            return;
        }

        _message.Text = string.Empty;
        _all = read.Value;
        ShowIssued();
    }

    private void ShowIssued()
    {
        // While the list could not be read, typing says nothing about it (BUG-422).
        if (!_loaded)
        {
            return;
        }

        _issuedList.Children.Clear();
        var text = _findIssued.Text.Trim();
        var shown = _all.Where(one => text.Length == 0
            || one.Print.Number.Contains(text, StringComparison.OrdinalIgnoreCase)
            || one.Print.Student.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
            || one.Print.Student.AdmissionNo.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

        if (shown.Count == 0)
        {
            _issuedList.Children.Add(FormParts.Text(
                _all.Count == 0 ? "No certificates have been issued yet." : "No certificate matches.", below: 12));
            return;
        }

        // Only the newest are drawn, so that a long list is quick (BUG-406).
        foreach (var certificate in shown.Take(MostIssued))
        {
            _issuedList.Children.Add(IssuedLine(certificate));
        }

        if (shown.Count > MostIssued)
        {
            _issuedList.Children.Add(FormParts.Text($"Showing the newest {MostIssued} of {shown.Count}. Type to narrow the list.", "Label"));
        }
    }

    private Border IssuedLine(IssuedCertificate certificate)
    {
        var print = certificate.Print;
        var buttons = FormParts.Row();
        buttons.VerticalAlignment = VerticalAlignment.Center;

        if (!certificate.IsCancelled)
        {
            var duplicate = FormParts.Button("Print duplicate", "SecondButton", () => _ = WorkAsync(() => PrintAsync(certificate)));
            System.Windows.Automation.AutomationProperties.SetName(duplicate, $"Print duplicate of {print.Number}");
            buttons.Children.Add(duplicate);

            if (RolePermissions.For(_user.Role, CertificateRules.Cancel) == Grant.Yes)
            {
                Button? cancel = null;
                cancel = FormParts.Button("Cancel", "QuietButton", () => AskCancel(certificate, cancel!));
                cancel.Margin = new Thickness(8, 0, 0, 0);
                System.Windows.Automation.AutomationProperties.SetName(cancel, $"Cancel certificate {print.Number}");
                buttons.Children.Add(cancel);
            }
        }

        DockPanel.SetDock(buttons, Dock.Right);
        var words = new StackPanel();
        words.Children.Add(FormParts.Text($"{CertificateWords.Of(print.Kind)}  ·  {print.Number}  ·  {print.Student.Name}"));
        words.Children.Add(FormParts.Text(
            $"Admission no. {print.Student.AdmissionNo}  ·  Issued on {IndianFormat.Date(print.IssuedOn)}"
            + (print.LeftOn is { } left ? $"  ·  Last day {IndianFormat.Date(left)}" : string.Empty)
            + (certificate.IsCancelled ? $"  ·  Cancelled: {certificate.CancelReason}" : string.Empty), "Label"));

        return Card(new DockPanel { Children = { buttons, words } });
    }

    private async Task PrintAsync(IssuedCertificate certificate)
    {
        var printed = await new PrintCertificateAction(_parts.Certificates!, _parts.Pc!, _parts.CertificatePaper!)
            .RunAsync(_user, certificate.Print, duplicate: true);
        var worked = printed is { IsSuccess: true, Value.Printed: true };
        _message.Kind = worked ? MessageKind.Success : MessageKind.Problem;
        _message.Text = worked
            ? $"Duplicate of {certificate.Print.Number} was sent to the printer."
            : printed.IsSuccess ? printed.Value.Message : printed.Error!.Message;
    }

    private void AskCancel(IssuedCertificate certificate, Button opener)
    {
        if (_busy)
        {
            return;
        }

        _formOpener = opener;
        ShowForm(_issued, "Cancel certificate", new CancelCertificateForm(_parts, _user, certificate), preview: false, onDone: LoadIssuedAsync);
    }

    // ---- The form of the two tabs, in the page and not in a drawer ----

    private void ShowForm(StackPanel into, string heading, StudentForm form, bool preview, Func<Task> onDone)
    {
        _formHome = into;
        _form = form;
        var buttons = FormParts.Row();
        var save = FormParts.Button(form.SaveText, "MainButton", () => { });
        save.Name = "SaveForm";
        var back = FormParts.Button("Back", "QuietButton", () => CloseForm(ask: true));
        back.Name = "BackFromForm";
        back.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(back);
        buttons.Margin = new Thickness(0, 8, 0, 0);

        // A form that cannot be saved (a clerk, fees owed) has its button off, and says why on its page.
        void Allow() => save.IsEnabled = form.CannotSave is null;
        form.Changed += (_, _) => Allow();
        Allow();

        var left = new StackPanel { Width = FormWidth, HorizontalAlignment = HorizontalAlignment.Left };
        left.Children.Add(FormParts.Text(heading, "SectionTitle", 8));
        left.Children.Add(form);
        left.Children.Add(buttons);

        var shown = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        shown.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shown.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        shown.Children.Add(left);

        if (preview && form is IssueCertificateForm issue)
        {
            var text = FormParts.Text(string.Empty);
            text.Foreground = System.Windows.Media.Brushes.Black;
            var paper = new Border
            {
                Padding = new Thickness(20), Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                BorderThickness = new Thickness(1), Child = text, Background = System.Windows.Media.Brushes.White,
                BorderBrush = System.Windows.Media.Brushes.Gray,
            };
            System.Windows.Automation.AutomationProperties.SetName(paper, "Preview of the certificate");
            var column = new StackPanel { Width = 360, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            paper.Margin = new Thickness(0);
            column.Children.Add(FormParts.Text("Preview", "SectionTitle", 8));
            column.Children.Add(paper);
            column.Children.Add(FormParts.Text(
                "The details only. The paper also has the school's heading, seal and signature.", "Label"));
            Grid.SetColumn(column, 1);
            shown.Children.Add(column);
            void Refresh() => text.Text = string.Join(Environment.NewLine, issue.PreviewLines());
            form.Changed += (_, _) => Refresh();
            Refresh();
        }

        _body.Content = shown;
        _message.Text = string.Empty;

        save.Click += (_, _) => _ = WorkAsync(async () =>
        {
            if (!form.Check())
            {
                _next = () => form.FocusFirstError();
                return;
            }

            form.IsEnabled = false;

            try
            {
                var saved = await form.SaveAsync();

                if (saved.IsSuccess)
                {
                    await onDone();
                    CloseForm(ask: false);
                    _next = FocusStartNow;
                    _message.Kind = MessageKind.Success;
                    _message.Text = form.DoneText;
                    return;
                }

                form.Refuse(saved.Error!.Message);
            }
            finally
            {
                form.IsEnabled = true;
            }

            // A refusal puts the cursor in the wrong box, or in the first one.
            _next = () =>
            {
                if (!form.FocusFirstError())
                {
                    form.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }
            };
        });

        FocusStart();
    }

    // Back: asks first if there is typed work. The keyboard goes back to what opened the form (DEC-48).
    private void CloseForm(bool ask)
    {
        if (_form is null)
        {
            return;
        }

        if (ask && _form.HasChanges && !AskToLeave(Window.GetWindow(this)))
        {
            return;
        }

        _form = null;
        _body.Content = _formHome;
        _formHome = null;

        if (_formOpener is { } opener && opener.IsVisible)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => opener.Focus());
        }
        else
        {
            FocusStart();
        }

        _formOpener = null;
    }

    private void ShowProblem(string text)
    {
        _message.Kind = MessageKind.Problem;
        _message.Text = text;
    }

    private static Border Card(UIElement child)
    {
        var line = new Border
        {
            Child = child, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Width = 760,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        line.SetResourceReference(Border.BackgroundProperty, "Surface");
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        return line;
    }
}
