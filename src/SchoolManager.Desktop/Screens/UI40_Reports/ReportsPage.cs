using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI40_Reports;

/// <summary>UI-40: links to the reports that this role may export, in groups. A report opens in their place.</summary>
public sealed class ReportsPage : UserControl, IPageFooter, IFitsNarrow
{
    public const string NoReports = "There are no reports for you yet.";

    private readonly ReportParts _parts;
    private readonly CurrentUser _user;
    private readonly WrapPanel _links = new() { Name = "ReportLinks" };

    public ReportsPage(ReportParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;

        foreach (var group in ReportList.For(user.Role).GroupBy(report => report.Group))
        {
            var lines = new StackPanel();

            foreach (var report in group)
            {
                lines.Children.Add(Link(report));
            }

            var card = FormParts.Card(group.Key, lines);
            card.Width = CardWidth;
            card.Margin = new Thickness(0, 0, 16, 16);
            card.VerticalAlignment = VerticalAlignment.Top;
            _links.Children.Add(card);
        }

        if (_links.Children.Count == 0)
        {
            _links.Children.Add(FormParts.Text(NoReports));
        }

        // A window of half a screen is narrower than a card and its margin: the card takes the width that is there (Issue 253).
        _links.SizeChanged += (_, e) =>
        {
            foreach (var card in _links.Children.OfType<Border>())
            {
                card.Width = Math.Clamp(e.NewSize.Width - 16, 200, CardWidth);
            }
        };
        Content = _links;
    }

    private const double CardWidth = 440;

    public event EventHandler? MainButtonChanged;

    /// <summary>
    /// Issue 253 (DEC-155): the links fit a narrow window. An open report does not yet (its choices, preview and paper are made for the wide page):
    /// it keeps the least width and the sideways scroll.
    /// </summary>
    public bool FitsNarrow => Content is not ReportView;

    /// <summary>Null while the links are shown.</summary>
    public ReportView? Report => Content as ReportView;

    public Button? MainButton => null;

    public Button? PrintButton => Report?.PrintButton;

    /// <summary>Opens a report of this role on a period, as a number on Home does.</summary>
    public void Open(ReportKind kind, FirstPeriod first)
    {
        if (ReportList.For(_user.Role).FirstOrDefault(report => report.Kind == kind) is { } report)
        {
            Open(report with { First = first });
        }
    }

    private Button Link(ReportInfo report)
    {
        var words = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        words.Children.Add(FormParts.Text(report.Title, "SectionTitle"));
        words.Children.Add(FormParts.Text(report.Help, "Label"));
        var link = FormParts.Button(string.Empty, "QuietButton", () => Open(report));
        link.Name = $"Open{report.Kind}";
        link.Content = words;
        link.Height = double.NaN;
        link.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(link, report.Title);
        AutomationProperties.SetHelpText(link, report.Help);
        return link;
    }

    private void Open(ReportInfo report)
    {
        var view = new ReportView(_parts, _user, report);
        view.BackAsked += (_, _) =>
        {
            Show(_links);
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                (LogicalTreeHelper.FindLogicalNode(_links, $"Open{report.Kind}") as Button)?.Focus());
        };
        Show(view);
    }

    private void Show(FrameworkElement part)
    {
        Content = part;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
