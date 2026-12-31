using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>What <see cref="ExportDrawer"/> has done, or could not do.</summary>
public sealed record ExportNews(bool IsGood, string Text);

/// <summary>
/// Prints a report or a list, or saves it as a file. It lies over the page, and shows nothing but a drawer that
/// asks for the printer. The page says the news, because the drawer is closed by then.
/// </summary>
public sealed class ExportDrawer : Grid
{
    private const string ExcelFiles = "Excel files|*.xlsx";
    private const string PdfFiles = "PDF files|*.pdf";

    private readonly ReportOutput _output;
    private readonly CurrentUser _user;
    private readonly Drawer _side = new() { Name = "ExportSide", Title = "Print" };
    private readonly TextBlock _about = FormParts.Text(string.Empty, below: 12);
    private readonly ComboBox _printer = FormParts.List([]);
    private readonly FieldLabel _printerField = new() { Label = "Printer" };
    private readonly MessageBar _message = new() { Name = "ExportMessage", Margin = new Thickness(0, 12, 0, 0) };
    private readonly Button _pdf;
    private ReportTable? _table;
    private bool _busy;

    public ExportDrawer(ReportOutput output, CurrentUser user)
    {
        _output = output;
        _user = user;
        _printer.Name = "ExportPrinter";
        _printerField.Content = _printer;
        PrintNow = FormParts.Button("Print", "MainButton", async () => await PrintAsync());
        PrintNow.Name = "ExportPrint";
        _pdf = FormParts.Button("Save as PDF", "SecondButton", async () => await SavePdfFromSideAsync());
        _pdf.Name = "ExportPdf";
        _pdf.Margin = new Thickness(0, 0, 8, 0);
        var fields = new StackPanel();
        fields.Children.Add(_about);
        fields.Children.Add(_printerField);
        fields.Children.Add(_message);
        _side.Content = fields;
        _side.Buttons = FormParts.Row(_pdf, PrintNow);
        _side.Closed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
        Children.Add(_side);
    }

    /// <summary>The element that gives way to the panel, as <see cref="Drawer.Beside"/>.</summary>
    public FrameworkElement? Beside
    {
        get => _side.Beside;
        set => _side.Beside = value;
    }

    /// <summary>A part that also gives way to the panel, as <see cref="Drawer.KeepClear"/> (Issue 253).</summary>
    public void KeepClear(FrameworkElement part) => _side.KeepClear(part);

    public event EventHandler<ExportNews>? Said;

    public event EventHandler? Closed;

    /// <summary>Printing or saving starts or ends. The page switches its buttons off meanwhile.</summary>
    public event EventHandler? BusyChanged;

    public bool IsOpen => _side.IsOpen;

    public Button PrintNow { get; }

    /// <summary>Closes the drawer, unless it is printing or saving.</summary>
    public bool RequestClose() => !_busy && _side.RequestClose();

    public bool IsReady => !_busy;

    /// <summary>Asks where to save a file, given its name and its kind. Replaced only by checks.</summary>
    public Func<string, string, string?> ChooseWhere { get; set; } = (name, kind) =>
    {
        var box = new SaveFileDialog { FileName = name, DefaultExt = kind == PdfFiles ? ".pdf" : ".xlsx", Filter = kind };
        return box.ShowDialog() == true ? box.FileName : null;
    };

    /// <summary>Opens the drawer with the printers of this PC.</summary>
    public async Task AskPrinterAsync(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        if (!ReportOutput.FitsPaper(table))
        {
            Said?.Invoke(this, new(false, ReportOutput.TooMany));
            return;
        }

        _table = table;
        _message.Text = string.Empty;
        _about.Text = $"{table.Title}, {table.About}: {Rows(table)} on A4.";
        PrintNow.IsEnabled = false;
        _side.IsOpen = true;
        SetBusy(true);
        var printers = await _output.PrintersAsync(_user, table);
        SetBusy(false);

        if (!printers.IsSuccess)
        {
            Tell(printers.Error!.Message);
            return;
        }

        var hasPrinter = printers.Value.All.Count > 0;
        _printer.ItemsSource = printers.Value.All;
        _printer.SelectedItem = printers.Value.First;
        _printerField.Visibility = hasPrinter ? Visibility.Visible : Visibility.Collapsed;
        PrintNow.IsEnabled = hasPrinter;

        if (!hasPrinter)
        {
            Tell("This PC has no printer. You can save it as a PDF.");
        }

        // After the drawer has put the cursor in its first box, which was off while the printers were read.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (hasPrinter ? (Control)_printer : _pdf).Focus());
    }

    public Task SaveExcelAsync(ReportTable table) => SaveAsync(table, ExcelFiles, ".xlsx", _output.SaveExcelAsync);

    public async Task SavePdfAsync(ReportTable table)
    {
        // Said before the place is asked for.
        if (ReportOutput.FitsPaper(table))
        {
            await SaveAsync(table, PdfFiles, ".pdf", _output.SavePdfAsync);
        }
        else
        {
            Said?.Invoke(this, new(false, ReportOutput.TooMany));
        }
    }

    private async Task SaveAsync(
        ReportTable table, string kind, string ending, Func<CurrentUser, ReportTable, string, Task<Result>> save)
    {
        ArgumentNullException.ThrowIfNull(table);
        var day = table.Head.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (ChooseWhere($"{table.Title} {day}{ending}", kind) is not { } path)
        {
            return;
        }

        SetBusy(true);
        var saved = await save(_user, table, path);
        SetBusy(false);

        if (saved.IsSuccess)
        {
            _side.IsOpen = false;
            Said?.Invoke(this, new(true, $"Saved: {table.Title}, {Rows(table)}."));
        }
        else if (_side.IsOpen)
        {
            Tell(saved.Error!.Message);
        }
        else
        {
            Said?.Invoke(this, new(false, saved.Error!.Message));
        }
    }

    private async Task PrintAsync()
    {
        _message.Text = string.Empty;
        SetBusy(true);
        var printed = await _output.PrintAsync(_user, _table!, _printer.SelectedItem as string);
        SetBusy(false);

        if (printed is { IsSuccess: true, Value.Printed: true })
        {
            _side.IsOpen = false;
            Said?.Invoke(this, new(true, $"Sent to the printer: {_table!.Title}."));
            return;
        }

        Tell(printed.IsSuccess ? printed.Value.Message : printed.Error!.Message);
        PrintNow.Focus();
    }

    private async Task SavePdfFromSideAsync()
    {
        _message.Text = string.Empty;
        await SavePdfAsync(_table!);

        if (_side.IsOpen)
        {
            _pdf.Focus();
        }
    }

    private void Tell(string text)
    {
        _message.Kind = MessageKind.Problem;
        _message.Text = text;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _side.IsEnabled = !busy;
        BusyChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Rows(ReportTable table) =>
        table.Rows.Count == 1 ? "1 row" : $"{IndianFormat.Count(table.Rows.Count)} rows";
}
