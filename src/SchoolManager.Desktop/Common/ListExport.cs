using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;

namespace SchoolManager.Desktop.Common;

/// <summary>What makes the reports, and what prints and saves them.</summary>
public sealed record ReportParts(ReportMaker Maker, ReportOutput Output);

/// <summary>
/// Excel and Print of a List page, only for a role that may export it (DEC-71). The page adds
/// <see cref="Drawer"/> over the list.
/// </summary>
public sealed class ListExport
{
    private readonly ListPage _list;
    private readonly Drawer _other;
    private readonly Func<Task<Result<ReportTable>>> _make;
    private readonly MessageBar _message = new() { Name = "ListMessage", Margin = new Thickness(0, 0, 0, 8) };
    private bool _busy;

    /// <param name="other">The page's own drawer, which is closed first.</param>
    /// <param name="make">Makes the table of all rows that the filters show, in the order of the screen.</param>
    public ListExport(ListPage list, ReportParts parts, CurrentUser user, Drawer other, Func<Task<Result<ReportTable>>> make)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(parts);
        _list = list;
        _other = other;
        _make = make;
        Drawer = new ExportDrawer(parts.Output, user);
        Drawer.Said += (_, news) => Tell(news.IsGood, news.Text);

        // The button that opened it was off meanwhile, so it does not have the keyboard any more.
        Drawer.Closed += (_, _) => list.PrintButton?.Focus();
        list.CanExport = true;
        list.ExcelClicked += async (_, _) => await RunAsync(Drawer.SaveExcelAsync, () => list.ExcelButton);
        list.PrintClicked += async (_, _) => await RunAsync(Drawer.AskPrinterAsync, () => list.PrintButton);
    }

    public ExportDrawer Drawer { get; }

    public Button? PrintButton => Drawer.IsOpen ? Drawer.PrintNow : _list.PrintButton;

    public bool IsReady => !_busy && Drawer.IsReady;

    /// <summary>The filters, with the place for news above them.</summary>
    public StackPanel Under(UIElement filters)
    {
        var top = new StackPanel();
        top.Children.Add(_message);
        top.Children.Add(filters);
        return top;
    }

    private async Task RunAsync(Func<ReportTable, Task> work, Func<Button?> pressed)
    {
        if (_busy || !_other.RequestClose())
        {
            return;
        }

        _message.Text = string.Empty;
        _busy = true;
        _list.IsExportOn = false;

        try
        {
            var made = await _make();

            if (!made.IsSuccess)
            {
                Tell(false, made.Error!.Message);
            }
            else if (_list.State == ListState.Rows)
            {
                await work(made.Value);
            }
        }
        finally
        {
            _busy = false;
            _list.IsExportOn = true;
        }

        if (!Drawer.IsOpen)
        {
            pressed()?.Focus();
        }
    }

    private void Tell(bool isGood, string text)
    {
        _message.Kind = isGood ? MessageKind.Success : MessageKind.Problem;
        _message.Text = text;
    }
}
