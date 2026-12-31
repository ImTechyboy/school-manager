using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI15_Unpaid;

/// <summary>Where UI-15 reads, prints and saves.</summary>
public sealed record UnpaidParts(IUnpaidFees Store, IReminderPaper Paper, IPhoneListFile Phones, IPcSettings Pc);

/// <summary>
/// UI-15: who owes money, with reminder slips and a phone list. Both are for the ticked students, or for the
/// whole list if nobody is ticked.
/// </summary>
public sealed class UnpaidView : UserControl, IPageFooter, IFitsNarrow
{
    private const string ExcelFiles = "Excel files|*.xlsx";
    private const string PdfFiles = "PDF files|*.pdf";

    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(250);
    private static readonly int[] Late = [1, 15, 30, 60, 90];

    private readonly CurrentUser _user;
    private readonly ReadUnpaidFeesAction _read;
    private readonly ReminderSlipsAction _slips;
    private readonly SavePhoneListAction _phones;
    private readonly ListPage _list = new() { EmptyText = "Nobody owes fees. Well done!", LoadingText = "Adding up unpaid fees..." };
    private readonly ListTable _table = new() { Name = "Unpaid" };
    private readonly ComboBox _class = FormParts.List([]);
    private readonly ComboBox _late = FormParts.List([]);
    private readonly MoneyBox _smallest = new MoneyBox { Name = "Smallest", MaxLength = 12 }.With("InputBox");
    private readonly CheckBox _all = FormParts.Tick("Tick all");
    private readonly TextBlock _note = FormParts.Text(string.Empty, "Label");
    private readonly MessageBar _message = new() { Name = "Message", Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _print;
    private readonly Button _excel;
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly Drawer _side = new() { Name = "PrintSide", Title = "Print reminder slips" };
    private readonly TextBlock _about = FormParts.Text(string.Empty, below: 12);
    private readonly ComboBox _printer = FormParts.List([]);
    private readonly FieldLabel _printerField = new() { Label = "Printer" };
    private readonly MessageBar _printMessage = new() { Name = "PrintMessage", Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _printNow;
    private readonly Button _pdf;
    private readonly PagedRows<UnpaidLine> _rows = new PagedRows<UnpaidLine>([])
        .SortBy(nameof(UnpaidLine.Name), line => line.Name)
        .SortBy(nameof(UnpaidLine.Class), line => line.Row.ClassOrder)
        .SortBy(nameof(UnpaidLine.Phone), line => line.Phone)
        .SortBy(nameof(UnpaidLine.OldestDue), line => line.Row.OldestDue)
        .SortBy(nameof(UnpaidLine.DaysLate), line => line.Row.DaysLate)
        .SortBy(nameof(UnpaidLine.Total), line => line.Row.Total.Paise)
        .TotalOf(nameof(UnpaidLine.Total), line => line.Row.Total);

    private UnpaidList? _unpaid;
    private List<UnpaidLine> _lines = [];
    private UnpaidChoice? _chosen;
    private UnpaidFilter? _shown;
    private bool _filling;
    private bool _loading;
    private bool _busy;

    public UnpaidView(UnpaidParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _user = user;
        _read = new ReadUnpaidFeesAction(parts.Store);
        _slips = new ReminderSlipsAction(parts.Paper, parts.Pc);
        _phones = new SavePhoneListAction(parts.Phones);
        Focusable = false;
        _class.Name = "Class";
        _late.Name = "DaysLate";
        _all.Name = "TickAll";
        _printer.Name = "Printer";
        _printerField.Content = _printer;

        _excel = FormParts.Button("Excel phone list", "SecondButton", async () => await SaveExcelAsync());
        _excel.Name = "PhoneList";
        _print = FormParts.Button("Print reminder slips", "SecondButton", async () => await OpenPrintAsync());
        _print.Name = "PrintSlips";
        _print.Margin = new Thickness(8, 0, 0, 0);
        _printNow = FormParts.Button("Print", "MainButton", async () => await PrintAsync());
        _printNow.Name = "PrintNow";
        _pdf = FormParts.Button("Save as PDF", "SecondButton", async () => await SavePdfAsync());
        _pdf.Name = "SavePdf";
        _pdf.Margin = new Thickness(0, 0, 8, 0);

        FillTable();
        _filling = true;
        _late.ItemsSource = Late.Select(days => new Pick<int>(days, days == 1 ? "1 day or more" : $"{days} days or more"))
            .Prepend(new Pick<int>(0, "Any")).ToList();
        _late.SelectedIndex = 0;
        FillClasses();
        _filling = false;

        _list.Filters = Top();
        _list.Table = _table;
        _list.Source = _rows;

        if (RolePermissions.For(user.Role, ReminderSlipsAction.Permission) == Grant.Yes)
        {
            _list.Actions = FormParts.Row(_excel, _print);
        }

        _list.RetryClicked += async (_, _) => await LoadAsync();
        _list.ClearFiltersClicked += (_, _) => Clear();
        _side.Content = Side();
        _side.Buttons = FormParts.Row(_pdf, _printNow);

        var page = new Grid();
        _side.Beside = _table;

        // The boxes above the list stay clear of the open panel, as the list does (Issue 253).
        _side.KeepClear((FrameworkElement)_list.Filters!);
        page.Children.Add(_list);
        page.Children.Add(_side);
        Content = page;
        PageRoom.Fill(this);

        _class.SelectionChanged += (_, _) => Filter();
        _late.SelectionChanged += (_, _) => Filter();
        _smallest.TextChanged += (_, _) =>
        {
            if (!_filling)
            {
                _typing.Stop();
                _typing.Start();
            }
        };
        _typing.Tick += (_, _) => Filter();
        _all.Click += (_, _) => TickAll(_all.IsChecked == true);
        Loaded += OnFirstLoaded;
        Unloaded += (_, _) => _typing.Stop();
    }

    /// <summary>Collect was pressed in the row of this student (UI-14).</summary>
    public event EventHandler<long>? CollectAsked;

    // The buttons stand under the table, so the footer stays empty.
    event EventHandler? IPageFooter.MainButtonChanged
    {
        add { }
        remove { }
    }

    /// <summary>Issue 253 (DEC-155): the boxes wrap, the spare columns are hidden, the open panel leaves the boxes clear.</summary>
    public bool FitsNarrow => true;

    public Button? MainButton => null;

    public Button? PrintButton => _side.IsOpen ? _printNow : _print;

    /// <summary>False while the list is being read, or something is printed or saved.</summary>
    public bool IsReady => !_busy && !_loading && _unpaid is not null;

    /// <summary>Asks where to save a file, given its name and its kind. Replaced only by checks.</summary>
    public Func<string, string, string?> ChooseWhere { get; set; } = (name, kind) =>
    {
        var box = new SaveFileDialog { FileName = name, DefaultExt = kind == PdfFiles ? ".pdf" : ".xlsx", Filter = kind };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Reads the list again, for example after a payment. The filters and the ticks stay.</summary>
    public async Task LoadAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _list.State = ListState.Loading;
        ShowNote();
        var read = await _read.RunAsync(_user);
        _loading = false;

        if (!read.IsSuccess)
        {
            _list.State = ListState.Error;
            ShowNote();
            return;
        }

        var ticked = _lines.Where(line => line.IsTicked).Select(line => line.Row.Id).ToHashSet();
        _unpaid = read.Value;
        _lines = [.. _unpaid.Rows.Select(row => new UnpaidLine(row) { IsTicked = ticked.Contains(row.Id) })];
        _lines.ForEach(line => line.PropertyChanged += OnTicked);
        _filling = true;
        FillClasses();
        _filling = false;
        _shown = null;
        Filter();
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        await LoadAsync();
    }

    private void FillTable()
    {
        var box = new FrameworkElementFactory(typeof(CheckBox));
        box.SetValue(StyleProperty, Look("Tick"));
        box.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        box.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        box.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(UnpaidLine.IsTicked))
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        box.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(UnpaidLine.TickLabel)) { Mode = BindingMode.OneWay });
        _table.Columns.Add(PartColumn("Tick", box, 64));
        var student = FormParts.Column("Student", nameof(UnpaidLine.Name), 3, wraps: true);
        student.MinWidth = 120;
        var classColumn = FormParts.Column("Class", nameof(UnpaidLine.Class), 2, wraps: true);
        var phone = FormParts.Column("Phone", nameof(UnpaidLine.Phone), 115, isShare: false);
        var oldest = FormParts.Column("Oldest due", nameof(UnpaidLine.OldestDue), 120, isShare: false);
        var late = FormParts.Column("Days late", nameof(UnpaidLine.DaysLate), 100, isShare: false, isNumber: true);
        _table.Columns.Add(student);
        _table.Columns.Add(classColumn);
        _table.Columns.Add(phone);
        _table.Columns.Add(oldest);
        _table.Columns.Add(late);

