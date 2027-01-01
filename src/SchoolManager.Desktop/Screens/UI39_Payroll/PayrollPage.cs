using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI37_Staff;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;

namespace SchoolManager.Desktop.Screens.UI39_Payroll;

/// <summary>What UI-39 needs from the program.</summary>
public sealed record PayrollParts(IPayrollStore Store, IPayslipPaper Paper, Application.SchoolSettings.IPcSettings Pc, IClock Clock);

/// <summary>
/// UI-39 Payroll (TASK-076, RULE-39): one month at a time. The accountant prepares, the principal makes it final, then the payslips
/// are paid and printed. While a paid person has a day that is not final the run does not start, and the page says who and which
/// days, with a link to Staff attendance. A final run cannot be changed.
/// </summary>
public sealed class PayrollPage : UserControl, IUnsavedWork, IFitsNarrow
{
    private const string PdfFiles = "PDF files|*.pdf";

    private readonly PayrollParts _parts;
    private readonly CurrentUser _user;
    private readonly List<(int Year, int Month)> _months = [];
    private readonly ComboBox _month = FormParts.List([]);
    private readonly TextBlock _steps = FormParts.Text(string.Empty, "Label", 8);
    private readonly TextBlock _status = FormParts.Text(string.Empty, "SectionTitle", 8);
    private readonly MessageBar _done = new() { Name = "PayrollDone", Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Name = "PayrollProblem", Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel _blocked = new() { Name = "Blocked", Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _notes = FormParts.Text(string.Empty, "Label", 8);
    private readonly PagedRows<object> _rows = new([], 500);
    private readonly ListTable _table;
    private readonly PagedRows<object> _lineRows = new([], 100);
    private readonly ListTable _lines;
    private readonly Button _prepare = new() { Content = "Prepare run", Name = "Prepare", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _finalise = new() { Content = "Make run final", Name = "Finalise", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _print = new() { Content = "Print payslips", Name = "PrintPayslips" };
    private readonly StackPanel _payBox = new() { Name = "PayBox", Margin = new Thickness(0, 12, 0, 0) };
    private readonly DatePicker _paidOn = FormParts.Date();
    private readonly ComboBox _mode = FormParts.List(PayrollRules.PayModes.Select(mode => PayrollText.Mode(mode)).Select(Capital));
    private readonly TextBox _reference = FormParts.Box(longest: 120);
    private readonly FieldLabel _referenceField;
    private readonly Button _pay = new() { Content = "Mark selected as paid", Name = "MarkPaid" };
    private readonly TextBox _undoReason = FormParts.Box(longest: 300);
    private readonly FieldLabel _undoField;
    private readonly Button _undo = new() { Content = "Take back this payment", Name = "UndoPaid", Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _payTitle = FormParts.Text("Payment of the selected payslip", "SectionTitle", 4);
    private readonly StackPanel _lineBox = new() { Name = "LineBox", Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _lineName = FormParts.Box(longest: PayrollRules.LongestName);
    private readonly ComboBox _lineKind = FormParts.List(["Add to pay", "Take off pay"]);
    private readonly TextBox _lineAmount = FormParts.Box(longest: 10);
    private readonly Button _addLine = new() { Content = "Add line to selected", Name = "AddLine", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _removeLine = new() { Content = "Remove selected line", Name = "RemoveLine" };
    private readonly TextBlock _detailTitle = FormParts.Text(string.Empty, "SectionTitle", 4);
    private readonly Drawer _side = new() { Name = "PayslipSide", Title = "Print payslips" };
    private readonly ComboBox _printer = FormParts.List([]);
    private readonly FieldLabel _printerField = new() { Label = "Printer" };
    private readonly MessageBar _printMessage = new() { Name = "PrintMessage", Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _printNow;
    private readonly Button _pdf;
    private PayrollView? _view;
    private IReadOnlyList<PayslipPrint> _toPrint = [];
    private bool _busy;
    private bool _filling;

    public PayrollPage(PayrollParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _month.Name = "Month";
        _mode.Name = "PayMode";
        _lineKind.Name = "LineKind";
        _lineName.Name = "LineName";
        _lineAmount.Name = "LineAmount";
        _reference.Name = "PayReference";
        _paidOn.Name = "PaidOn";
        _printer.Name = "PayslipPrinter";
        foreach (var button in new[] { _prepare, _finalise })
        {
            button.SetResourceReference(StyleProperty, "MainButton");
        }

        foreach (var button in new[] { _print, _pay, _addLine, _removeLine, _undo })
        {
            button.SetResourceReference(StyleProperty, "SecondButton");
        }

        _table = SmallTable.Make(
            _rows, 320, ("Name", nameof(PayslipLineView.Name), 3), ("Paid days", nameof(PayslipLineView.Days), 1.6),
            ("Earnings", nameof(PayslipLineView.Earnings), 1.8), ("Deductions", nameof(PayslipLineView.Deductions), 1.8),
            ("Advance", nameof(PayslipLineView.Advance), 1.6), ("Net pay", nameof(PayslipLineView.Net), 1.8), ("Paid", nameof(PayslipLineView.Paid), 2.4));
        _table.Name = "PayrollTable";

        // Issue 253 (DEC-155): money is never cut. In a narrow window the columns that only repeat what the others say go one by one:
        // the paid days, the advance, then the earnings and the deductions. The name, the net pay and the paid state stay.
        double[] least = [120, 70, 100, 100, 100, 100, 120];

        for (var at = 0; at < least.Length; at++)
        {
            _table.Columns[at].MinWidth = least[at];
        }

        foreach (var at in new[] { 1, 4, 2, 3 })
        {
            _table.Spare.Add(_table.Columns[at]);
        }

        _lines = SmallTable.Make(_lineRows, 200, ("Line", nameof(LineView.Name), 4), ("Amount", nameof(LineView.Amount), 2));
        _lines.Name = "PayslipLines";
        _lines.Columns[0].MinWidth = 120;
        _lines.Columns[1].MinWidth = 100;
        _table.SelectionChanged += (_, _) => ShowLines();
        _lines.SelectionChanged += (_, _) => ShowButtons();
        _done.KeepInView();
        _problem.KeepInView();

        _referenceField = new FieldLabel { Label = "Reference", IsOptional = true, Content = _reference, Margin = new Thickness(0, 0, 0, 8) };
        _mode.SelectedIndex = 0;
        _lineKind.SelectedIndex = 0;
        _mode.SelectionChanged += (_, _) => _referenceField.Visibility = _mode.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
        _referenceField.Visibility = Visibility.Collapsed;
        _paidOn.SelectedDate = parts.Clock.Today.ToDateTime(TimeOnly.MinValue);

        _undoReason.Name = "UndoReason";
        _undoField = new FieldLabel { Label = "Reason for taking it back", Content = _undoReason, Margin = new Thickness(0, 12, 0, 0) };
        _payBox.Children.Add(_payTitle);
        _payBox.Children.Add(new FieldLabel { Label = "Day paid", Content = _paidOn, Margin = new Thickness(0, 0, 0, 8) });
        _payBox.Children.Add(new FieldLabel { Label = "Paid by", Content = _mode, Margin = new Thickness(0, 0, 0, 8) });
        _payBox.Children.Add(_referenceField);
        _payBox.Children.Add(_pay);
        _payBox.Children.Add(_undoField);
        _payBox.Children.Add(_undo);

        _lineBox.Children.Add(FormParts.Text("A named line, such as a correction of an earlier month", "SectionTitle", 4));
        _lineBox.Children.Add(new FieldLabel { Label = "Name of the line", Content = _lineName, Margin = new Thickness(0, 0, 0, 8) });
        _lineBox.Children.Add(new FieldLabel { Label = "Kind", Content = _lineKind, Margin = new Thickness(0, 0, 0, 8) });
        _lineBox.Children.Add(new FieldLabel { Label = "Amount (₹)", Content = _lineAmount, Margin = new Thickness(0, 0, 0, 8) });
        _lineBox.Children.Add(Buttons(_addLine, _removeLine));

        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 24) };
        panel.Children.Add(FormParts.Text("Payroll", "SectionTitle", 8));
        panel.Children.Add(new FieldLabel { Label = "Month", Content = _month, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Left });
        panel.Children.Add(_steps);
        panel.Children.Add(_status);
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(_blocked);
        panel.Children.Add(_notes);
        panel.Children.Add(Buttons(_prepare, _finalise, _print));
        panel.Children.Add(_table);
        panel.Children.Add(_detailTitle);
        panel.Children.Add(_lines);
        panel.Children.Add(_lineBox);
        panel.Children.Add(_payBox);

        _printNow = FormParts.Button("Print", "MainButton", async () => await PrintAsync());
        _printNow.Name = "PayslipPrintNow";
        _pdf = FormParts.Button("Save as PDF", "SecondButton", async () => await SavePdfAsync());
        _pdf.Name = "PayslipPdf";
        _pdf.Margin = new Thickness(0, 0, 8, 0);
        var fields = new StackPanel();
        fields.Children.Add(_printerField);
        fields.Children.Add(_printMessage);
        _printerField.Content = _printer;
        _side.Content = fields;
        _side.Buttons = FormParts.Row(_pdf, _printNow);

        var all = new Grid();
        all.Children.Add(panel);
        all.Children.Add(_side);
        Content = all;

        FillMonths();
        _month.SelectionChanged += async (_, _) =>
        {
            if (!_filling)
            {
                await LoadAsync();
            }
        };
        _prepare.Click += async (_, _) => await PrepareAsync();
        _finalise.Click += async (_, _) => await FinaliseAsync();
        _pay.Click += async (_, _) => await PayAsync();
        _undo.Click += async (_, _) => await UndoAsync();
        _addLine.Click += async (_, _) => await AddLineAsync();
        _removeLine.Click += async (_, _) => await RemoveLineAsync();
        _print.Click += async (_, _) => await AskPrinterAsync();
        Loaded += async (_, _) =>
        {
            if (_view is null)
            {
                await LoadAsync();
            }
        };
    }

    /// <summary>Raised with the first day that is not final, to open Staff attendance on it.</summary>
    public event EventHandler<DateOnly>? AttendanceRequested;

    /// <summary>Payroll fits a window down to 540 wide: its buttons wrap and its spare columns are hidden (Issue 253).</summary>
    public bool FitsNarrow => true;

    public ComboBox MonthBox => _month;

    public ListTable Table => _table;

    public ListTable LinesTable => _lines;

    public Button PrepareButton => _prepare;

    public Button FinaliseButton => _finalise;

    public Button PrintButton => _print;

    public Button PayButton => _pay;

    public Button UndoButton => _undo;

    public TextBox UndoReasonBox => _undoReason;

    public TextBlock PayTitle => _payTitle;

    /// <summary>A line that is typed and not added yet is unsaved work.</summary>
    public bool HasUnsavedWork =>
        _view is { Status: RunStatus.Draft } && (_lineName.Text.Trim().Length > 0 || _lineAmount.Text.Trim().Length > 0);

    public Button AddLineButton => _addLine;

    public Button RemoveLineButton => _removeLine;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public StackPanel BlockedPanel => _blocked;

    public TextBlock Status => _status;

    public TextBlock Notes => _notes;

    public TextBox LineNameBox => _lineName;

    public TextBox LineAmountBox => _lineAmount;

    public ComboBox LineKindBox => _lineKind;

    public ComboBox ModeBox => _mode;

    public DatePicker PaidOnBox => _paidOn;

    public Drawer PrintDrawer => _side;

    public Button PrintNowButton => _printNow;

    public PayrollView? View => _view;

    /// <summary>Asks "Make this run final?" and gives true for yes. Replaced only by checks.</summary>
    public Func<bool>? AskToFinalise { get; set; }

    /// <summary>Asks where to save a PDF. Replaced only by checks.</summary>
    public Func<string, string?> ChooseWhere { get; set; } = name =>
    {
        var box = new SaveFileDialog { FileName = name, DefaultExt = ".pdf", Filter = PdfFiles };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    public async Task LoadAsync()
    {
        if (_month.SelectedIndex < 0)
        {
            return;
        }

        var chosen = _months[_month.SelectedIndex];
        var (year, month) = chosen;

        // The same person stays chosen when the same month is read again after a step, so the next step goes to them.
        var keep = _view is { } before && before.Year == year && before.Month == month && _table.SelectedItem is PayslipLineView one ? one.Row.StaffId : (long?)null;
        var read = await new ReadPayrollAction(_parts.Store, _parts.Clock).RunAsync(_user, year, month);

        // A late answer is not shown when another month was chosen meanwhile.
        if (_month.SelectedIndex < 0 || _months[_month.SelectedIndex] != chosen)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _view = null;
            _problem.Text = read.Error!.Message;
            _rows.Replace([]);
            ShowButtons();
            return;
        }

        _problem.Text = string.Empty;
        _view = read.Value!;
        _rows.Replace(_view.Payslips.Select(row => new PayslipLineView(row)));
        ShowBlocked();
        ShowButtons();
        _lineRows.Replace([]);
        _detailTitle.Text = string.Empty;

        if (_view.Payslips.Count > 0)
        {
            _table.SelectedIndex = Math.Max(0, keep is { } id ? _view.Payslips.ToList().FindIndex(row => row.StaffId == id) : 0);
        }
    }

    /// <summary>Buttons in a row that goes on to a second row when the window is narrow.</summary>
    private static WrapPanel Buttons(params UIElement[] parts)
    {
        var row = new WrapPanel();

        foreach (var part in parts)
        {
            row.Children.Add(part);
        }

        return row;
    }

    private void ShowBlocked()
    {
        var view = _view!;
        _blocked.Children.Clear();

        if (view.Blocked.Count > 0)
        {
            _blocked.Children.Add(FormParts.Text(PayrollRules.BlockedText(view.Blocked), "Label", 4));

            foreach (var person in view.Blocked)
            {
                var first = person.Days[0];
                var link = new Button
                {
                    Content = $"{person.Name} ({person.StaffNo}): {(person.Days.Count == 1 ? "1 day" : $"{person.Days.Count} days")}, from {IndianFormat.Date(first)}",
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 4),
                    Tag = person.StaffId,
                };
                link.SetResourceReference(StyleProperty, "QuietButton");

                // A long name and its days go onto a second line, not past the edge (Issue 253).
                var words = new FrameworkElementFactory(typeof(TextBlock));
                words.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
                words.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
                link.ContentTemplate = new DataTemplate { VisualTree = words };
                link.Click += (_, _) => AttendanceRequested?.Invoke(this, first);
                _blocked.Children.Add(link);
            }
        }

        var notes = new List<string>();

        if (view.NoSalary.Count > 0)
        {
            notes.Add($"No salary is set for: {string.Join(", ", view.NoSalary)}. They are not in this run.");
        }

        notes.AddRange(view.Problems);
        _notes.Text = string.Join(' ', notes);
        _notes.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowButtons()
    {
        var view = _view;
        var final = view?.Status == RunStatus.Final;
        var draft = view?.Status == RunStatus.Draft;
        var mayPay = RolePermissions.For(_user.Role, PayrollRules.Pay) == Grant.Yes;
        var mayPrint = RolePermissions.For(_user.Role, PayrollRules.Print) == Grant.Yes;

        _status.Text = view is null ? string.Empty : view.Status switch
        {
            RunStatus.None => $"{PayrollRules.MonthName(view.Year, view.Month)}: not started.",
            RunStatus.Draft => $"{PayrollRules.MonthName(view.Year, view.Month)}: prepared, not final. Net pay {IndianFormat.Rupees(view.TotalNet)}.",
            _ => $"{PayrollRules.MonthName(view.Year, view.Month)}: final since {FormParts.Moment(view.FinalisedAt!.Value)}" +
                $"{(view.FinalisedBy is null ? string.Empty : $" by {view.FinalisedBy}")}. Net pay {IndianFormat.Rupees(view.TotalNet)}.",
        };
        _steps.Text = StepsText(view);
        _prepare.Visibility = view is { IsLocked: false, MayPrepare: true } ? Visibility.Visible : Visibility.Collapsed;
        _prepare.Content = draft ? "Work out again" : "Prepare run";
        _prepare.IsEnabled = view is { Blocked.Count: 0, Problems.Count: 0 } && !_busy;
        _finalise.Visibility = view is { MayFinalise: true } ? Visibility.Visible : Visibility.Collapsed;
        _finalise.IsEnabled = !_busy;
        _print.Visibility = final && mayPrint ? Visibility.Visible : Visibility.Collapsed;
        _payBox.Visibility = final && mayPay ? Visibility.Visible : Visibility.Collapsed;
        _lineBox.Visibility = draft && view!.MayPrepare ? Visibility.Visible : Visibility.Collapsed;
        _table.Visibility = view is { Payslips.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        _removeLine.IsEnabled = _lines.SelectedItem is LineView { Line.IsCorrection: true };
        var selected = _table.SelectedItem as PayslipLineView;
        var mayUndo = RolePermissions.For(_user.Role, PayrollRules.Finalise) == Grant.Yes;
        _pay.IsEnabled = selected is { Row.IsPaid: false } && !_busy;
        _payTitle.Text = selected is null ? "Payment of the selected payslip" : $"Payment of {selected.Row.Name}";
        _pay.Content = selected is null ? "Mark selected as paid" : $"Mark {selected.Row.Name} as paid";
        _undo.Visibility = _undoField.Visibility = selected is { Row.IsPaid: true } && mayUndo ? Visibility.Visible : Visibility.Collapsed;
        _undo.IsEnabled = !_busy;
    }

    // The steps of the ticket: check attendance, review salaries, finalise, pay and print.
    private static string StepsText(PayrollView? view)
    {
        var at = view is null ? 0 : view.Blocked.Count > 0 ? 0 : view.Status switch
        {
            RunStatus.None => 1,
            RunStatus.Draft => 2,
            _ => 3,
        };
        string[] names = ["1 Check attendance", "2 Review salaries", "3 Make final", "4 Pay and print"];

        return string.Join("  >  ", names.Select((name, index) => index == at ? $"[{name}]" : name));
    }

    private void ShowLines()
    {
        _lineRows.Replace([]);

        if (_table.SelectedItem is not PayslipLineView row)
        {
            _detailTitle.Text = string.Empty;
            ShowButtons();
            return;
        }

        _detailTitle.Text = $"{row.Row.Name}: every line of the payslip";
        _lineRows.Replace(row.Row.Lines.Select(line => new LineView(line)));
        ShowButtons();
    }

    private async Task PrepareAsync()
    {
        var (year, month) = _months[_month.SelectedIndex];
        await RunAsync(() => new PreparePayrollRunAction(_parts.Store, _parts.Clock).RunAsync(_user, year, month), "The run is worked out. Check it, then ask the principal to make it final.");
    }

    private async Task FinaliseAsync()
    {
        var (year, month) = _months[_month.SelectedIndex];
        var sure = (AskToFinalise ?? (() => ConfirmBox.Ask(
            Window.GetWindow(this), $"Make {PayrollRules.MonthName(year, month)} final?",
            "Payslip numbers are given now. A final run cannot be changed. A mistake is corrected in the next month with a named line.",
            "Make final", "Not yet")))();

        if (sure)
        {
            await RunAsync(() => new FinalisePayrollRunAction(_parts.Store, _parts.Clock).RunAsync(_user, year, month), "The run is final. The payslips have their numbers.");
        }
    }

    private async Task PayAsync()
    {
        if (_table.SelectedItem is not PayslipLineView row)
        {
            return;
        }

        var on = _paidOn.SelectedDate is { } date ? DateOnly.FromDateTime(date) : default;
        var mode = PayrollRules.PayModes[Math.Max(0, _mode.SelectedIndex)];
        await RunAsync(
            () => new MarkPayslipPaidAction(_parts.Store, _parts.Clock).RunAsync(_user, row.Row.Id, on, mode, _reference.Text),
            $"{row.Row.Name} is marked as paid. It is in the daily book.");

        // The reference of one person is never kept for the next.
        if (_problem.Text.Length == 0)
        {
            _reference.Text = string.Empty;
        }
    }

    private async Task AddLineAsync()
    {
        if (_table.SelectedItem is not PayslipLineView row)
        {
            return;
        }

        if (!IndianFormat.TryReadRupees(_lineAmount.Text, out var amount))
        {
            _problem.Text = IndianFormat.WholeRupeesMessage;
            return;
        }

        var kind = _lineKind.SelectedIndex == 1 ? PartKind.Deduction : PartKind.Earning;
        await RunAsync(
            () => new AddPayslipCorrectionAction(_parts.Store).RunAsync(_user, row.Row.Id, _lineName.Text, kind, amount), "The line is added.");

        if (_problem.Text.Length == 0)
        {
            _lineName.Text = _lineAmount.Text = string.Empty;
        }
    }

    private async Task RemoveLineAsync()
    {
        if (_lines.SelectedItem is LineView { Line.IsCorrection: true } line)
        {
            await RunAsync(() => new RemovePayslipCorrectionAction(_parts.Store).RunAsync(_user, line.Line.Id), "The line is removed.");
        }
    }

    private async Task UndoAsync()
    {
        if (_table.SelectedItem is not PayslipLineView row)
        {
            return;
        }

        await RunAsync(
            () => new UndoPayslipPaymentAction(_parts.Store).RunAsync(_user, row.Row.Id, _undoReason.Text),
            $"The payment of {row.Row.Name} is taken back.");

        if (_problem.Text.Length == 0)
        {
            _undoReason.Text = string.Empty;
        }
    }

    private async Task RunAsync(Func<Task<Result<bool>>> work, string good)
    {
        if (_busy)
        {
            return;
        }

        // DEC-48: a button that has the keyboard is switched off while it works, so the keyboard goes to the next sensible place after.
        var had = new FrameworkElement[] { _prepare, _finalise, _pay, _undo, _addLine, _removeLine }.FirstOrDefault(KeyboardPlace.IsOn);
        _busy = true;
        ShowButtons();
        _done.Text = _problem.Text = string.Empty;
        Result<bool> saved;

        try
        {
            saved = await work();
        }
        finally
        {
            _busy = false;
        }

        await LoadAsync();

        if (saved.IsSuccess)
        {
            _done.Text = good;
        }
        else
        {
            _problem.Text = saved.Error!.Message;
        }

        if (had is not null)
        {
            var next = had == _addLine || had == _removeLine ? (FrameworkElement)_lineName
                : _table.Visibility == Visibility.Visible ? _table : _month;
            KeyboardPlace.Return(had, next);
        }
    }

    private async Task AskPrinterAsync()
    {
        var (year, month) = _months[_month.SelectedIndex];
        var read = await new ReadPayslipPrintAction(_parts.Store).RunAsync(_user, year, month);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            return;
        }

        _toPrint = read.Value!;
        _printMessage.Text = string.Empty;
        _printNow.IsEnabled = false;
        _side.IsOpen = true;
        var printers = await new PrintPayslipsAction(_parts.Paper, _parts.Pc).PrintersAsync(_user);

        if (!printers.IsSuccess)
        {
            Tell(printers.Error!.Message);
            return;
        }

        _printer.ItemsSource = printers.Value.All;
        _printer.SelectedItem = printers.Value.First;
        var has = printers.Value.All.Count > 0;
        _printerField.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _printNow.IsEnabled = has;

        if (!has)
        {
            Tell("This PC has no printer. You can save the payslips as a PDF.");
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (has ? (Control)_printer : _pdf).Focus());
    }

    private async Task PrintAsync()
    {
        _printMessage.Text = string.Empty;
        var printed = await new PrintPayslipsAction(_parts.Paper, _parts.Pc).PrintAsync(_user, _toPrint, _printer.SelectedItem as string);

        if (printed is { IsSuccess: true, Value.Printed: true })
        {
            _side.IsOpen = false;
            _done.Text = "The payslips were sent to the printer.";
            return;
        }

        Tell(printed.IsSuccess ? printed.Value.Message : printed.Error!.Message);
    }

    private async Task SavePdfAsync()
    {
        _printMessage.Text = string.Empty;
        var (year, month) = _months[_month.SelectedIndex];

        if (ChooseWhere($"Payslips {year:D4}-{month:D2}.pdf") is not { } path)
        {
            return;
        }

        var saved = await new PrintPayslipsAction(_parts.Paper, _parts.Pc).SavePdfAsync(_user, _toPrint, path);

        if (saved.IsSuccess)
        {
            _side.IsOpen = false;
            _done.Text = "The payslips are saved.";
            return;
        }

        Tell(saved.Error!.Message);
    }

    private void Tell(string text)
    {
        _printMessage.Kind = MessageKind.Problem;
        _printMessage.Text = text;
    }

    // The latest 24 months. The month before this one is chosen, because that is the one being paid.
    private void FillMonths()
    {
        _filling = true;
        var first = new DateOnly(_parts.Clock.Today.Year, _parts.Clock.Today.Month, 1);
        var names = new List<string>();

        for (var back = 0; back < 24; back++)
        {
            var day = first.AddMonths(-back);
            _months.Add((day.Year, day.Month));
            names.Add(PayrollRules.MonthName(day.Year, day.Month));
        }

        _month.ItemsSource = names;
        _month.SelectedIndex = 1;
        _filling = false;
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];

    private sealed class PayslipLineView(PayslipRow row)
    {
        public PayslipRow Row => row;

        public string Name => row.Name;

        public string Days => $"{row.PayableHalfDays / 2.0:0.#} of {row.DaysInMonth}";

        public string Earnings => IndianFormat.Rupees(row.Earnings);

        public string Deductions => IndianFormat.Rupees(row.Deductions);

        public string Advance => row.Advance.Paise == 0 ? string.Empty : IndianFormat.Rupees(row.Advance);

        public string Net => IndianFormat.Rupees(row.Net);

        public string Paid => row.PaidOn is { } on ? $"{IndianFormat.Date(on)}, {PayrollText.Mode(row.PaidMode)}" : string.Empty;
    }

    private sealed class LineView(PayslipLine line)
    {
        public PayslipLine Line => line;

        public string Name => line.Kind == PartKind.Deduction ? $"{line.Name} (taken off)" : line.Name;

        public string Amount => IndianFormat.Rupees(line.Amount);
    }
}
