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

    /// <summary>
    /// In a window of half a screen the name of the app and the name of the user give their room to the buttons, which must all
    /// stay in view (Issue 236).
    /// </summary>
    public bool Compact
    {
        set
        {
            var shown = value ? Visibility.Collapsed : Visibility.Visible;
            AppName.Visibility = shown;
            UserName.Visibility = shown;
        }
    }

    /// <summary>"Offline • Last backup: ...", in the warning colour with an icon when it is old.</summary>
    public void ShowBackups(BackupStatus? status)
    {
        var last = status?.LastBackupAt is { } at ? IndianFormat.DayAndTime(at.ToLocalTime().DateTime) : "none yet";
        var old = status is { Old: true };

        BackupText.Text = $"Offline • Last backup: {last}";
        BackupText.ToolTip = BackupText.Text;
        BackupText.SetResourceReference(TextBlock.ForegroundProperty, old ? "Warning" : "TextMuted");
        OldIcon.Visibility = old ? Visibility.Visible : Visibility.Collapsed;
    }
}
