using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI13_Import;

/// <summary>One line of the table of problem rows.</summary>
public sealed record ProblemLine(ProblemRow Problem)
{
    public string Row => IndianFormat.Count(Problem.Row.Number);

    public string AdmissionNo => Problem.Row.Cells.GetValueOrDefault(StudentColumn.AdmissionNo).Text ?? string.Empty;

    public string Name => Problem.Row.Cells.GetValueOrDefault(StudentColumn.FullName).Text ?? string.Empty;

    public string Reason => string.Join(" ", Problem.Reasons);
}

/// <summary>
/// UI-13: download the sheet, choose the filled file, see which rows are good, and import those together.
/// Nothing is saved before Import is pressed.
/// </summary>
public sealed class ImportView : UserControl, IUnsavedWork, IFitsNarrow
{
    private const string Kinds = "Excel Workbook|*.xlsx";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly Button _import;
    private readonly Button _back;
    private readonly TextBlock _title = FormParts.Text("Import students", "PageTitle");
    private readonly TextBlock _wait = FormParts.Text(string.Empty, below: 8);
    private readonly MessageBar _message = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly CancellationTokenSource _left = new();

    // The phones of the groups that are ticked as brothers and sisters.
    private readonly HashSet<string> _linked = [];

    private ImportCheck? _check;
    private bool _withPossible;
    private bool _showsGroups;
    private bool _busy;
    private int? _done;