        // When a side panel narrows the table, these go first, so the amounts and headings stay whole.
        _table.Spare.Add(phone);
        _table.Spare.Add(oldest);
        _table.Spare.Add(classColumn);
        _table.Spare.Add(late);
        _table.Columns.Add(FormParts.Column("Total due", nameof(UnpaidLine.Total), 120, isShare: false, isNumber: true));

        if (RolePermissions.For(_user.Role, CollectFeeAction.Permission) == Grant.Yes)
        {
            var collect = new FrameworkElementFactory(typeof(Button));
            collect.SetValue(ContentProperty, "Collect");
            collect.SetValue(HeightProperty, 32.0);
            collect.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            collect.SetResourceReference(StyleProperty, "SecondButton");
            collect.SetBinding(
                AutomationProperties.NameProperty, new Binding(nameof(UnpaidLine.CollectLabel)) { Mode = BindingMode.OneWay });
            collect.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((sender, _) =>
                CollectAsked?.Invoke(this, ((UnpaidLine)((Button)sender).DataContext).Row.Id)));
            _table.Columns.Add(PartColumn(string.Empty, collect, 110));
        }

        _table.Source = _rows;

        // A click anywhere on the row ticks it, and so does Enter.
        _table.RowOpened += (_, row) =>
        {
            var line = (UnpaidLine)row;
            line.IsTicked = !line.IsTicked;
        };
    }

    private static DataGridTemplateColumn PartColumn(string heading, FrameworkElementFactory part, double width) => new()
    {
        Header = heading,
        CanUserSort = false,
        HeaderStyle = Look("ColumnHeading"),
        CellTemplate = new DataTemplate { VisualTree = part },
        Width = new DataGridLength(width),
    };

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);

    // The filters in one row, and under it what the two buttons will use.
    private StackPanel Top()
    {
        var filters = new FilterRow();
        filters.Children.Add(Field("Class", _class, 200));
        filters.Children.Add(Field("Days late", _late, 170));
        filters.Children.Add(Field("Smallest amount", _smallest, 170));
        var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        _all.Margin = new Thickness(0, 0, 16, 0);
        _all.VerticalAlignment = VerticalAlignment.Center;
        _note.Name = "Note";
        _note.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_all, Dock.Left);
        line.Children.Add(_all);
        line.Children.Add(_note);
        var top = new StackPanel();
        top.Children.Add(_message);
        top.Children.Add(filters);
        top.Children.Add(line);
        return top;
    }

    private static FieldLabel Field(string label, Control box, double width) =>
        new() { Label = label, Content = box, Width = width, Margin = new Thickness(0, 0, 12, 0) };

    private StackPanel Side()
    {
        var fields = new StackPanel();
        fields.Children.Add(_about);
        fields.Children.Add(_printerField);
        fields.Children.Add(_printMessage);
        return fields;
    }

    // The classes of those who owe, so that no class leads to an empty list.
    private void FillClasses()
    {
        var chosen = Chosen();
        var classes = new List<Pick<long?>> { new(null, "All classes") };
        classes.AddRange(_lines.Where(line => line.Row.ClassId is not null).DistinctBy(line => line.Row.ClassId)
            .Select(line => new Pick<long?>(line.Row.ClassId, line.Row.ClassLevel!)));
        _class.ItemsSource = classes;
        _class.SelectedItem = classes.FirstOrDefault(one => one.Value == chosen) ?? classes[0];
    }

    private long? Chosen() => (_class.SelectedItem as Pick<long?>)?.Value;

    private void Filter()
    {
        _typing.Stop();

        if (_filling || _loading || _unpaid is null)
        {
            return;
        }

        // An amount that cannot be read is said under its box, and filters nothing.
        var filter = new UnpaidFilter(
            Chosen(), (_late.SelectedItem as Pick<int>)?.Value ?? 0, _smallest.Amount ?? Money.Zero);

        // The box also writes the same amount with commas. That must not go back to page 1.
        if (filter == _shown)
        {
            return;
        }

        _shown = filter;
        _rows.Replace(_lines.Where(line => filter.Fits(line.Row)));
        _list.State = _rows.Count > 0 ? ListState.Rows : _lines.Count > 0 ? ListState.NoMatch : ListState.Empty;
        ShowNote();
    }

    private void Clear()
    {
        _filling = true;
        _class.SelectedIndex = 0;
        _late.SelectedIndex = 0;
        _smallest.Text = string.Empty;
        _filling = false;
        Filter();
        _class.Focus();
    }

    private void TickAll(bool tick)
    {
        _filling = true;

        foreach (var line in _rows.All)
        {
            line.IsTicked = tick;
        }

        _filling = false;
        ShowNote();
    }

    private void OnTicked(object? sender, PropertyChangedEventArgs e)
    {
        if (!_filling)
        {
            ShowNote();
        }
    }

    // A tick on a student that the filters hide does not count.
    private void ShowNote()
    {
        var isShown = _list.State == ListState.Rows;
        var ticked = isShown ? _rows.All.Count(line => line.IsTicked) : 0;
        _all.Visibility = isShown ? Visibility.Visible : Visibility.Hidden;
        _all.IsChecked = isShown && ticked == _rows.Count;
        _excel.IsEnabled = _print.IsEnabled = isShown && !_busy;
        _note.Text = !isShown ? string.Empty
            : ticked == 0 ? $"Nobody is ticked. The slips and the phone list are for all {Students(_rows.Count)} in the list."
            : $"The slips and the phone list are for the {Students(ticked)} ticked.";
    }

    private static string Students(int count) => $"{IndianFormat.Count(count)} {(count == 1 ? "student" : "students")}";

    private UnpaidChoice Choice()
    {
        // A button pressed right after typing an amount is for the list with that amount (BUG-130).
        if (_typing.IsEnabled)
        {
            Filter();
        }

        var ticked = _rows.All.Where(line => line.IsTicked).ToList();
        return new UnpaidChoice(_unpaid!, [.. (ticked.Count > 0 ? ticked : _rows.All).Select(line => line.Row)]);
    }

    private string FileName(string what, string ending) =>
        $"{what} {_unpaid!.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{ending}";

    private async Task SaveExcelAsync()
    {
        _message.Text = string.Empty;
        var choice = Choice();

        if (choice.Rows.Count == 0)
        {
            return;
        }

        if (ChooseWhere(FileName("Unpaid fees", ".xlsx"), ExcelFiles) is not { } path)
        {
            return;
        }

        SetBusy(true);
        var saved = await _phones.RunAsync(_user, choice, path);
        SetBusy(false);
        Tell(_message, saved.IsSuccess, saved.IsSuccess
            ? $"The phone list of {Students(choice.Rows.Count)} is saved."
            : saved.Error!.Message);
        _excel.Focus();
    }

    private async Task OpenPrintAsync()
    {
        _message.Text = string.Empty;
        _printMessage.Text = string.Empty;
        var choice = _chosen = Choice();

        if (choice.Rows.Count == 0)
        {
            return;
        }

        var pages = (choice.Rows.Count + 2) / 3;
        var isTooMany = choice.Rows.Count > ReminderSlipsAction.MostSlips;
        _about.Text = $"{Students(choice.Rows.Count)}, 3 on a page: {IndianFormat.Count(pages)} A4 {(pages == 1 ? "page" : "pages")}.";
        _printNow.IsEnabled = false;
        _pdf.IsEnabled = !isTooMany;
        _side.IsOpen = true;

        if (isTooMany)
        {
            Tell(_printMessage, false, ReminderSlipsAction.TooMany);
            return;
        }

        SetBusy(true);
        var printers = await _slips.PrintersAsync(_user);
        SetBusy(false);

        if (!printers.IsSuccess)
        {
            Tell(_printMessage, false, printers.Error!.Message);
            return;
        }

        _printer.ItemsSource = printers.Value.All;
        _printer.SelectedItem = printers.Value.First;
        _printNow.IsEnabled = printers.Value.All.Count > 0;

        var hasPrinter = printers.Value.All.Count > 0;
        _printerField.Visibility = hasPrinter ? Visibility.Visible : Visibility.Collapsed;

        if (!hasPrinter)
        {
            Tell(_printMessage, false, "This PC has no printer. You can save the slips as a PDF.");
        }

        // After the drawer has put the cursor in its first box, which was off while the printers were read.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (hasPrinter ? (Control)_printer : _pdf).Focus());
    }

    private async Task PrintAsync()
    {
        _printMessage.Text = string.Empty;
        SetBusy(true);
        var printed = await _slips.PrintAsync(_user, _chosen!, _printer.SelectedItem as string);
        SetBusy(false);

        if (printed is { IsSuccess: true, Value.Printed: true })
        {
            _side.IsOpen = false;
            Tell(_message, true, $"The slips of {Students(_chosen!.Rows.Count)} were sent to the printer.");
            return;
        }

        Tell(_printMessage, false, printed.IsSuccess ? printed.Value.Message : printed.Error!.Message);
        _printNow.Focus();
    }

    private async Task SavePdfAsync()
    {
        _printMessage.Text = string.Empty;

        if (ChooseWhere(FileName("Fee reminders", ".pdf"), PdfFiles) is not { } path)
        {
            return;
        }

        SetBusy(true);
        var saved = await _slips.SavePdfAsync(_user, _chosen!, path);
        SetBusy(false);

        if (saved.IsSuccess)
        {
            _side.IsOpen = false;
            Tell(_message, true, $"The slips of {Students(_chosen!.Rows.Count)} are saved.");
            return;
        }

        Tell(_printMessage, false, saved.Error!.Message);
        _pdf.Focus();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _side.IsEnabled = !busy;
        ShowNote();
    }

    private static void Tell(MessageBar bar, bool isGood, string text)
    {
        bar.Kind = isGood ? MessageKind.Success : MessageKind.Problem;
        bar.Text = text;
    }
}
