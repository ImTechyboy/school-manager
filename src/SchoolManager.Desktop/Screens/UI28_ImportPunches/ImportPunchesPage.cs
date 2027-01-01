using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI28_ImportPunches;

/// <summary>
/// UI-28 Import punches (TASK-059): choose the machine and the file, match the columns once (saved for the machine), check, import.
/// The check says how many punches are new and how many were imported before, shows three days so that a swapped day and month is
/// seen, and lists the IDs that are not matched to anyone. The rules are in the actions.
/// </summary>
public sealed class ImportPunchesPage : UserControl
{
    private const string NoColumn = "None";
    private const string BothInOne = "None, the day column has the time";

    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly IPunchSheets _sheets;
    private readonly ComboBox _machine = FormParts.List([]);
    private readonly TextBlock _file = FormParts.Text("No file chosen.", "Label", 8);
    private readonly CheckBox _headings = FormParts.Tick("The first row has headings", true);
    private readonly ComboBox _id = FormParts.List([]);
    private readonly ComboBox _day = FormParts.List([]);
    private readonly ComboBox _time = FormParts.List([]);
    private readonly ComboBox _direction = FormParts.List([]);
    private readonly ComboBox _order = FormParts.List(["Day first, such as 27/12/2026", "Month first, such as 12/27/2026"], "Day first, such as 27/12/2026");
    private readonly TextBlock _summary = FormParts.Text(string.Empty, "Body", 8);
    private readonly TextBlock _samples = FormParts.Text(string.Empty, "Label", 8);
    private readonly TextBlock _notes = FormParts.Text(string.Empty, "Label", 8);
    private readonly PagedRows<object> _unknown = new([], 500);
    private readonly ListTable _unknownTable;
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly StackPanel _unknownPart = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _matchPart = new() { Visibility = Visibility.Collapsed };
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _choose = new() { Content = "Choose file", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _import = new() { Content = "Import", Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private readonly Button _match = new() { Content = "Match this ID" };
    private ImportChoices? _choices;
    private PunchTable? _table;
    private PunchCheck? _check;
    private byte[]? _bytes;
    private bool _filling;
    private bool _busy;
    private bool _autoHeadings = true;

    public ImportPunchesPage(IUnitOfWorkFactory work, IClock clock, CurrentUser user, IPunchSheets sheets)
    {
        _sheets = sheets;
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _choose.SetResourceReference(StyleProperty, "SecondButton");
        _import.SetResourceReference(StyleProperty, "MainButton");
        _match.SetResourceReference(StyleProperty, "SecondButton");
        _unknownTable = SmallTable.Make(_unknown, 200, ("ID in the file", nameof(UnknownLine.Id), 2), ("Punches", nameof(UnknownLine.Punches), 1), ("", nameof(UnknownLine.Words), 4));
        // The least width of each column, so that no heading is cut when the window is small (BUG-805).
        _unknownTable.Columns[0].MinWidth = 110;
        _unknownTable.Columns[1].MinWidth = 75;
        _unknownTable.Columns[2].MinWidth = 90;
        _done.KeepInView();
        _problem.KeepInView();
        Content = BuildPage();

        _choose.Click += async (_, _) => await ChooseAsync();
        _import.Click += async (_, _) => await ImportAsync();
        _match.Click += async (_, _) => await MatchAsync();
        _machine.SelectionChanged += async (_, _) =>
        {
            if (!_filling && _table is not null)
            {
                Fill(_table);
                await CheckAsync();
            }
        };
        _headings.Click += async (_, _) =>
        {
            _autoHeadings = false;
            await ReadAgainAsync();
        };

        foreach (var box in new[] { _id, _day, _time, _direction, _order })
        {
            box.SelectionChanged += async (_, _) =>
            {
                if (!_filling)
                {
                    await CheckAsync();
                }
            };
        }

        Loaded += async (_, _) => await LoadChoicesAsync();
    }

    /// <summary>Raised when punches were imported, so that the page behind can read again.</summary>
    public event EventHandler? Imported;

    // The parts a check needs to reach, as this page is made in code.
    public ComboBox MachineBox => _machine;

    public ComboBox IdBox => _id;

    public ComboBox DayBox => _day;

    public ComboBox TimeBox => _time;

    public ComboBox OrderBox => _order;

    public Button ChooseButton => _choose;

    public Button ImportButton => _import;

    public Button MatchButton => _match;

    public ListTable UnknownTable => _unknownTable;

    public ComboBox StaffBox => _staff;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public TextBlock Summary => _summary;

    public TextBlock Samples => _samples;

    /// <summary>Asks for the file. Replaced only by checks.</summary>
    public Func<string?> AskForFile { get; set; } = () =>
    {
        var box = new OpenFileDialog { Filter = "Machine files|*.csv;*.txt;*.dat;*.xlsx|All files|*.*" };

        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Reads the file at this path as if it was chosen. For checks.</summary>
    public async Task OpenAsync(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            _bytes = new byte[stream.Length];
            stream.ReadExactly(_bytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _problem.Text = "This file cannot be opened. Close it in the other program, then try again.";
            return;
        }

        _file.Text = Path.GetFileName(path);
        _autoHeadings = true;
        await ReadAgainAsync(path);
    }

    private UIElement BuildPage()
    {
        var page = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        page.Children.Add(FormParts.Text("Import punches", "SectionTitle", 8));
        page.Children.Add(_done);
        page.Children.Add(_problem);
        page.Children.Add(new FieldLabel { Label = "Machine", Content = _machine, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(FormParts.Row(_choose));
        page.Children.Add(_file);
        page.Children.Add(_headings);
        page.Children.Add(FormParts.Text("Match the columns of the file. This is saved for the machine.", "Label", 8));
        page.Children.Add(new FieldLabel { Label = "Machine User ID", Content = _id, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(new FieldLabel { Label = "Day", Content = _day, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(new FieldLabel { Label = "Time", Content = _time, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(new FieldLabel { Label = "In or out", IsOptional = true, Content = _direction, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(new FieldLabel { Label = "Order of the day", Content = _order, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(_samples);
        page.Children.Add(_summary);
        page.Children.Add(_notes);

        _unknownPart.Children.Add(FormParts.Text("IDs that are not matched to anyone", "SectionTitle", 4));
        _unknownPart.Children.Add(_unknownTable);
        _matchPart.Children.Add(new FieldLabel { Label = "Staff member", Content = _staff, Margin = new Thickness(0, 8, 0, 8) });
        _matchPart.Children.Add(_match);
        _unknownPart.Children.Add(_matchPart);
        page.Children.Add(_unknownPart);
        page.Children.Add(new FrameworkElement { Height = 8 });
        page.Children.Add(FormParts.Row(_import));

        return new ScrollViewer { Content = new Border { Padding = new Thickness(0, 12, 0, 0), Child = page }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private async Task LoadChoicesAsync()
    {
        var read = await new ReadImportChoicesAction(_work).RunAsync(_user);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            return;
        }

        _choices = read.Value;
        _filling = true;
        _machine.ItemsSource = _choices.Machines.Select(machine => machine.Name).ToList();
        _machine.SelectedIndex = _choices.Machines.Count > 0 ? 0 : -1;
        _staff.ItemsSource = _choices.Staff.Select(person => $"{person.FullName} ({person.StaffNo})").ToList();

        _filling = false;
        _problem.Text = _choices.Machines.Count == 0 ? "There is no machine that is switched on. Add one under Machines and shifts, then come back." : string.Empty;
    }

    private long? MachineId => _choices is { } choices && _machine.SelectedIndex >= 0 ? choices.Machines[_machine.SelectedIndex].Id : null;

    private async Task ChooseAsync()
    {
        if (AskForFile() is { } path)
        {
            await OpenAsync(path);
        }
    }

    private async Task ReadAgainAsync(string? path = null)
    {
        if (_bytes is null)
        {
            return;
        }

        var name = path ?? _file.Text;
        _done.Text = _problem.Text = string.Empty;
        bool? headings = _autoHeadings ? null : _headings.IsChecked == true;
        var read = await Task.Run(() => PunchFileReader.Read(name, _bytes, _sheets, headings));

        if (!read.IsSuccess)
        {
            _table = null;
            _check = null;
            _problem.Text = read.Error!.Message;
            Show(null);
            return;
        }

        _table = read.Value;
        _filling = true;
        _headings.IsChecked = _table.HasHeadings;
        _filling = false;
        Fill(_table);
        await CheckAsync();
    }

    // The map saved for the machine if this file has its columns, else a guess from the headings.
    private void Fill(PunchTable table)
    {
        _filling = true;

        var headings = table.Headings.Where(heading => !table.NotRead.Contains(heading)).ToList();
        _id.ItemsSource = headings.ToList();
        _day.ItemsSource = headings.ToList();
        _time.ItemsSource = headings.Prepend(BothInOne).ToList();
        _direction.ItemsSource = headings.Prepend(NoColumn).ToList();

        var saved = MachineId is { } id && _choices!.Maps.TryGetValue(id, out var map) && map.HasHeadings == table.HasHeadings
            && new[] { map.IdColumn, map.DayColumn }.All(table.Headings.Contains) ? map : null;

        if (saved is not null)
        {
            _id.SelectedItem = saved.IdColumn;
            _day.SelectedItem = saved.DayColumn;
            _time.SelectedItem = saved.TimeColumn is { } time && table.Headings.Contains(time) ? time : BothInOne;
            _direction.SelectedItem = saved.DirectionColumn is { } way && table.Headings.Contains(way) ? way : NoColumn;
            _order.SelectedIndex = saved.Order == DateOrder.DayFirst ? 0 : 1;
        }
        else
        {
            var names = table.Headings.Where(heading => !table.NotRead.Contains(heading)).ToList();
            _id.SelectedItem = Pick(names, "user id", "userid", "emp", "staff", "person", "enroll", "no.", "code", "id") ?? names.FirstOrDefault();
            var day = Pick(names, "date", "day", "time") ?? names.Skip(1).FirstOrDefault();
            _day.SelectedItem = day;
            var time = names.Where(name => name != day).FirstOrDefault(name => name.Contains("time", StringComparison.OrdinalIgnoreCase));
            // A heading with "time" in it, else a column that holds only times of day.
            var timeIndexes = names.Where(name => name != day && name != _id.SelectedItem as string)
                .Where(name => PunchFileReader.HoldsTimes(table.Rows.Select(row => row[table.Headings.ToList().IndexOf(name)])));
            time ??= timeIndexes.FirstOrDefault();
            _time.SelectedItem = time ?? BothInOne;
            _direction.SelectedItem = Pick(names.Where(name => name != day && name != time), "state", "status", "direction", "in/out", "punch type") ?? NoColumn;
            var dayIndex = day is null ? -1 : table.Headings.ToList().IndexOf(day);
            _order.SelectedIndex = dayIndex >= 0 && PunchFileReader.GuessOrder(table.Rows.Select(row => row[dayIndex])) == DateOrder.MonthFirst ? 1 : 0;
        }

        _filling = false;
    }

    private static string? Pick(IEnumerable<string> names, params string[] words)
    {
        var list = names.ToList();

        return words.Select(word => list.FirstOrDefault(name => name.Contains(word, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(found => found is not null);
    }

    private ColumnMap? Chosen() => _table is not null && _id.SelectedItem is string id && _day.SelectedItem is string day
        ? new ColumnMap(
            _table.HasHeadings, id, day, _time.SelectedItem is string time && time != BothInOne ? time : null,
            _direction.SelectedItem is string way && way != NoColumn ? way : null,
            _order.SelectedIndex == 1 ? DateOrder.MonthFirst : DateOrder.DayFirst)
        : null;

    private async Task CheckAsync()
    {
        _done.Text = string.Empty;
        _check = null;

        if (_table is null || Chosen() is not { } map || MachineId is not { } machine)
        {
            Show(null);
            return;
        }

        var check = await new ReadPunchCheckAction(_work, _clock).RunAsync(_user, machine, _table, map);

        if (!check.IsSuccess)
        {
            _problem.Text = check.Error!.Message;
            Show(null);
            return;
        }

        _problem.Text = string.Empty;
        _check = check.Value;
        Show(_check);
    }

    private void Show(PunchCheck? check)
    {
        _import.IsEnabled = check is { New: > 0 };
        _unknownPart.Visibility = check is { Unknown.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        _matchPart.Visibility = _choices is { MayMatch: true } && check is { Unknown.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

        if (check is null)
        {
            _summary.Text = _samples.Text = _notes.Text = string.Empty;
            _unknown.Replace([]);
            return;
        }

        _samples.Text = $"The days in this file, as they are read now: {string.Join(", ", check.Samples)}. If a day and a month look swapped, change the order of the day.";
        _summary.Text = $"{check.New} new punches. {check.AlreadyThere} were imported before."
            + (check.SameFileBefore ? " This same file was imported before, so nothing new is added." : string.Empty);
        var notes = new List<string>();

        if (check.Bad.Count > 0)
        {
            notes.Add($"{check.Bad.Count} rows cannot be read and are left out. First: line {check.Bad[0].Line}, {check.Bad[0].Reason}");
        }

        if (check.NotRead.Count > 0)
        {
            notes.Add($"Not read, because it may hold fingerprint or face data: {string.Join(", ", check.NotRead)}.");
        }

        _notes.Text = string.Join(" ", notes);
        _unknown.Replace(check.Unknown.Select(one => new UnknownLine(one)));
    }

    private async Task ImportAsync()
    {
        if (_busy || _table is null || Chosen() is not { } map || MachineId is not { } machine)
        {
            return;
        }

        _busy = true;
        _done.Text = _problem.Text = string.Empty;

        try
        {
            var done = await new ImportPunchesAction(_work, _clock).RunAsync(_user, machine, _table, map);

            if (!done.IsSuccess)
            {
                _problem.Text = done.Error!.Message;
                return;
            }

            var said = $"{done.Value.Added} punches were added. {done.Value.Skipped} were there already."
                + (done.Value.Unknown.Count > 0 ? $" {done.Value.Unknown.Count} IDs are not matched to anyone yet." : string.Empty);
            Imported?.Invoke(this, EventArgs.Empty);
            await CheckAsync();

            // The check clears the message, so it is written after it (BUG-371).
            _done.Text = said;
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task MatchAsync()
    {
        if (_unknownTable.SelectedItem is not UnknownLine line || MachineId is not { } machine || _choices is null)
        {
            _problem.Text = "Choose the ID in the list, and the staff member.";
            return;
        }

        if (_staff.SelectedIndex < 0)
        {
            _problem.Text = AttendanceRules.NoStaff;
            return;
        }

        var staff = _choices.Staff[_staff.SelectedIndex];
        var done = await new MatchMachineUserAction(_work, _clock).RunAsync(_user, machine, line.Id, staff.Id);

        if (!done.IsSuccess)
        {
            _problem.Text = done.Error!.Message;
            return;
        }

        _problem.Text = string.Empty;
        Imported?.Invoke(this, EventArgs.Empty);
        await CheckAsync();
        _done.Text = $"ID {line.Id} is matched to {staff.FullName}.";
    }

    private sealed record UnknownLine(UnknownId Row)
    {
        public string Id => Row.MachineUserId;

        public int Punches => Row.Punches;

        public string Words => $"ID {Row.MachineUserId} is not matched to anyone.";
    }
}
