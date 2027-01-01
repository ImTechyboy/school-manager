using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI12_Admission;

/// <summary>
/// UI-12: the form, the warning about a possible duplicate, and what is said after saving. While the
/// user types, it looks for the same student, for brothers and sisters, and for the fees.
/// </summary>
public sealed class AdmissionView : UserControl, IUnsavedWork, IFitsNarrow
{
    private const int MostDuplicates = 3;

    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(300);

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly Button _save;
    private readonly Button _back;
    private readonly TextBlock _title = FormParts.Text("New admission", "PageTitle");
    private readonly StackPanel _found = new();
    private readonly Border _warning;
    private readonly ScrollViewer _body = new() { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly HashSet<long> _accepted = [];

    private AdmissionForm? _form;
    private IReadOnlyList<Duplicate> _duplicates = [];
    private long? _admitted;
    private bool _busy;
    private bool _saveWaits;
    private bool _numberShown;
    private string? _planned;
    private string? _phones;
    private string? _searched;
    private int _asked;
    private int _looking;

    public AdmissionView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _save = FormParts.Button("Save", "MainButton", async () => await SaveAsync());
        _save.Name = "SaveAdmission";
        _save.IsEnabled = false;
        _back = FormParts.Button("Back to students", "QuietButton", GoBack);
        _back.Name = "ToList";

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(_back, Dock.Right);
        head.Children.Add(_back);
        head.Children.Add(_title);

        // Above the part that scrolls, so that it is seen wherever the user is typing.
        _warning = new Border
        {
            Name = "DuplicateWarning",
            Child = _found,
            Padding = new Thickness(16, 12, 16, 8),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 12),
            Visibility = Visibility.Collapsed,
        };
        _warning.SetResourceReference(Border.BackgroundProperty, "WarningSoft");
        AutomationProperties.SetLiveSetting(_warning, AutomationLiveSetting.Polite);

        var page = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_warning, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(_warning);
        page.Children.Add(_body);
        Content = page;

