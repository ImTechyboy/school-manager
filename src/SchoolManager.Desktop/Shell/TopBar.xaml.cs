using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Shell;

public partial class TopBar : UserControl
{
    public TopBar()
    {
        InitializeComponent();
        ShowBackups(null);
    }

    /// <summary>"Offline • Last backup: ...", in the warning colour with an icon when it is old.</summary>
    public void ShowBackups(BackupStatus? status)
    {
        var last = status?.LastBackupAt is { } at ? IndianFormat.DayAndTime(at.ToLocalTime().DateTime) : "none yet";
        var old = status is { Old: true };

        BackupText.Text = $"Offline • Last backup: {last}";
        BackupText.SetResourceReference(TextBlock.ForegroundProperty, old ? "Warning" : "TextMuted");
        OldIcon.Visibility = old ? Visibility.Visible : Visibility.Collapsed;
    }
}
