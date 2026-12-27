using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolManager.LicenceMaker;

namespace LicenceMakerWindow;

/// <summary>The one window of the licence maker. All the rules are in <see cref="MakerSteps"/>.</summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        KeyFile.Text = MakerSteps.Recall();
    }

    private void OnBrowseKey(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose the private key file", CheckFileExists = true };

        if (dialog.ShowDialog(this) == true)
        {
            KeyFile.Text = dialog.FileName;
            MakerSteps.Remember(dialog.FileName);
        }
    }

    // A key on the screen belongs to the file and name it was made with, so changing either clears it.
    private void ClearKey()
    {
        LicenceKey.Text = "";
        CopyKey.IsEnabled = false;
        Message.Text = "";
    }

    private void OnKeyFileChanged(object sender, TextChangedEventArgs e) => ClearKey();

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        var cleaned = MakerSteps.CleanName(SchoolName.Text);
        CleanedName.Text = cleaned.Length == 0 ? "" : "The key will be for: " + cleaned;
        ClearKey();
    }

    private void OnMake(object sender, RoutedEventArgs e)
    {
        var result = MakerSteps.MakeKey(KeyFile.Text, SchoolName.Text);
        LicenceKey.Text = result.Worked ? result.Text : "";
        CopyKey.IsEnabled = result.Worked;
        Message.Text = result.Worked ? "Licence key made." : result.Text;
    }

    private void OnCopyKey(object sender, RoutedEventArgs e) => CopyText(LicenceKey.Text, Message);

    private void OnUnderstandChanged(object sender, RoutedEventArgs e) =>
        CreatePair.IsEnabled = Understand.IsChecked == true;

    private void OnCreatePair(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Save the new private key as", OverwritePrompt = false };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var result = MakerSteps.NewKeyPair(dialog.FileName, Understand.IsChecked == true);
        PublicKey.Text = result.Worked ? result.Text : "";
        CopyPublic.IsEnabled = result.Worked;
        PairMessage.Text = result.Worked
            ? "New private key saved. Keep a safe copy of that file and never share it. Copy the public key for the program. Part 1 still uses the private key file chosen there, not this new one."
            : result.Text;

        if (result.Worked)
        {
            Understand.IsChecked = false;
        }
    }

    private void OnCopyPublic(object sender, RoutedEventArgs e) => CopyText(PublicKey.Text, PairMessage);

    private static void CopyText(string text, TextBlock message)
    {
        try
        {
            Clipboard.SetText(text);
            message.Text = "Copied.";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            message.Text = "Windows would not let the text be copied. Select it and press Ctrl+C.";
        }
    }
}
