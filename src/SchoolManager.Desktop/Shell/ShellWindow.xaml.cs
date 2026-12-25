using System.ComponentModel;
using System.Windows;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Shell;

public partial class ShellWindow : Window
{
    public ShellWindow() => InitializeComponent();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (!e.Cancel && UnsavedWork.In(this) && !ConfirmBox.LeaveWithoutSaving(this))
        {
            e.Cancel = true;
        }
    }
}
