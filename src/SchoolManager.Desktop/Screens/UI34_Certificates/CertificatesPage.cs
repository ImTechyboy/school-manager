using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI34_Certificates;

/// <summary>
/// UI-34: choose a student and the kind of certificate and fill in the details (the Issue tab), and the list of every
/// certificate issued, with Print duplicate and Cancel (the Issued tab). The details are the ones of the profile's
/// Certificates tab: both use the same form and the same actions.
/// </summary>
public sealed class CertificatesPage : UserControl
{
    private const int MostFound = 20;

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly SegmentedChoice _tabs = new() { Name = "CertificateTabs" };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly MessageBar _message = new() { Margin = new Thickness(0, 0, 0, 8), Kind = MessageKind.Success };
    private readonly TextBox _find = FormParts.Box(longest: 100);
    private readonly StackPanel _found = new();
    private readonly StackPanel _issue = new();
    private readonly StackPanel _issued = new();
    private bool _busy;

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
        var page = new DockPanel();
        var title = FormParts.Text("Certificates", "PageTitle", 8);
        

        foreach (var part in new UIElement[] { title, _message, _tabs })
        {
            DockPanel.SetDock(part, Dock.Top);
            page.Children.Add(part);
        }

        page.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = page;
        _tabs.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _tabs.ItemsSource = tabs;
        _tabs.SelectionChanged += async (_, _) => await ShowAsync();
        _tabs.SelectedItem = tabs[0];
        BuildIssue();
        Loaded += async (_, _) => await ShowAsync();
    }

    /// <summary>The text of the tab that is open, for the checks.</summary>
    public string Tab => (string)_tabs.SelectedItem;

    private async Task ShowAsync()
    {
        if (_tabs.SelectedItem is not string tab)
        {
            return;
        }

        _message.Text = string.Empty;

        if (tab == "Issue")
        {
            _body.Content = _issue;
            return;
        }

        _body.Content = _issued;
        await LoadIssuedAsync();
    }

    // ---- Issue ----

    private void BuildIssue()
    {
        _find.Name = "FindStudent";
        _issue.Children.Add(FormParts.Text(
            "Find the student by name, admission number or phone, and choose one. A Transfer Certificate also marks the student as left.",
            "Label", 8));
        var search = FormParts.Button("Find", "SecondButton", async () => await FindAsync());
        search.Name = "FindButton";
        DockPanel.SetDock(search, Dock.Right);
        search.Margin = new Thickness(8, 0, 0, 0);
        _issue.Children.Add(new DockPanel { Children = { search, _find }, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left });
        _issue.Children.Add(_found);
        _find.KeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                await FindAsync();
            }
        };
    }

    private async Task FindAsync()
    {
        _found.Children.Clear();
        _message.Text = string.Empty;
        var text = _find.Text.Trim();

        if (text.Length == 0)
        {
            ShowProblem("Type a name, an admission number or a phone number.");
            return;
        }

        // Students who left are found too: a Character certificate can be given to them.
        var read = await new ReadStudentsAction(_parts.Queries).RunAsync(_user, new StudentFilter(Status: null, Text: text));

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
            var choose = FormParts.Button("Choose", "SecondButton", async () => await ChooseAsync(row));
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
    }

    private async Task ChooseAsync(StudentRow row)
    {
        if (_busy)
        {
            return;
        }

        var profile = await new ReadProfileAction(_parts.Queries).RunAsync(_user, row.Id, quick: true);

        if (!profile.IsSuccess)
        {
            ShowProblem(profile.Error!.Message);
            return;
        }

        var form = new IssueCertificateForm(_parts, _user, profile.Value);
        ShowForm(_issue, $"Certificate for {row.Name}", form, onDone: async () =>
        {
            _issue.Children.Clear();
            BuildIssue();
            _found.Children.Clear();
            await Task.CompletedTask;
        });
    }

    // ---- Issued ----

    private async Task LoadIssuedAsync()
    {
        var read = await new ReadCertificatesAction(_parts.Certificates!).RunAsync(_user);
        _issued.Children.Clear();

        if (!read.IsSuccess)
        {
            ShowProblem(read.Error!.Message);
            return;
        }

        if (read.Value.Count == 0)
        {
            _issued.Children.Add(FormParts.Text("No certificates have been issued yet.", below: 12));
            return;
        }

        foreach (var certificate in read.Value)
        {
            _issued.Children.Add(IssuedLine(certificate));
        }
    }

    private Border IssuedLine(IssuedCertificate certificate)
    {
        var print = certificate.Print;
        var buttons = FormParts.Row();
        buttons.VerticalAlignment = VerticalAlignment.Center;

        if (!certificate.IsCancelled)
        {
            var duplicate = FormParts.Button("Print duplicate", "SecondButton", async () => await PrintAsync(certificate));
            System.Windows.Automation.AutomationProperties.SetName(duplicate, $"Print duplicate of {print.Number}");
            buttons.Children.Add(duplicate);

            if (RolePermissions.For(_user.Role, CertificateRules.Cancel) == Grant.Yes)
            {
                var cancel = FormParts.Button("Cancel", "QuietButton", () => AskCancel(certificate));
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

    private void AskCancel(IssuedCertificate certificate)
    {
        var form = new CancelCertificateForm(_parts, _user, certificate);
        ShowForm(_issued, "Cancel certificate", form, onDone: LoadIssuedAsync);
    }

    // ---- The form of the two tabs, in the page and not in a drawer ----

    private void ShowForm(StackPanel into, string heading, StudentForm form, Func<Task> onDone)
    {
        var previous = _body.Content;
        var buttons = FormParts.Row();
        var save = FormParts.Button(form.SaveText, "MainButton", () => { });
        save.Name = "SaveForm";
        var back = FormParts.Button("Back", "QuietButton", () => _body.Content = previous);
        back.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(back);
        var shown = new StackPanel { MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        shown.Children.Add(FormParts.Text(heading, "SectionTitle", 8));
        shown.Children.Add(form);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        shown.Children.Add(buttons);
        _body.Content = shown;
        _message.Text = string.Empty;

        save.Click += async (_, _) =>
        {
            if (_busy || !form.Check())
            {
                return;
            }

            _busy = true;
            form.IsEnabled = false;

            try
            {
                var saved = await form.SaveAsync();

                if (saved.IsSuccess)
                {
                    _message.Kind = MessageKind.Success;
                    _message.Text = form.DoneText;
                    _body.Content = into;
                    await onDone();
                    return;
                }

                form.Refuse(saved.Error!.Message);
            }
            finally
            {
                _busy = false;
                form.IsEnabled = true;
            }
        };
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
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), MaxWidth = 800,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        line.SetResourceReference(Border.BackgroundProperty, "Surface");
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        return line;
    }
}
