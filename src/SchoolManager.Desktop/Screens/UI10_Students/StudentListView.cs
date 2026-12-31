using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI10_Students;

/// <summary>One line of the table.</summary>
public sealed record StudentLine(StudentRow Row)
{
    public string AdmissionNo => Row.AdmissionNo;

    public string Name => Row.Name;

    public string Class => Row.ClassName;

    public string Roll => Row.RollNo is { } number ? IndianFormat.Count(number) : string.Empty;

    public string Parent => Row.Parent ?? string.Empty;

    public string Phone => Row.Phone ?? string.Empty;

    public string Status => StudentWords.Of(Row.Status);

    public StatusKind Kind => StudentWords.KindOf(Row.Status);
}

/// <summary>
/// UI-10: the filters, the table, and a drawer with the main details of one student.
/// </summary>
public sealed class StudentListView : UserControl
{
    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(250);

    private readonly ReadStudentsAction _read;
    private readonly ReadProfileAction _profile;
    private readonly CurrentUser _user;
    private readonly ListPage _list = new() { EmptyText = "No students yet", LoadingText = "Loading students..." };
    private readonly ListTable _table = new();
    private readonly Drawer _side = new();
    private readonly ComboBox _class = FormParts.List([]);
    private readonly ComboBox _section = FormParts.List([]);
    private readonly ComboBox _status = FormParts.List([]);
    private readonly TextBox _name = FormParts.Box();
    private readonly Button _open;
    private readonly Button? _collect;
    private readonly ListExport? _export;
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly PagedRows<StudentLine> _rows = new PagedRows<StudentLine>([])
        .SortBy(nameof(StudentLine.AdmissionNo), line => StudentWords.Order(line.AdmissionNo))
        .SortBy(nameof(StudentLine.Name), line => line.Name)
        .SortBy(nameof(StudentLine.Class), line => line.Row.ClassOrder)
        .SortBy(nameof(StudentLine.Roll), line => line.Row.RollNo ?? long.MaxValue)
        .SortBy(nameof(StudentLine.Parent), line => line.Parent)
        .SortBy(nameof(StudentLine.Phone), line => line.Phone)
        .SortBy(nameof(StudentLine.Status), line => line.Status);

    private IReadOnlyList<SectionChoice>? _sections;
    private bool _filling;
    private int _asked;
    private StudentFilter _filter = new();
    private Task _latest = Task.CompletedTask;
    private long _shown;

    public StudentListView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _read = new ReadStudentsAction(parts.Queries);
        _profile = new ReadProfileAction(parts.Queries);
        _user = user;
        Focusable = false;
        _class.Name = "Class";
        _section.Name = "Section";
        _status.Name = "Status";
        _name.Name = "NameBox";

        var admission = FormParts.Column("Admission no.", nameof(StudentLine.AdmissionNo), 130, isShare: false);
        var name = FormParts.Column("Name", nameof(StudentLine.Name), 3, wraps: true);
        name.MinWidth = 120;
        var classColumn = FormParts.Column("Class", nameof(StudentLine.Class), 2, wraps: true);
        var roll = FormParts.Column("Roll no.", nameof(StudentLine.Roll), 90, isShare: false, isNumber: true);
        var parent = FormParts.Column("Parent", nameof(StudentLine.Parent), 2);
        var phone = FormParts.Column("Phone", nameof(StudentLine.Phone), 120, isShare: false);
        _table.Columns.Add(admission);
        _table.Columns.Add(name);
        _table.Columns.Add(classColumn);
        _table.Columns.Add(roll);
        _table.Columns.Add(parent);
        _table.Columns.Add(phone);
        _table.Columns.Add(FormParts.PillColumn("Status", nameof(StudentLine.Status), nameof(StudentLine.Kind), 130));

