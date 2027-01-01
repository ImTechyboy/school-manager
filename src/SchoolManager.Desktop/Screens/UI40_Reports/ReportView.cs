using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI40_Reports;

/// <summary>
/// One report: the choices, and the report made anew after each of them. Print, PDF and Excel give exactly the
/// table on show, so they are off while there is none.
/// </summary>
public sealed class ReportView : UserControl, IFitsNarrow
{
    public const string BothDates = "Enter both dates.";

    // Under this width the choices stand above the paper (Issue 253): 260 for the choices, 16, and at least 440 for the paper.
    private const double StackBelow = 760;

    // The least height of the whole report when the choices stand above the paper: the head, the choices, 260 for the paper and the buttons.
    private const double StackedLeast = 600;

    // The width an open report kept before it fitted the window: the page less its margins, in a window under 1080.
    private const double OldLeastWidth = 992;

    private readonly ReportParts _parts;
    private readonly CurrentUser _user;
    private readonly ReportInfo _report;
    private readonly ReportPage _page = new() { CanExport = true, IsExportOn = false };
    // In a window of half a screen the paper keeps the width its columns need and scrolls sideways in this frame, headings and lines together, so an
    // amount, a date or a receipt number is never broken in two. The page itself does not scroll sideways (Issue 253, BUG-773).
    private readonly ScrollViewer _frame = new()
    {
        Name = "PaperFrame",
        Focusable = false,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    private readonly PaperTable _paper = new() { Name = "Paper", Visibility = Visibility.Collapsed };
    private readonly TextBlock _state = PaperTable.Ink(FormParts.Text(string.Empty, below: 12));
    private readonly Button _retry;
    private readonly StackPanel _instead = new() { Margin = new Thickness(24) };
    private readonly MessageBar _message = new() { Name = "ReportMessage", Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _period = FormParts.List([]);
    private readonly DatePicker _from = FormParts.Date();
    private readonly DatePicker _to = FormParts.Date();
    private readonly FieldLabel _fromField = new() { Label = "From" };
    private readonly FieldLabel _toField = new() { Label = "To" };
    private readonly ComboBox _class = FormParts.List([]);
    private readonly ComboBox _section = FormParts.List([]);
    private readonly ComboBox _month = FormParts.List([]);
    private readonly ComboBox _cheque = FormParts.List([]);
    private readonly ComboBox _examSection = FormParts.List([]);
    private readonly ComboBox _exam = FormParts.List([]);
    private readonly DispatcherTimer _wait = new() { Interval = ListPage.WaitBeforeLoadingText };
    private readonly Button _back;
    private readonly StackPanel _choices;

    private ReportStart? _start;
    private bool _filling;
    private bool _reading;
    private bool _busy;
    private int _asked;

    public ReportView(ReportParts parts, CurrentUser user, ReportInfo report)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(report);
        _parts = parts;
        _user = user;
        _report = report;
        Focusable = false;
        _period.Name = "Period";
        _from.Name = "From";
        _to.Name = "To";
        _class.Name = "Class";
        _section.Name = "Section";
        _month.Name = "Month";
        _cheque.Name = "Cheque";
        _examSection.Name = "ExamSection";
        _exam.Name = "Exam";
        _state.Name = "State";
        _fromField.Content = _from;
        _toField.Content = _to;

        _retry = FormParts.Button("Try again", "SecondButton", async () => await RetryAsync());
        _retry.Name = "TryAgain";
        _retry.HorizontalAlignment = HorizontalAlignment.Left;
        _instead.Children.Add(_state);
        _instead.Children.Add(_retry);
        var preview = new Grid();
        preview.Children.Add(_instead);
        _frame.Content = _paper;
        _frame.SizeChanged += (_, _) => FitPaper();

        // With the keyboard alone: Left and Right (not used by the list) move the paper sideways (BUG-783).
        _frame.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right && _frame.ScrollableWidth > 0.5)
            {
                _frame.ScrollToHorizontalOffset(_frame.HorizontalOffset + (e.Key == Key.Right ? 48 : -48));
                e.Handled = true;
            }
        };
        preview.Children.Add(_frame);
        _page.Preview = preview;
        _choices = Choices();
        _page.Choices = _choices;
        Say(string.Empty);