    public ImportView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _import = FormParts.Button("Import students", "MainButton", async () => await ImportAsync());
        _import.Name = "ImportStudents";
        _import.IsEnabled = false;
        _back = FormParts.Button("Back to students", "QuietButton", GoBack);
        _back.Name = "ToList";
        _wait.Name = "Wait";
        _wait.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_wait, AutomationLiveSetting.Polite);

        var head = new BesideOrBelow(_title, _back) { Margin = new Thickness(0, 0, 0, 12), WordsLeast = 200 };
        var page = new DockPanel();

        foreach (var part in new UIElement[] { head, _message, _wait })
        {
            DockPanel.SetDock(part, Dock.Top);
            page.Children.Add(part);
        }

        page.Children.Add(_body);
        Content = page;
        ShowSteps();
        Loaded += (_, _) => FocusButton("SaveSheet");

        // Who leaves this page while the app saves has said "Leave without saving".
        Unloaded += (_, _) => _left.Cancel();
    }

    /// <summary>The user is done here. The list has new students if any were imported.</summary>
    public event EventHandler? BackAsked;

    public event EventHandler? MainButtonChanged;

    /// <summary>The page fits a window down to 540 (Issue 253): the title and its button wrap, the tables hide their spare columns.</summary>
    public bool FitsNarrow => true;

    /// <summary>Null once the students are saved.</summary>
    public Button? MainButton => _done is null ? _import : null;

    /// <summary>Null until a file is checked.</summary>
    public ImportCheck? Check => _check;

    /// <summary>How many students were saved, or null.</summary>
    public int? Done => _done;

    public bool IsBusy => _busy;

    // A checked file can always be chosen again, so only the saving itself would be lost.
    public bool HasUnsavedWork => _busy;

    /// <summary>Asks for the filled file. Replaced only by checks.</summary>
    public Func<string?> ChooseFile { get; set; } = () =>
    {
        var box = new OpenFileDialog { Filter = Kinds };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Asks where to save a sheet, given its name. Replaced only by checks.</summary>
    public Func<string, string?> ChooseWhere { get; set; } = name =>
    {
        var box = new SaveFileDialog { FileName = name, DefaultExt = ".xlsx", Filter = Kinds };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    private void ShowSteps()
    {
        _check = null;
        _done = null;
        _withPossible = false;
        _showsGroups = false;
        _linked.Clear();
        _title.Text = "Import students";
        ShowImport();

        var save = FormParts.Button("Save the sheet", "SecondButton", async () => await SaveSheetAsync("SaveSheet", "Students.xlsx", null));
        save.Name = "SaveSheet";
        save.HorizontalAlignment = HorizontalAlignment.Left;
        var first = new StackPanel();
        first.Children.Add(FormParts.Text(
            "Save the app's Excel sheet, and fill in one row for each student. The sheet explains every column, and has lists for class, section and gender.",
            below: 12));
        first.Children.Add(save);

        var choose = FormParts.Button("Choose the file", "SecondButton", async () => await CheckAsync("ChooseFile"));
        choose.Name = "ChooseFile";
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        var second = new StackPanel();
        second.Children.Add(FormParts.Text(
            "Save the filled sheet in Excel, then choose it here. The app checks every row first and shows what must be corrected. Nothing is saved until you press Import.",
            below: 12));
        second.Children.Add(choose);

        var cards = new StackPanel();
        var card = FormParts.Card("1. Get the sheet", first);
        card.Margin = new Thickness(0, 0, 0, 12);
        cards.Children.Add(card);
        cards.Children.Add(FormParts.Card("2. Choose the filled sheet", second));
        Put(new ScrollViewer { Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards });
    }

    private void ShowCheck(ImportCheck check)
    {
        _check = check;
        ShowImport();
        var left = check.Left(_withPossible);
        var chosen = check.Chosen(_withPossible);
        var groups = new ImportGroups(check, _withPossible, _linked);
        var facts = new StackPanel();
        var counts = FormParts.Text(Counts(check), "SectionTitle", 4);
        counts.Name = "Counts";
        facts.Children.Add(counts);

        // Staff notice here a number that was typed wrong, such as 99999999 (DEC-74).
        var next = chosen.Count > 0 ? $"  ·  New students will get numbers from {check.NextNumber(_withPossible)}." : string.Empty;
        facts.Children.Add(FormParts.Text($"File: {check.File.Name}{next}", below: 4));

        // Hidden while the groups are shown, because a small screen has no room for both.
        var about = new StackPanel();

        if (check.File.NotUsed.Count > 0)
        {
            var unused = FormParts.Text(
                $"These columns are not imported, because the app does not know them: {string.Join(", ", check.File.NotUsed)}.", below: 4);
            unused.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            about.Children.Add(unused);
        }

        if (check.Possible.Count > 0)
        {
            var also = FormParts.Tick(
                check.Possible.Count == 1
                    ? "Also import the 1 row that may be a duplicate"
                    : $"Also import the {IndianFormat.Count(check.Possible.Count)} rows that may be duplicates",
                _withPossible);
            also.Name = "WithPossible";
            also.Click += (_, _) =>
            {
                _withPossible = also.IsChecked == true;
                ShowCheck(check);
                UpdateLayout();
                Find("WithPossible")?.Focus();
            };
            about.Children.Add(also);
        }

        var another = FormParts.Button("Choose another file", "SecondButton", async () => await CheckAsync("AnotherFile"));
        another.Name = "AnotherFile";

        if (left.Count == 0 && groups.Count == 0)
        {
            another.HorizontalAlignment = HorizontalAlignment.Left;
            another.Margin = new Thickness(0, 8, 0, 0);
            facts.Children.Add(about);
            facts.Children.Add(another);
            var card = FormParts.Card("Every row can be imported", facts);
            card.VerticalAlignment = VerticalAlignment.Top;
            Put(card);
            return;
        }

        facts.Margin = new Thickness(0, 0, 0, 4);
        var page = new ListPage { Name = "Rows", Filters = facts };
        var problems = ProblemRows(left);
        var problemTable = Table(problems);

        var hasTabs = groups.Count > 0 && left.Count > 0;

        if (hasTabs)
        {
            facts.Children.Add(Tabs(left.Count, groups.Count, showsGroups =>
            {
                _showsGroups = showsGroups;
                Fill();
            }));
        }

        facts.Children.Add(about);
        facts.Children.Add(groups.Head);

        page.Actions = left.Count == 0 ? another : FormParts.Row(another, Beside(SaveProblems(check)));
        Fill();
        Put(page);

        // The table changes in place, so the keyboard stays where it is.
        void Fill()
        {
            var showsGroups = groups.Count > 0 && (_showsGroups || left.Count == 0);
            about.Visibility = hasTabs && showsGroups ? Visibility.Collapsed : Visibility.Visible;
            groups.Head.Visibility = showsGroups ? Visibility.Visible : Visibility.Collapsed;
            page.Table = showsGroups ? groups.Table : problemTable;
            page.Source = showsGroups ? groups.Rows : problems;
        }
    }

    private SegmentedChoice Tabs(int problems, int groups, Action<bool> show)
    {
        var tabs = new SegmentedChoice
        {
            Name = "ImportTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8),
        };
        tabs.Items.Add($"Rows to fix ({IndianFormat.Count(problems)})");
        tabs.Items.Add($"Brothers and sisters ({IndianFormat.Count(groups)})");
        tabs.SelectedIndex = _showsGroups ? 1 : 0;
        AutomationProperties.SetName(tabs, "What to show");
        tabs.SelectionChanged += (_, _) => show(tabs.SelectedIndex == 1);
        return tabs;
    }

    private static Button Beside(Button button)
    {
        button.Margin = new Thickness(8, 0, 0, 0);
        return button;
    }

    private static PagedRows<ProblemLine> ProblemRows(IReadOnlyList<ProblemRow> left) =>
        new PagedRows<ProblemLine>(left.Select(one => new ProblemLine(one)))
            .SortBy(nameof(ProblemLine.Row), line => line.Problem.Row.Number)
            .SortBy(nameof(ProblemLine.AdmissionNo), line => StudentWords.Order(line.AdmissionNo))
            .SortBy(nameof(ProblemLine.Name), line => line.Name)
            .SortBy(nameof(ProblemLine.Reason), line => line.Reason);

    private string Counts(ImportCheck check)
    {
        var ready = check.Chosen(_withPossible).Count;
        var words = $"{IndianFormat.Count(ready)} ready, {IndianFormat.Count(check.Problems.Count)} need fixing";
        return check.Possible.Count == 0 || _withPossible
            ? words
            : $"{words}, {IndianFormat.Count(check.Possible.Count)} may be duplicates";
    }

    /// <summary>A row that is as high as its words, because they are never cut.</summary>
    internal static Style WholeRow()
    {
        var high = new Style(typeof(DataGridRow), (Style)System.Windows.Application.Current.FindResource("ListRow"));
        high.Setters.Add(new Setter(HeightProperty, double.NaN));
        high.Setters.Add(new Setter(MinHeightProperty, 42.0));
        return high;
    }

    internal static Style WholeText()
    {
        var whole = new Style(typeof(TextBlock));
        whole.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        whole.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        whole.Setters.Add(new Setter(MarginProperty, new Thickness(0, 8, 0, 8)));
        return whole;
    }

    private static ListTable Table(PagedRows<ProblemLine> rows)
    {
        var reason = FormParts.Column("What to fix", nameof(ProblemLine.Reason), 5);
        reason.ElementStyle = WholeText();

        var table = new ListTable { RowStyle = WholeRow() };
        VirtualizingPanel.SetScrollUnit(table, ScrollUnit.Pixel);
        table.Columns.Add(FormParts.Column("Row", nameof(ProblemLine.Row), 70, isShare: false, isNumber: true));
        var admission = FormParts.Column("Admission no.", nameof(ProblemLine.AdmissionNo), 140, isShare: false);
        table.Columns.Add(admission);
        table.Columns.Add(FormParts.Column("Name", nameof(ProblemLine.Name), 2, longest: "Aaradhya Kulkarni"));
        table.Columns.Add(reason);

        // A narrow window has no room for the admission number: the row number and the name tell which row it is.
        table.Spare.Add(admission);
        table.Source = rows;
        return table;
    }

    private void ShowDone(ImportCheck check, int count)
    {
        _done = count;
        _title.Text = "Students imported";
        var left = check.Left(_withPossible);
        var words = new StackPanel();
        words.Children.Add(FormParts.Text("Their fees and previous dues are added.", below: 4));
        var families = check.Plan(_withPossible, _linked)?.Families.Count ?? 0;
        var linked = families switch
        {
            0 => "No brothers and sisters are linked.",
            1 => "1 group of brothers and sisters is linked.",
            _ => $"{IndianFormat.Count(families)} groups of brothers and sisters are linked.",
        };
        words.Children.Add(FormParts.Text($"{linked} You can link more on the Details tab of a student.", below: 12));
        FormParts.Facts(
            words,
            ("Next admission number", check.NextNumber(_withPossible)),
            ("Rows not imported", left.Count > 0 ? IndianFormat.Count(left.Count) : null));
        var show = FormParts.Button("Show students", "MainButton", GoBack);
        show.Name = "ShowStudents";
        var another = FormParts.Button("Import another file", "SecondButton", () =>
        {
            _message.Text = string.Empty;
            ShowSteps();
            UpdateLayout();
            FocusButton("ChooseFile");
        });
        another.Name = "ImportAnother";
        another.Margin = new Thickness(8, 0, 0, 0);
        var buttons = FormParts.Row(show, another);
        buttons.Margin = new Thickness(0, 8, 0, 0);

        if (left.Count > 0)
        {
            var save = SaveProblems(check);
            save.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(save);
        }

        words.Children.Add(buttons);
        var card = FormParts.Card(count == 1 ? "1 student was imported" : $"{IndianFormat.Count(count)} students were imported", words);
        card.VerticalAlignment = VerticalAlignment.Top;
        Put(card);
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private Button SaveProblems(ImportCheck check)
    {
        var save = FormParts.Button(
            "Save problem rows to Excel", "SecondButton",
            async () => await SaveSheetAsync("SaveProblems", "Students to fix.xlsx", check.Left(_withPossible)));
        save.Name = "SaveProblems";
        return save;
    }

    // The footer button says how many, and is off when nothing is ready.
    private void ShowImport()
    {
        var count = _check?.Chosen(_withPossible).Count ?? 0;
        _import.Content = count switch
        {
            0 => "Import students",
            1 => "Import 1 student",
            _ => $"Import {IndianFormat.Count(count)} students",
        };
        _import.IsEnabled = count > 0 && !_busy;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task SaveSheetAsync(string button, string name, IReadOnlyList<ProblemRow>? rows)
    {
        if (_busy || ChooseWhere(name) is not { } path)
        {
            return;
        }

        var saved = await WaitAsync(
            "Saving the sheet...", new SaveStudentSheetAction(_parts.Sheets, _parts.Imports).RunAsync(_user, path, rows));
        Tell(saved, rows is null
            ? "The sheet is saved. Fill it in and save it in Excel, then choose it in step 2."
            : "The problem rows are saved. Correct them in Excel and save the file, then choose that file here.");
        FocusButton(button);
    }

    private async Task CheckAsync(string button)
    {
        if (_busy || ChooseFile() is not { } path)
        {
            return;
        }

        _message.Text = string.Empty;
        var check = await WaitAsync(
            "Checking every row...", new CheckImportAction(_parts.Sheets, _parts.Imports, _parts.Clock).RunAsync(_user, path));

        if (!check.IsSuccess)
        {
            // What was checked before is not this file, so it cannot be imported by mistake.
            ShowSteps();
            Tell(check, string.Empty);
            UpdateLayout();
            FocusButton("ChooseFile");
            return;
        }

        _withPossible = false;
        _showsGroups = false;
        _linked.Clear();
        ShowCheck(check.Value);
        UpdateLayout();

        if (_import.IsEnabled)
        {
            _import.Focus();
        }
        else
        {
            FocusButton("SaveProblems");
        }
    }

    private async Task ImportAsync()
    {
        if (_busy || _check is not { } check)
        {
            return;
        }

        _message.Text = string.Empty;
        var all = IndianFormat.Count(check.Chosen(_withPossible).Count);
        var progress = new Progress<int>(done =>
        {
            if (_busy)
            {
                _wait.Text = $"Saving {IndianFormat.Count(done)} of {all}...";
            }
        });
        Result<int> saved;

        try
        {
            saved = await WaitAsync(
                "Saving the students...",
                new ImportStudentsAction(_parts.Imports, _parts.Clock).RunAsync(_user, check, _withPossible, _linked, progress, _left.Token));
        }
        catch (OperationCanceledException)
        {
            // The user has left the page, and nothing was saved.
            return;
        }

        if (saved.IsSuccess)
        {
            ShowDone(check, saved.Value);
            UpdateLayout();
            FocusButton("ShowStudents");
            return;
        }

        Tell(saved, string.Empty);
        _import.Focus();
    }

    // Everything is off meanwhile. Nothing is said about a short wait (UI_GUIDE.md section 6).
    private async Task<T> WaitAsync<T>(string words, Task<T> work)
        where T : Result
    {
        _busy = true;
        _body.IsEnabled = _back.IsEnabled = _import.IsEnabled = false;
        _wait.Text = words;

        try
        {
            if (await Task.WhenAny(work, Task.Delay(ListPage.WaitBeforeLoadingText)) != work)
            {
                _wait.Visibility = Visibility.Visible;
            }

            return await work;
        }
        finally
        {
            _busy = false;
            _wait.Visibility = Visibility.Collapsed;
            _body.IsEnabled = _back.IsEnabled = true;
            ShowImport();
        }
    }

    private void Tell(Result result, string good)
    {
        _message.Kind = result.IsSuccess ? MessageKind.Success : MessageKind.Problem;
        _message.Text = result.IsSuccess ? good : result.Error!.Message;
    }

    private void Put(UIElement part) => _body.Content = part;

    private void FocusButton(string name) => Find(name)?.Focus();

    private FrameworkElement? Find(string name) => _body.Content is DependencyObject part
        ? LogicalTreeHelper.FindLogicalNode(part, name) as FrameworkElement ?? Named(part, name)
        : null;

    // The parts of a list page belong to its template, so they are looked for on the screen.
    private static FrameworkElement? Named(DependencyObject root, string name)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);

            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }

            if (Named(child, name) is { } below)
            {
                return below;
            }
        }

        return null;
    }

    private void GoBack()
    {
        if (!_busy)
        {
            BackAsked?.Invoke(this, EventArgs.Empty);
        }
    }
}