        // In a half-width window, or beside the open panel, these go first. The name, the class, the phone and the status stay,
        // and the rest is in the profile and in Excel and Print (Issue 253, DEC-155).
        _table.Spare.Add(roll);
        _table.Spare.Add(parent);
        _table.Spare.Add(admission);
        _table.Spare.Add(phone);
        _table.Source = _rows;
        _table.RowOpened += async (_, row) => await OpenAsync(((StudentLine)row).Row);

        _filling = true;
        _status.ItemsSource = new Pick<StudentStatus?>[]
        {
            new(StudentStatus.Active, StudentWords.Of(StudentStatus.Active)),
            new(StudentStatus.Left, StudentWords.Of(StudentStatus.Left)),
            new(StudentStatus.PassedOut, StudentWords.Of(StudentStatus.PassedOut)),
            new(null, "All"),
        };
        _status.SelectedIndex = 0;
        FillClasses();
        _filling = false;

        var filters = Filters();
        _list.Table = _table;
        _list.Source = _rows;
        _list.RetryClicked += async (_, _) => await LoadAsync();
        _list.ClearFiltersClicked += async (_, _) => await ClearAsync();
        _open = FormParts.Button("Open profile", "MainButton", OpenProfile);
        _open.Name = "OpenProfile";
        _side.Name = "Side";
        _side.Buttons = _open;

        if (StudentsPage.MayCollect(user))
        {
            _collect = FormParts.Button("Collect fee", "SecondButton", () =>
            {
                _side.IsOpen = false;
                CollectAsked?.Invoke(this, _shown);
            });
            _collect.Name = "CollectFee";
            _collect.Margin = new Thickness(0, 0, 8, 0);
            _side.Buttons = FormParts.Row(_collect, _open);
        }

        if (RolePermissions.For(user.Role, AdmitStudentAction.Permission) == Grant.Yes)
        {
            AdmitButton = FormParts.Button("New admission", "MainButton", AskAdmission);
            AdmitButton.Name = "NewAdmission";
            var first = FormParts.Button("Add student", "MainButton", AskAdmission);
            first.Name = "AddStudent";
            var fromExcel = FormParts.Button("Import from Excel", "SecondButton", AskImport);
            fromExcel.Name = "ImportFromExcel";
            fromExcel.Margin = new Thickness(8, 0, 0, 0);
            _list.EmptyActions = FormParts.Row(first, fromExcel);
            var import = FormParts.Button("Import", "SecondButton", AskImport);
            import.Name = "Import";
            _list.Actions = import;
        }

        var page = new Grid();
        page.Children.Add(_list);
        page.Children.Add(_side);

        if (parts.Reports is { } reports && RolePermissions.For(user.Role, StudentReportsAction.Permission) == Grant.Yes)
        {
            _export = new ListExport(_list, reports, user, _side, async () =>
            {
                await LatestAsync();
                return await reports.Maker.Students.ListAsync(_user, _filter, [.. _rows.All.Select(line => line.Row.Id)]);
            });
            page.Children.Add(_export.Drawer);
        }

        var above = _export?.Under(filters) ?? (UIElement)filters;
        _list.Filters = above;

        // The boxes above the list stay clear of an open panel, as the list does (Issue 253).
        _side.Beside = _table;
        _side.KeepClear((FrameworkElement)above);

        if (_export is not null)
        {
            _export.Drawer.Beside = _table;
            _export.Drawer.KeepClear((FrameworkElement)above);
        }

        Content = page;

