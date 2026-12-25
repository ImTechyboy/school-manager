using System.Windows.Controls;
using SchoolManager.Application.Reports;

namespace SchoolManager.Desktop.Screens.UI46_About;

/// <summary>UI-46: the version, the licence and the problem report. The licence key is never shown.</summary>
public partial class AboutView : UserControl
{
    public AboutView(ProblemReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        InitializeComponent();
        Version.Text = $"Version {report.AppVersion}";
        Loaded += async (_, _) => Licence.Text = await Task.Run(report.LicenceLine);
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
