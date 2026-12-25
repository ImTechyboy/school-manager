using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>UI-03 step 1 on a PC with no school yet.</summary>
public partial class LicenceStep : UserControl
{
    public LicenceStep()
    {
        InitializeComponent();
        Restore.Click += (_, _) => Chosen?.Invoke(this, true);
        Leave.Click += (_, _) => Chosen?.Invoke(this, false);
        Loaded += (_, _) => Restore.Focus();
    }

    /// <summary>True for "Restore a backup", false for "Close".</summary>
    public event EventHandler<bool>? Chosen;
}