        Export = new ExportDrawer(parts.Output, user);
        Export.Said += (_, news) =>
        {
            _message.Kind = news.IsGood ? MessageKind.Success : MessageKind.Problem;
            _message.Text = news.Text;
        };
        Export.Closed += (_, _) =>
        {
            _choices.IsEnabled = true;
            _page.PrintButton?.Focus();
        };
        _page.PrintClicked += async (_, _) => await ExportAsync(Export.AskPrinterAsync, () => _page.PrintButton);
        _page.PdfClicked += async (_, _) => await ExportAsync(Export.SavePdfAsync, () => _page.PdfButton);
        _page.ExcelClicked += async (_, _) => await ExportAsync(Export.SaveExcelAsync, () => _page.ExcelButton);

        _back = FormParts.Button("Back to all reports", "QuietButton", () => BackAsked?.Invoke(this, EventArgs.Empty));
        _back.Name = "Back";
        // The space above is for the outline of Back, which the line above would cut off.
        var head = new DockPanel { Margin = new Thickness(0, 3, 0, 8) };
        DockPanel.SetDock(_back, Dock.Left);
        var title = FormParts.Text(report.Title, "SectionTitle");
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(12, 0, 0, 0);
        head.Children.Add(_back);
        head.Children.Add(title);

        var all = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        all.Children.Add(head);
        all.Children.Add(_message);
        all.Children.Add(_page);
        var over = new Grid();
        over.Children.Add(all);
        over.Children.Add(Export);
        Content = over;
        PageRoom.Fill(this);
        SizeChanged += (_, e) =>
        {
            _page.IsStacked = e.NewSize.Width < StackBelow;

            // With the choices above it, the paper has at least this much room, and the page scrolls down (BUG-775).
            MinHeight = _page.IsStacked ? StackedLeast : 0;
            FitPaper();
        };

