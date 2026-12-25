using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>A hidden box for a password, with a Show button and the Caps Lock hint.</summary>
public partial class SecretField : UserControl
{
    public SecretField()
    {
        InitializeComponent();
        PreviewKeyUp += (_, _) => Hint();
        IsKeyboardFocusWithinChanged += (_, _) => Hint();
    }

    public string Value => IsShown ? Shown.Text : Hidden.Password;

    public int MaxLength
    {
        get => Hidden.MaxLength;
        set => Hidden.MaxLength = Shown.MaxLength = value;
    }

    /// <summary>What a screen reader calls the box.</summary>
    public string Label
    {
        get => AutomationProperties.GetName(Hidden);
        set
        {
            AutomationProperties.SetName(Hidden, value);
            AutomationProperties.SetName(Shown, value);
            AutomationProperties.SetName(Reveal, $"Show {value}");
        }
    }

    private bool IsShown => Shown.Visibility == Visibility.Visible;

    public void Clear()
    {
        Hidden.Clear();
        Shown.Clear();
    }

    public void Type(string value)
    {
        Hidden.Password = value;
        Shown.Text = value;
    }

    public void TakeCursor()
    {
        Control box = IsShown ? Shown : Hidden;
        box.Focus();
    }

    private void OnReveal(object sender, RoutedEventArgs e)
    {
        var show = !IsShown;
        Type(Value);
        Shown.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Hidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        Reveal.Content = show ? "Hide" : "Show";
    }

    private void Hint() => Caps.Visibility = IsKeyboardFocusWithin && Keyboard.IsKeyToggled(Key.CapsLock)
        ? Visibility.Visible
        : Visibility.Collapsed;
}
