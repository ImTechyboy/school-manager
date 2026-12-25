using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>UI-01 "Unlock this PC" (DEC-41).</summary>
public partial class UnlockView : UserControl
{
    private readonly UnlockData _unlock;

    public UnlockView(UnlockData unlock, string why)
    {
        _unlock = unlock;
        InitializeComponent();
        Why.Text = why;
        Loaded += (_, _) => Answer.TakeCursor();
    }

    /// <summary>The data is open again, or a restore may be offered. The box has done its work.</summary>
    public event EventHandler<UnlockReport>? Done;

    public async Task UnlockAsync()
    {
        var answer = Answer.Value;
        Unlock.IsEnabled = false;
        Problem.Text = string.Empty;
        var report = await Task.Run(() => _unlock.Unlock(answer));
        Unlock.IsEnabled = true;

        if (report.State == UnlockState.Unlocked || report.MayOfferRestore)
        {
            Done?.Invoke(this, report);
            return;
        }

        Problem.Text = report.Message ?? string.Empty;
        Answer.Clear();
        Answer.TakeCursor();
    }

    private async void OnUnlock(object sender, RoutedEventArgs e) => await UnlockAsync();
}
