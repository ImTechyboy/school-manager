using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI40_Reports;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // Issue 253 part 2 (DEC-155): the Reports page, the links, in a window of half a screen. No sideways scroll, every card inside the window, and nothing cut.
    // An open report too: the choices above the paper, the paper's own box, and Print, PDF and Excel reached by scrolling down. Existing checks, no new test ID.
    // The reports that show no paper with this fixture: four ask for a class or an exam first, and the two of payroll have no pay in it (the Windows run of 76af23c1
    // showed a paper for the other thirteen, at 960, 683 and 546).
    private static readonly HashSet<ReportKind> AsksFirst =
        [ReportKind.MonthlyRegister, ReportKind.LowAttendance, ReportKind.ClassResults, ReportKind.SubjectAverages, ReportKind.SalaryRegister, ReportKind.Advances];

    // The widest paper, a month of attendance with 31 days, in the frame of an open report at 683 and 546: the frame is what the report gives the paper (the
    // width its columns need) and every amount, day and percent stays in one piece (BUG-773, BUG-781).
    private static IEnumerable<string> NarrowRegister(ThemeService themes)
    {
        var problems = new List<string>();

        foreach (var room in new[] { 412.0, 535.0, 872.0 })
        {
            var paper = new PaperTable { Height = 520 };
            var frame = new ScrollViewer { Width = room, Height = 540, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = paper };
            var window = new Window { Content = frame, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, ShowInTaskbar = false };
            window.Show();
            paper.Show(RegisterTable());

            // What ReportView.FitPaper does when the room is less than the columns need.
            paper.Width = room < paper.Needed ? paper.Needed : double.NaN;
            Settle(window);

            foreach (var text in Below(paper).OfType<TextBlock>().Where(text => text.IsVisible && text.Text.Length is > 0 and < 6))
            {
                var one = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                Typography.SetNumeralAlignment(one, Typography.GetNumeralAlignment(text));
                one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                if (one.DesiredSize.Width > text.ActualWidth + 0.5)
                {
                    problems.Add($"the register in {room:0} wide: {text.Text} is broken in two");
                }
            }

            window.Close();
        }

        return problems;
    }

    private static IEnumerable<string> NarrowReports(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var (width, height) in new[] { (1366, 720), (960, 720), (683, 720), (546, 576), (540, 560) })
        {
            var size = $"reports {width}";
            var (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height);
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                problems.Add($"{size}: the page scrolls sideways");
            }

            var cards = ((Panel)page.Content).Children.OfType<FrameworkElement>().ToList();

            if (cards.Count == 0)
            {
                problems.Add($"{size}: the page has no cards");
            }

            foreach (var card in cards)
            {
                var right = card.TranslatePoint(new Point(card.ActualWidth, 0), scroll).X;

                if (right > scroll.ViewportWidth + 0.5)
                {
                    problems.Add($"{size}: a card of the reports is cut off by the window ({right:0} of {scroll.ViewportWidth:0})");
                }
            }

            problems.AddRange(CutTall(window, size));

            if (width is 683 or 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"reports-half-{width}.png"));
            }

            window.Close();

            // Every report that the principal opens, at 683 and 546: the page does not scroll sideways, the paper keeps its columns whole (only its own frame
            // scrolls sideways), the choices stand above it, it has at least 260 high, and Print, PDF and Excel are inside the window (BUG-773, BUG-775).
            var shown = 0;
            var kinds = width is 960 or 683 or 546
                ? "DailyCollection FeeTypes UnpaidFees Discounts CancelledReceipts Refunds Cheques DailyBook Expenses ClassList Admissions Left Birthdays MonthlyRegister LowAttendance ClassResults SubjectAverages SalaryRegister Advances"
                    .Split(' ').Select(Enum.Parse<ReportKind>).ToList()
                : [ReportKind.DailyCollection];

            foreach (var kind in kinds)
            {
                (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height);
                scroll = (ScrollViewer)window.FindName("PageScroll");
                ShellCheck.Click(Named<Button>(page, $"Open{kind}"));
                Settle(window);
                var view = page.Report!;
                size = $"open report {kind} {width}";

                // Only the reports that ask for a class or an exam first show no paper here (each is opened on its own in ReportsCheck, and the 31-day register
                // is proved below). Any other report that shows none is a problem.
                var isShown = false;

                for (var wait = 0; wait < 40 && !isShown; wait++)
                {
                    isShown = view.IsReady && view.Table is not null;
                    ShellCheck.Pump();
                    Thread.Sleep(100);
                }

                if (!isShown)
                {
                    if (!AsksFirst.Contains(kind))
                    {
                        problems.Add($"open report {kind} {width}: no paper is shown");
                    }

                    window.Close();
                    continue;
                }

                Settle(window);
                shown++;

                if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
                {
                    problems.Add($"{size}: the page scrolls sideways");
                }

                var frame = Named<ScrollViewer>(view, "PaperFrame");
                var choices = GalleryCheck.Elements(view).OfType<ReportPage>().Single();
                var stacked = width < 760;

                if (choices.IsStacked != stacked)
                {
                    problems.Add($"{size}: the choices are {(choices.IsStacked ? "above" : "beside")} the paper");
                }

                if (stacked && frame.ActualHeight < 255)
                {
                    problems.Add($"{size}: the paper has only {frame.ActualHeight:0} high");
                }

                foreach (var part in new FrameworkElement[] { frame, choices.ExcelButton!, choices.PdfButton!, choices.PrintButton! })
                {
                    var edge = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X;

                    if (edge > scroll.ViewportWidth + 0.5)
                    {
                        problems.Add($"{size}: {part.Name.Replace("PART_", string.Empty, StringComparison.Ordinal)} is cut off by the window ({edge:0} of {scroll.ViewportWidth:0})");
                    }
                }

                // No amount, date or receipt number is broken in two, as in WholeWords. The frame may scroll sideways, so the words are measured, not looked at.
                foreach (var text in Below(Named<ListBox>(view, "PaperLines")).OfType<TextBlock>())
                {
                    if (text.Text.Length is 0 or > 14 || text.Text.Contains(' ', StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var one = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                    one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                    if (one.DesiredSize.Width > text.ActualWidth + 0.5)
                    {
                        problems.Add($"{size}: {text.Text} is broken in two");
                    }
                }

                if (kind == ReportKind.DailyCollection)
                {
                    problems.AddRange(CutTall(window, size));

                    if (width is 683 or 546)
                    {
                        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"report-half-{width}.png"));
                    }
                }

                window.Close();
            }

        }

        problems.AddRange(NarrowRegister(themes));
        return problems;
    }
}