        _period.SelectionChanged += async (_, _) => await ChosenAsync(PeriodChosen);
        _from.SelectedDateChanged += async (_, _) => await ChosenAsync();
        _to.SelectedDateChanged += async (_, _) => await ChosenAsync();
        _class.SelectionChanged += async (_, _) => await ChosenAsync(FillSections);
        _section.SelectionChanged += async (_, _) => await ChosenAsync();
        _month.SelectionChanged += async (_, _) => await ChosenAsync();
        _cheque.SelectionChanged += async (_, _) => await ChosenAsync();
        _examSection.SelectionChanged += async (_, _) => await ChosenAsync(FillExams);
        _exam.SelectionChanged += async (_, _) => await ChosenAsync();
        _wait.Tick += (_, _) =>
        {
            _wait.Stop();
            Say("Making the report...");
        };
        Loaded += OnFirstLoaded;
        Unloaded += (_, _) => _wait.Stop();
    }

    public event EventHandler? BackAsked;

    // The open report used to keep 992 wide in every window under 1080. It now fits the window, so where the paper has less room than its columns need,
    // and the window is under that old width, the paper keeps the width they need and its frame scrolls sideways (Issue 253, BUG-773). In a window of 1080
    // and wider the room is as it was.
    private void FitPaper()
    {
        var narrow = _paper.Needed > 0 && _frame.ActualWidth > 0 && _frame.ActualWidth < _paper.Needed && ActualWidth < OldLeastWidth;
        _frame.HorizontalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _paper.Width = narrow ? _paper.Needed : double.NaN;
    }

    /// <summary>The report fits a window of half a screen: the choices above the paper, and the paper's columns share the width (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>Prints and saves the report.</summary>
    public ExportDrawer Export { get; }

    public Button? PrintButton => Export.IsOpen ? Export.PrintNow : _page.PrintButton;

    /// <summary>What was asked for is on the screen, and nothing is being printed or saved.</summary>
    public bool IsReady => !_reading && !_busy && Export.IsReady;

    /// <summary>The report on show, or null.</summary>
    public ReportTable? Table => _paper.IsVisible ? _paper.Table : null;

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        _back.Focus();
        await StartAsync();
    }

    private async Task RetryAsync()
    {
        await (_start is null || _start.ExamsFailed is not null ? StartAsync() : MakeAsync());

        // The button is gone when it helped.
        if (!_retry.IsVisible)
        {
            _back.Focus();
        }
    }

    // The years and the classes are read first.
    private async Task StartAsync()
    {
        _reading = true;
        _wait.Start();
        var start = await _parts.Maker.StartAsync(_user);
        _wait.Stop();
        _reading = false;

        if (!start.IsSuccess)
        {
            Say(start.Error!.Message, mayRetry: true);
            return;
        }

        _start = start.Value;
        _filling = true;
        FillPeriods(_start.Years);
        _class.ItemsSource = ClassPicks.Classes(_start.Sections);
        _class.SelectedIndex = 0;
        FillSections();
        _month.ItemsSource = Enumerable.Range(1, 12)
            .Select(month => new Pick<int>(month, CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month))).ToList();
        _month.SelectedIndex = _start.Years.Today.Month - 1;
        _examSection.ItemsSource = (_start.Exams ?? []).Select(one => new Pick<CardClass>(one, one.Name)).ToList();
        _examSection.SelectedIndex = _examSection.Items.Count > 0 ? 0 : -1;
        FillExams();
        _filling = false;
        await MakeAsync();
    }

    private StackPanel Choices()
    {
        _cheque.ItemsSource = Enum.GetValues<ChequeStatus>().Select(status => new Pick<ChequeStatus?>(status, status.ToString()))
            .Prepend(new Pick<ChequeStatus?>(null, "All")).ToList();
        _cheque.SelectedIndex = 0;
        var fields = new StackPanel { Margin = new Thickness(3, 0, 3, 3) };
        fields.Children.Add(FormParts.Text(_report.Help, "Label", 12));
        FieldLabel[] period = [Field("Period", _period), _fromField, _toField];
        FieldLabel[] shown = _report.Choice switch
        {
            ReportChoice.Period => period,
            ReportChoice.PeriodAndCheque => [.. period, Field("Status", _cheque)],
            ReportChoice.Class => [Field("Class", _class)],
            ReportChoice.ClassAndSection => [Field("Class", _class), Field("Section", _section)],
            ReportChoice.ClassSectionAndMonth => [Field("Class", _class), Field("Section", _section), Field("Month", _month)],
            ReportChoice.PeriodAndClass => [.. period, Field("Class", _class)],
            ReportChoice.SectionAndExam => [Field("Class and section", _examSection), Field("Exam", _exam)],
            _ => [Field("Month", _month)],
        };

        foreach (var field in shown)
        {
            field.Margin = new Thickness(0, 0, 0, 12);
            fields.Children.Add(field);
        }

        ShowDates();
        return fields;
    }

    private static FieldLabel Field(string label, Control box) => new() { Label = label, Content = box };

    // The name says which kind of year it is (UI-40).
    private void FillPeriods(ReportYears years)
    {
        var today = new Pick<ReportPeriod?>(new(years.Today, years.Today), "Today");
        var month = new Pick<ReportPeriod?>(ReportPeriod.Month(years.Today), "This month");
        var financial = years.Financial.Select(year => new Pick<ReportPeriod?>(year, year.Name!)).ToList();
        var school = years.School.Select(year => new Pick<ReportPeriod?>(year, year.Name!)).ToList();
        Pick<ReportPeriod?>[] all = [today, month, .. financial, .. school, new(null, "Other dates")];
        _period.ItemsSource = all;
        _period.SelectedItem = _report.First switch
        {
            FirstPeriod.Today => today,
            FirstPeriod.SchoolYear => school.Find(year => year.Value == years.CurrentSchool) ?? month,
            _ => month,
        };
        SetDates();
        ShowDates();
    }

    private void PeriodChosen()
    {
        SetDates();
        ShowDates();
    }

    // "Other dates" begins with the dates of the period before it.
    private void SetDates()
    {
        if (Period() is { } period)
        {
            _from.SelectedDate = period.From.ToDateTime(TimeOnly.MinValue);
            _to.SelectedDate = period.To.ToDateTime(TimeOnly.MinValue);
        }
    }

    private void ShowDates()
    {
        var isOwn = _period.SelectedItem is not null && Period() is null;
        _fromField.Visibility = _toField.Visibility = isOwn ? Visibility.Visible : Visibility.Collapsed;
    }

    private ReportPeriod? Period() => (_period.SelectedItem as Pick<ReportPeriod?>)?.Value;

    private void FillSections()
    {
        var classId = Chosen(_class);
        _section.ItemsSource = ClassPicks.Sections(_start!.Sections, classId);
        _section.SelectedIndex = 0;
        _section.IsEnabled = classId is not null;
    }

    // The exams of the chosen section, the last one first because it is the one that is asked for most, and then the whole year.
    private void FillExams()
    {
        var section = (_examSection.SelectedItem as Pick<CardClass>)?.Value;
        _exam.ItemsSource = (section?.Exams ?? []).Reverse().Select(one => new Pick<long>(one.ExamId, one.Name))
            .Concat(section is null ? [] : [new Pick<long>(ExamReportsAction.WholeYear, "Whole year")]).ToList();
        _exam.SelectedIndex = _exam.Items.Count > 0 ? 0 : -1;
    }

    private static long? Chosen(ComboBox box) => (box.SelectedItem as Pick<long?>)?.Value;

    private static DateOnly? Day(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private async Task ChosenAsync(Action? first = null)
    {
        if (_filling || _start is null)
        {
            return;
        }

        _filling = true;
        first?.Invoke();
        _filling = false;
        await MakeAsync();
    }

    private async Task MakeAsync()
    {
        // Only the answer to the last choice is shown.
        var asked = ++_asked;
        _message.Text = string.Empty;
        _toField.Error = string.Empty;
        _page.IsExportOn = false;
        _wait.Stop();
        DateOnly? from = Day(_from), to = Day(_to);

        if (from is null || to is null || from > to)
        {
            _reading = false;
            _toField.Error = from > to ? ReadReceiptsAction.WrongDates : BothDates;
            Say("Choose the dates to see the report.");
            return;
        }

        var forExam = _report.Choice == ReportChoice.SectionAndExam;

        if (forExam && _exam.SelectedItem is null)
        {
            _reading = false;
            Say(_start?.ExamsFailed?.Message ?? "This school has no exam with marks to make this report from.", mayRetry: _start?.ExamsFailed is not null);
            return;
        }

        _reading = true;
        _wait.Start();
        var made = await _parts.Maker.MakeAsync(_user, new ReportRequest(
            _report.Kind, Period() ?? new(from.Value, to.Value), Chosen(_class), forExam ? (_examSection.SelectedItem as Pick<CardClass>)?.Value.SectionId : Chosen(_section),
            (_month.SelectedItem as Pick<int>)!.Value, (_cheque.SelectedItem as Pick<ChequeStatus?>)?.Value,
            forExam ? (_exam.SelectedItem as Pick<long>)?.Value : null));

        if (asked != _asked)
        {
            return;
        }

        _wait.Stop();
        _reading = false;

        if (!made.IsSuccess)
        {
            Say(made.Error!.Message, mayRetry: true);
            return;
        }

        _paper.Show(made.Value);
        FitPaper();
        _instead.Visibility = Visibility.Collapsed;
        _paper.Visibility = Visibility.Visible;
        _page.IsExportOn = !_busy;
    }

    // Words in place of the report.
    private void Say(string text, bool mayRetry = false)
    {
        _state.Text = text;
        _retry.Visibility = mayRetry ? Visibility.Visible : Visibility.Collapsed;
        _paper.Visibility = Visibility.Collapsed;
        _instead.Visibility = Visibility.Visible;
    }

    private async Task ExportAsync(Func<ReportTable, Task> work, Func<Button?> pressed)
    {
        if (_busy || Table is not { } table)
        {
            return;
        }

        _message.Text = string.Empty;
        _busy = true;
        _page.IsExportOn = false;
        // The drawer prints the table it was opened with, so the choices stay still while it is open.
        _choices.IsEnabled = false;

        try
        {
            await work(table);
        }
        finally
        {
            _busy = false;
            _choices.IsEnabled = !Export.IsOpen;
            _page.IsExportOn = !_reading && Table is not null;
        }

        if (!Export.IsOpen)
        {
            pressed()?.Focus();
        }
    }
}
