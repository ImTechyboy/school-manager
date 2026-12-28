using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>
/// The Attendance tab of UI-11: for each school year the percentage, the days of each kind, the months, and the days absent.
/// It reads when it is first shown.
/// </summary>
internal sealed class AttendanceTab : UserControl
{
    public const string NoMarks = "No attendance has been marked for this student yet.";

    private readonly Func<Task<Result<IReadOnlyList<AttendanceYear>>>> _read;
    private readonly StackPanel _page = new() { MaxWidth = 800, HorizontalAlignment = HorizontalAlignment.Left };

    public AttendanceTab(Func<Task<Result<IReadOnlyList<AttendanceYear>>>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
        Focusable = false;
        Content = _page;
        _page.Children.Add(FormParts.Text("Reading attendance...", "Label"));
        Loaded += async (_, _) => await ShowAsync();
    }

    /// <summary>Done when the years are on the page.</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    private Task ShowAsync() => Ready = ReadAsync();

    private async Task ReadAsync()
    {
        var years = await _read();
        _page.Children.Clear();

        if (!years.IsSuccess)
        {
            _page.Children.Add(FormParts.Text(years.Error!.Message));
            return;
        }

        if (years.Value.Count == 0 || years.Value.All(year => year.Months.Count == 0))
        {
            _page.Children.Add(FormParts.Text(NoMarks));
            return;
        }

        foreach (var year in years.Value.Where(year => year.Months.Count > 0))
        {
            Add(year);
        }
    }

    private void Add(AttendanceYear year)
    {
        var block = new StackPanel { Margin = new Thickness(0, 0, 0, 24) };
        block.Children.Add(FormParts.Text($"{year.Year}, {year.Class}", "SectionTitle"));
        block.Children.Add(FormParts.Text(
            year.Percent is { } percent ? $"{percent}% attendance" : "No school days marked",
            "BigNumber"));
        block.Children.Add(FormParts.Text(
            $"Present {year.Present}, late {year.Late}, half day {year.HalfDay}, absent {year.Absent}, leave {year.Leave}", "Label"));

        var months = new Grid { Margin = new Thickness(0, 10, 0, 6) };

        for (var column = 0; column < 7; column++)
        {
            months.ColumnDefinitions.Add(new ColumnDefinition { Width = column == 0 ? new GridLength(1.6, GridUnitType.Star) : new GridLength(1, GridUnitType.Star) });
        }

        Row(months, 0, ["Month", "Present", "Late", "Half day", "Absent", "Leave", "%"], bold: true);

        for (var at = 0; at < year.Months.Count; at++)
        {
            var month = year.Months[at];
            Row(
                months, at + 1,
                [month.Name, Number(month.Present), Number(month.Late), Number(month.HalfDay), Number(month.Absent), Number(month.Leave),
                    month.Percent is { } value ? $"{value}%" : string.Empty],
                bold: false);
        }

        block.Children.Add(months);

        if (year.AbsentOn.Count > 0)
        {
            block.Children.Add(FormParts.Text("Days absent", "Label"));
            block.Children.Add(FormParts.Text(string.Join(", ", year.AbsentOn.Select(day => IndianFormat.Date(day)))));
        }

        _page.Children.Add(block);
    }

    private static string Number(int count) => IndianFormat.Count(count);

    private static void Row(Grid grid, int row, string[] cells, bool bold)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var column = 0; column < cells.Length; column++)
        {
            var text = FormParts.Text(cells[column], bold ? "TableHeading" : "Body");

            text.Margin = new Thickness(0, 2, 8, 2);
            text.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Grid.SetRow(text, row);
            Grid.SetColumn(text, column);
            grid.Children.Add(text);
        }
    }
}