        _class.SelectionChanged += async (_, _) =>
        {
            if (!_filling)
            {
                FillSections();
                await SearchAsync();
            }
        };
        _section.SelectionChanged += async (_, _) => await ChosenAsync();
        _status.SelectionChanged += async (_, _) => await ChosenAsync();
        _name.TextChanged += (_, _) =>
        {
            if (!_filling)
            {
                _typing.Stop();
                _typing.Start();
            }
        };
        _typing.Tick += async (_, _) => await SearchAsync();
        Loaded += OnFirstLoaded;
        Unloaded += (_, _) => _typing.Stop();
    }

    public event EventHandler<long>? ProfileAsked;

    public event EventHandler? AdmissionAsked;

    public event EventHandler<long>? CollectAsked;

    public event EventHandler? ImportAsked;

    /// <summary>The page's main button. Null for a role that may not admit students.</summary>
    public Button? AdmitButton { get; }

    /// <summary>Null for a role that may not export the list.</summary>
    public Button? PrintButton => _export?.PrintButton;

    /// <summary>Prints and saves the list. Null for a role that may not.</summary>
    public ListExport? Export => _export;

    /// <summary>Back from another page: the same page of the same list, with what changed.</summary>
    /// <param name="shown">The student to go to. Null for the one that was opened from here.</param>
    public async Task ReturnAsync(long? shown = null)
    {
        _shown = shown ?? _shown;

        // The page opened on another part, as after setup. The list is read when it is on the screen.
        if (_sections is null)
        {
            return;
        }

        var page = _rows.Page;
        await SearchAsync(page);

        if (_rows.Rows.Cast<StudentLine>().FirstOrDefault(line => line.Row.Id == _shown) is not { } line)
        {
            _name.Focus();
            return;
        }

        _table.SelectedItem = line;
        _table.UpdateLayout();
        _table.ScrollIntoView(line);
        _table.UpdateLayout();
        (_table.ItemContainerGenerator.ContainerFromItem(line) as DataGridRow)?.MoveFocus(
            new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_sections is null)
        {
            _list.State = ListState.Loading;
            var sections = await _read.SectionsAsync(_user);

            if (!sections.IsSuccess)
            {
                _list.State = ListState.Error;
                return;
            }

            _sections = sections.Value;
            _filling = true;
            FillClasses();
            ChooseWanted();
            _filling = false;
        }

        await SearchAsync();
    }

    /// <summary>The section to show when the list opens, for a class card of a teacher's Home. Ignored if it is not there.</summary>
    public long? WantedSection { get; set; }

    private void ChooseWanted()
    {
        if (WantedSection is not { } wanted || _sections?.FirstOrDefault(one => one.Id == wanted) is not { } found)
        {
            return;
        }

        _class.SelectedItem = _class.Items.Cast<Pick<long?>>().FirstOrDefault(one => one.Value == found.ClassId) ?? _class.SelectedItem;
        FillSections();
        _section.SelectedItem = _section.Items.Cast<Pick<long?>>().FirstOrDefault(one => one.Value == wanted) ?? _section.SelectedItem;
    }

    private async Task ChosenAsync()
    {
        if (!_filling)
        {
            await SearchAsync();
        }
    }

    // A button pressed right after typing is for the list with that text.
    private Task LatestAsync() => _typing.IsEnabled ? SearchAsync() : _latest;

    private Task SearchAsync(int page = 1) => _latest = ReadAsync(page);

    private async Task ReadAsync(int page)
    {
        _typing.Stop();

        // Only the answer to the last question is shown.
        var asked = ++_asked;
        var filter = new StudentFilter(
            Chosen(_class), Chosen(_section), (_status.SelectedItem as Pick<StudentStatus?>)?.Value, _name.Text);
        var reading = _read.RunAsync(_user, filter);

        // The old rows stay for a short wait, so the table does not blink at every letter.
        if (_list.State != ListState.Rows || await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading)
        {
            if (asked != _asked)
            {
                return;
            }

            _list.State = ListState.Loading;
        }

        var read = await reading;

        if (asked != _asked)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _list.State = ListState.Error;
            return;
        }

        _filter = filter;
        _rows.Replace(read.Value.Rows.Select(row => new StudentLine(row)));
        _rows.Page = page;
        _list.State = _rows.Count > 0 ? ListState.Rows : read.Value.Any ? ListState.NoMatch : ListState.Empty;
    }

    private async Task ClearAsync()
    {
        _filling = true;
        _class.SelectedIndex = 0;
        FillSections();
        _status.SelectedIndex = 0;
        _name.Text = string.Empty;
        _filling = false;
        await SearchAsync();
        _name.Focus();
    }

    private void FillClasses()
    {
        _class.ItemsSource = ClassPicks.Classes(_sections ?? []);
        _class.SelectedIndex = 0;
        FillSections();
    }

    private void FillSections()
    {
        var was = _filling;
        _filling = true;
        var classId = Chosen(_class);
        _section.ItemsSource = ClassPicks.Sections(_sections ?? [], classId);
        _section.SelectedIndex = 0;
        _section.IsEnabled = classId is not null;
        _filling = was;
    }

    private static long? Chosen(ComboBox box) => (box.SelectedItem as Pick<long?>)?.Value;

    private FilterRow Filters()
    {
        var row = new FilterRow();

        void Add(string label, Control box, double width, bool isShare = false)
        {
            var field = new FieldLabel { Label = label, Content = box, Margin = new Thickness(0, 0, 12, 0) };

            if (isShare)
            {
                FilterRow.SetShare(field, true);
            }
            else
            {
                field.Width = width;
            }

            row.Children.Add(field);
        }

        Add("Class", _class, 170);
        Add("Section", _section, 170);
        Add("Status", _status, 150);
        Add("Name, admission number or phone", _name, 1, isShare: true);
        return row;
    }

    private async Task OpenAsync(StudentRow row)
    {
        _shown = row.Id;
        _open.IsEnabled = false;
        _side.Title = row.Name;
        _side.Content = null;
        _side.IsOpen = true;
        var read = await _profile.RunAsync(_user, row.Id, quick: true);

        // Another row may have been pressed meanwhile.
        if (_shown != row.Id || !_side.IsOpen)
        {
            return;
        }

        _side.Content = read.IsSuccess
            ? Quick(read.Value)
            : new MessageBar { Kind = MessageKind.Problem, Text = read.Error!.Message };
        _open.IsEnabled = read.IsSuccess;

        if (read.IsSuccess)
        {
            _open.UpdateLayout();
            _open.Focus();
        }
    }

    private static StackPanel Quick(StudentProfile profile)
    {
        var fields = new StackPanel();

        // Documents are read for the roles that may see files, with or without a photo.
        if (profile.Documents is not null)
        {
            var photo = StudentWords.Photo(profile.Photo, 112);
            photo.Margin = new Thickness(0, 0, 0, 12);
            fields.Children.Add(photo);
        }

        var main = profile.Parents.FirstOrDefault(parent => parent.IsMain);
        fields.Children.Add(new StatusPill
        {
            Content = StudentWords.Of(profile.Status),
            Kind = StudentWords.KindOf(profile.Status),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12),
        });
        FormParts.Facts(
            fields,
            ("Name in Hindi", profile.Student.NameHindi),
            ("Admission number", profile.AdmissionNo),
            ("Class", profile.Place is { } place ? $"{place.ClassName}, {place.Year}" : null),
            ("Roll number", profile.Place?.RollNo is { } roll ? IndianFormat.Count(roll) : null),
            ("Date of birth", profile.Student.DateOfBirth is { } born ? IndianFormat.Date(born) : null),
            ("Main contact", main?.Name),
            ("Phone", main?.Phone),
            ("Left on", profile.LeftOn is { } left ? IndianFormat.Date(left) : null));
        return fields;
    }

    private void AskAdmission()
    {
        _side.IsOpen = false;
        AdmissionAsked?.Invoke(this, EventArgs.Empty);
    }

    private void AskImport()
    {
        _side.IsOpen = false;
        ImportAsked?.Invoke(this, EventArgs.Empty);
    }

    private void OpenProfile()
    {
        _side.IsOpen = false;
        ProfileAsked?.Invoke(this, _shown);
    }
}