        _typing.Tick += async (_, _) => await LookAsync();
        Loaded += OnLoaded;
        Unloaded += (_, _) => _typing.Stop();
    }

    /// <summary>Gives the student who was just admitted, or null.</summary>
    public event EventHandler<long?>? BackAsked;

    /// <summary>The user wants to see a possible duplicate. The form waits.</summary>
    public event EventHandler<long>? DuplicateAsked;

    /// <summary>The user wants to see the student who was just admitted.</summary>
    public event EventHandler<long>? ProfileAsked;

    public event EventHandler<long>? CollectAsked;

    public event EventHandler? MainButtonChanged;

    /// <summary>The admission form fits a window down to 540 wide: the boxes stand in fewer columns, and the fees use the room there is (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>Null once the student is saved.</summary>
    public Button? MainButton => _admitted is null ? _save : null;

    /// <summary>Null until the sections are read, and once the student is saved.</summary>
    public AdmissionForm? Form => _form;

    public bool HasUnsavedWork => _busy || _form is { HasChanges: true };

    /// <summary>Everything that belongs to what was typed is on the screen.</summary>
    public bool IsReady => _form is not null && !_busy && !_typing.IsEnabled && _looking == 0;

    /// <summary>Asks for a file to open, given the kinds. Replaced only by checks.</summary>
    public Func<string, string?> ChooseFile { get; set; } = kinds =>
    {
        var box = new OpenFileDialog { Filter = kinds };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Asks before typed work is lost. Replaced only by checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_form is null && _admitted is null)
        {
            await StartAsync();
        }
        else if (_form is not null)
        {
            // Back from the profile of a possible duplicate, which may have been changed there.
            _planned = _phones = _searched = null;
            _saveWaits = false;
            await LookAsync();
            (Below<Button>(_found) ?? _save).Focus();
        }
    }

    private async Task<IReadOnlyList<(long Id, string Text)>?> BusStopsAsync()
    {
        if (_parts.Transport is not { } transport || RolePermissions.For(_user.Role, TransportRules.Change) == Grant.No)
        {
            return null;
        }

        var routes = await new ReadRoutesAction(transport).RunAsync(_user);
        var choices = new List<(long, string)>();

        foreach (var route in routes.IsSuccess ? routes.Value.Where(one => one.Active) : [])
        {
            var stops = await new ReadStopsAction(transport).RunAsync(_user, route.Id);
            choices.AddRange((stops.IsSuccess ? stops.Value : []).Where(stop => stop.Active).Select(stop => (stop.Id, $"{route.Name}, {stop.Name}")));
        }

        return choices;
    }

    private async Task StartAsync()
    {
        _save.IsEnabled = false;
        var reading = new ReadStudentsAction(_parts.Queries).SectionsAsync(_user);

        // Nothing is said about a short wait (UI_GUIDE.md section 6).
        if (await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading)
        {
            _body.Content = FormParts.Text("Loading the classes...");
        }

        var sections = await reading;

        if (!sections.IsSuccess)
        {
            _body.Content = Problem(sections.Error!.Message, async () => await StartAsync());
            return;
        }

        // The houses of the school, if the school has the box (TASK-087).
        IReadOnlyList<HouseChoice>? houses = null;

        if (_parts.Houses is { } store)
        {
            var read = await new ReadHouseChoicesAction(store).RunAsync(_user, null);

            if (!read.IsSuccess)
            {
                _body.Content = Problem(read.Error!.Message, async () => await StartAsync());
                return;
            }

            houses = read.Value;
        }

        // The bus stops, for whoever may give them: the principal and an admin (TASK-072).
        var stops = await BusStopsAsync();
        var form = new AdmissionForm(_parts, _user, sections.Value, houses, stops) { ChooseFile = kinds => ChooseFile(kinds) };
        form.Changed += (_, _) =>
        {
            _typing.Stop();
            _typing.Start();
        };
        _form = form;
        _planned = _phones = _searched = null;
        _numberShown = false;
        _body.Content = form;
        _body.ScrollToTop();
        _save.IsEnabled = true;
        _body.UpdateLayout();
        form.FocusFirst();
        await LookAsync();
    }

    // Asks only about what has changed since the last time.
    private async Task LookAsync()
    {
        _typing.Stop();

        if (_form is not { } form || _busy)
        {
            return;
        }

        var asked = ++_asked;
        _looking++;

        try
        {
            // The brothers and sisters are found first, because they change the fees.
            await FindSiblingsAsync(form, asked);
            await ShowFeesAsync(form, asked);
            await FindDuplicatesAsync(form, asked);
        }
        finally
        {
            _looking--;
        }
    }

    // The user typed again, or saved, while the data was read.
    private bool IsLate(AdmissionForm form, int asked) => asked != _asked || form != _form || _busy;

    private async Task FindSiblingsAsync(AdmissionForm form, int asked)
    {
        var phones = form.Phones;
        var key = string.Join(' ', phones);

        if (key == _phones || IsLate(form, asked))
        {
            return;
        }

        var found = phones.Count == 0
            ? Result.Success<IReadOnlyList<StudentSummary>>([])
            : await new FindDuplicates(_parts.Store).SiblingsAsync(_user, phones);

        // If it could not be read, the fees below say so, and the next look tries again.
        if (!IsLate(form, asked) && found.IsSuccess)
        {
            _phones = key;
            form.ShowSiblings(found.Value, phones.Count > 0);
        }
    }

    private async Task ShowFeesAsync(AdmissionForm form, int asked)
    {
        var plan = form.Plan;
        var key = $"{plan.ClassSectionId}|{plan.AdmissionDate}|{plan.DateOfBirth}|{string.Join(' ', plan.SiblingIds)}";

        if (key == _planned || IsLate(form, asked))
        {
            return;
        }

        _planned = null;

        if (plan.ClassSectionId is null)
        {
            // Gone at once, also when nothing more is read below (BUG-235).
            form.ShowFeesStart(null);
            form.ShowFees(FormParts.Text("Choose a class and section to see the year's fees."));

            if (_numberShown)
            {
                _planned = key;
                return;
            }
        }

        var reading = new PreviewAdmissionAction(_parts.Store).RunAsync(_user, plan);

        if (await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading && !IsLate(form, asked))
        {
            form.ShowFees(FormParts.Text("Working out the fees..."));
        }

        var shown = await reading;

        if (IsLate(form, asked))
        {
            return;
        }

        if (!shown.IsSuccess)
        {
            form.ShowFeesStart(null);
            form.ShowFees(Problem(shown.Error!.Message, async () =>
            {
                _planned = _phones = null;
                await LookAsync();
            }));
            return;
        }

        _planned = key;
        _numberShown = true;
        form.ShowNumber(shown.Value);

        if (plan.ClassSectionId is not null)
        {
            form.ShowFees(Fees(shown.Value));
        }
    }

    private async Task FindDuplicatesAsync(AdmissionForm form, int asked)
    {
        var search = form.Search;
        var key = SearchKey(form);

        if (key == _searched || IsLate(form, asked))
        {
            return;
        }

        var found = await new FindDuplicates(_parts.Store).RunAsync(_user, search);

        if (!IsLate(form, asked) && found.IsSuccess)
        {
            _searched = key;
            _saveWaits = false;
            Warn(found.Value);
        }
    }

    private static string SearchKey(AdmissionForm form)
    {
        var search = form.Search;
        return string.Join('|', search.Name, search.NameHindi, search.DateOfBirth, string.Join(' ', form.Phones), search.SrnApaarId);
    }

    private void Warn(IReadOnlyList<Duplicate> found)
    {
        // Those that staff said are someone else are not shown again.
        _duplicates = found.Any(one => !_accepted.Contains(one.Student.Id)) ? found : [];
        _found.Children.Clear();
        _warning.Visibility = _duplicates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_duplicates.Count == 0)
        {
            return;
        }

        var heading = FormParts.Text(
            _duplicates.Count == 1 ? "This student may be in the app already" : "These students may be the same one", "SectionTitle", 4);
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        _found.Children.Add(heading);

        foreach (var one in _duplicates.Take(MostDuplicates))
        {
            var open = FormParts.Button("Open", "SecondButton", () => DuplicateAsked?.Invoke(this, one.Student.Id));
            open.Name = "OpenDuplicate";
            open.Margin = new Thickness(12, 0, 0, 0);
            open.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(open, $"Open {one.Student.Name}");
            var words = FormParts.Text($"{AdmissionForm.Describe(one.Student)}. {Why(one)}");
            words.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            row.Children.Add(words);
            _found.Children.Add(row);
        }

        if (_duplicates.Count > MostDuplicates)
        {
            _found.Children.Add(FormParts.Text($"And {IndianFormat.Count(_duplicates.Count - MostDuplicates)} more.", below: 4));
        }

        var goOn = FormParts.Button("Continue anyway", "SecondButton", async () => await ContinueAsync());
        goOn.Name = "ContinueAnyway";
        goOn.HorizontalAlignment = HorizontalAlignment.Right;
        goOn.Margin = new Thickness(0, 4, 0, 4);
        _found.Children.Add(goOn);
    }

    private static string Why(Duplicate one) => string.Join(" ", one.Reasons.Select(reason => reason switch
    {
        DuplicateReason.SameNameAndBirthDate => "Same name and date of birth.",
        DuplicateReason.SamePhoneAndFirstName => "Same phone number and first name.",
        _ => "Same SRN or APAAR ID.",
    }));

    // Pressed after Save, it saves. Pressed while typing, it only puts the warning away.
    private async Task ContinueAsync()
    {
        if (_busy)
        {
            return;
        }

        var save = _saveWaits;
        _accepted.UnionWith(_duplicates.Select(one => one.Student.Id));
        _saveWaits = false;
        Warn([]);

        // The button with the keyboard is gone, and saving may be refused.
        _save.Focus();

        if (save)
        {
            await SaveAsync();
        }
    }

    private async Task SaveAsync()
    {
        if (_busy || _form is not { } form || !form.Check())
        {
            return;
        }

        _busy = true;
        _typing.Stop();
        var box = Window.GetWindow(this) is { } window
            && FocusManager.GetFocusedElement(window) is FrameworkElement focused && form.IsAncestorOf(focused)
                ? focused
                : null;

        // The boxes are off while the app saves (DEC-52). A second press of the button does nothing.
        form.IsEnabled = _warning.IsEnabled = _back.IsEnabled = false;

        try
        {
            form.ContinueAnyway = false;
            var saved = await form.SaveAsync();

            // Every one of them was seen already.
            if (form.Outcome is { StudentId: null } first && first.Duplicates.All(one => _accepted.Contains(one.Student.Id)))
            {
                form.ContinueAnyway = true;
                saved = await form.SaveAsync();
            }

            if (!saved.IsSuccess)
            {
                form.Refuse(saved.Error!.Message);
            }
            else if (form.Outcome!.StudentId is { } id)
            {
                Finish(form, id, form.Outcome.AdmissionNo!);
            }
            else
            {
                // These are the answer to what is typed now, so it is not asked again while Save waits.
                _saveWaits = true;
                _searched = SearchKey(form);
                Warn(form.Outcome.Duplicates);
            }
        }
        finally
        {
            _busy = false;
            form.IsEnabled = _warning.IsEnabled = _back.IsEnabled = true;
        }

        if (_admitted is not null)
        {
            Below<Button>(_body)?.Focus();
        }
        else if (_saveWaits)
        {
            _warning.UpdateLayout();
            Below<Button>(_found)?.Focus();
        }
        else if (!form.FocusFirstError() && box is not null)
        {
            KeyboardPlace.Return(box, box);
        }

        // Whatever was typed just before Save was not looked at yet, such as a brother or sister.
        if (_form is not null)
        {
            await LookAsync();
        }
    }

    private void Finish(AdmissionForm form, long id, string admissionNo)
    {
        _admitted = id;
        _form = null;
        Warn([]);
        _title.Text = "Student admitted";
        var done = new StackPanel();
        done.Children.Add(FormParts.Text($"{form.StudentName} was admitted to {form.ClassName}.", below: 12));
        FormParts.Facts(done, ("Admission number", admissionNo));
        var open = FormParts.Button("Open profile", "MainButton", () => ProfileAsked?.Invoke(this, id));
        open.Name = "OpenAdmitted";
        var collect = FormParts.Button("Collect fee", "SecondButton", () => CollectAsked?.Invoke(this, id));
        collect.Name = "CollectFee";
        collect.Margin = new Thickness(8, 0, 0, 0);
        collect.Visibility = StudentsPage.MayCollect(_user) ? Visibility.Visible : Visibility.Collapsed;
        var another = FormParts.Button("Add another", "SecondButton", async () => await AgainAsync());
        another.Name = "AddAnother";
        another.Margin = new Thickness(8, 0, 0, 0);
        var buttons = FormParts.Row(open, collect, another);
        buttons.Margin = new Thickness(0, 8, 0, 0);
        done.Children.Add(buttons);
        var card = FormParts.Card("The student and the fees are saved", done);
        card.VerticalAlignment = VerticalAlignment.Top;
        _body.Content = card;
        _body.ScrollToTop();
        _body.UpdateLayout();
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task AgainAsync()
    {
        _admitted = null;
        _accepted.Clear();
        _title.Text = "New admission";
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
        await StartAsync();
    }

    private void GoBack()
    {
        if (_busy || (HasUnsavedWork && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))()))
        {
            return;
        }

        BackAsked?.Invoke(this, _admitted);
    }

    // One line for each fee type, because a year of monthly fees would be a long list.
    private static UIElement Fees(AdmissionPreview shown)
    {
        if (!shown.HasFeePlan)
        {
            var none = FormParts.Text(
                "No fees are set for this class yet. You can still admit the student. The fees are added when the class's amounts are saved in Settings.");
            none.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            return none;
        }

        if (shown.Fees.Count == 0)
        {
            return FormParts.Text("This student has no fees to pay this year.");
        }

        var rows = new Grid();
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        void Add(string name, string when, string amount, string style = "Body")
        {
            rows.RowDefinitions.Add(new RowDefinition());
            var parts = new[] { FormParts.Text(name, style, 6), FormParts.Text(when, "Label", 6), FormParts.Text(amount, "Number", 6) };

            for (var i = 0; i < parts.Length; i++)
            {
                Grid.SetRow(parts[i], rows.RowDefinitions.Count - 1);
                Grid.SetColumn(parts[i], i);
                parts[i].VerticalAlignment = VerticalAlignment.Center;
                rows.Children.Add(parts[i]);
            }

            parts[2].HorizontalAlignment = HorizontalAlignment.Right;
        }

        foreach (var type in shown.Fees.GroupBy(fee => fee.FeeType))
        {
            var fees = type.ToList();
            Add(
                type.Key,
                fees.Count == 1 ? $"Due on {IndianFormat.Date(fees[0].DueOn)}" : $"{IndianFormat.Count(fees.Count)} payments, {fees[0].Period} to {fees[^1].Period}",
                IndianFormat.Rupees(Sum(fees)));
        }

        Add("Total for this year", string.Empty, IndianFormat.Rupees(Sum(shown.Fees)), "SectionTitle");
        var card = new StackPanel();
        card.Children.Add(new UpTo { Most = 600, HorizontalAlignment = HorizontalAlignment.Left, Child = rows });
        var discount = shown.Fees.Aggregate(Money.Zero, (sum, fee) => sum + fee.SiblingDiscount);

        if (discount > Money.Zero)
        {
            card.Children.Add(FormParts.Text($"{IndianFormat.Rupees(discount)} sibling discount is already taken off.", "Label", 4));
        }

        var first = shown.Fees.Min(fee => fee.DueOn);
        card.Children.Add(FormParts.Text(
            $"First due date: {IndianFormat.Date(first)}, {IndianFormat.Rupees(Sum(shown.Fees.Where(fee => fee.DueOn == first)))}"));
        return card;
    }

    private static Money Sum(IEnumerable<PlannedCharge> fees) => fees.Aggregate(Money.Zero, (sum, fee) => sum + fee.Amount);

    private static StackPanel Problem(string message, Action again)
    {
        var part = new StackPanel();
        part.Children.Add(new MessageBar { Kind = MessageKind.Problem, Text = message, Margin = new Thickness(0, 0, 0, 8) });
        var button = FormParts.Button("Try again", "SecondButton", again);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        part.Children.Add(button);
        return part;
    }

    private static T? Below<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if ((child as T ?? Below<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
