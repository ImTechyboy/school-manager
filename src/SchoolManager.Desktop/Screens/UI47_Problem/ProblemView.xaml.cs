using System.Windows.Controls;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Screens.UI46_About;

namespace SchoolManager.Desktop.Screens.UI47_Problem;

/// <summary>UI-47. It never shows technical text: the log has that, under the same number.</summary>
public partial class ProblemView : UserControl
{
    public ProblemView(string number, Action tryAgain, Action goHome, ProblemReport? report = null)
    {
        InitializeComponent();
        Message.Text = $"Something went wrong. Your saved records are safe. Error number {number}.";
        Again.Click += (_, _) => tryAgain();
        Home.Click += (_, _) => goHome();

        if (report is null)
        {
            return;
        }

        // The list of what the report holds opens under the buttons.
        Report.IsEnabled = true;
        Report.Click += async (_, _) =>
        {
            var panel = new ReportPanel(report);
            ReportPlace.Content = panel;
            Report.IsEnabled = false;
            await panel.PrepareAsync();
            Report.IsEnabled = true;
        };
    }
}
