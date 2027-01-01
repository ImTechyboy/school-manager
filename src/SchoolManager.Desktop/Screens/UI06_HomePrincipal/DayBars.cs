using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI06_HomePrincipal;

/// <summary>
/// The money of each of the last 14 days as bars of plain shapes. The numbers show on hover, and as a small
/// table for those who use the keyboard.
/// </summary>
public sealed class DayBars : StackPanel
{
    public const string Nothing = "No money was collected in these 14 days.";

    private const double Tallest = 140;

    public DayBars(IReadOnlyList<DayMoney> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var most = Math.Max(1, days.Max(day => day.Received.Paise));
        var bars = new UniformGrid { Rows = 1, MaxWidth = 616, HorizontalAlignment = HorizontalAlignment.Stretch, Name = "Bars" };

        foreach (var day in days)
        {
            var bar = new Border
            {
                Height = day.Received.Paise <= 0 ? 1 : Math.Max(3, Tallest * day.Received.Paise / most),
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Margin = new Thickness(4, 0, 4, 0),
            };
            bar.SetResourceReference(Border.BackgroundProperty, "Primary");
            var under = FormParts.Text(day.Day.Day.ToString(CultureInfo.InvariantCulture), "Label");
            under.HorizontalAlignment = HorizontalAlignment.Center;
            var column = new StackPanel { MinWidth = 22, Background = System.Windows.Media.Brushes.Transparent };
            column.Children.Add(new Grid { Height = Tallest, Children = { bar } });
            column.Children.Add(under);
            column.ToolTip = $"{IndianFormat.Date(day.Day)}: {IndianFormat.Rupees(day.Received)}";
            bars.Children.Add(column);
        }

        AutomationProperties.SetName(bars, "Money collected each day for the last 14 days");
        var table = HomeView.Table(
            ["Day", "Collected"],
            days.Select(day => (IReadOnlyList<string>)[IndianFormat.Date(day.Day), IndianFormat.Rupees(day.Received)]),
            1);
        table.Name = "DayTable";
        table.Visibility = Visibility.Collapsed;
        table.Margin = new Thickness(0, 8, 0, 0);
        Button show = null!;
        show = FormParts.Button("Show as a table", "QuietButton", () =>
        {
            var on = table.Visibility != Visibility.Visible;
            table.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            show.Content = on ? "Hide the table" : "Show as a table";
        });
        show.Name = "ShowTable";
        show.HorizontalAlignment = HorizontalAlignment.Left;

        Children.Add(bars);

        if (days.All(day => day.Received == Money.Zero))
        {
            Children.Add(FormParts.Text(Nothing, below: 8));
        }

        Children.Add(show);
        Children.Add(table);
    }
}
