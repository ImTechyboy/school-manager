using System.ComponentModel;
using System.Windows;
using SchoolManager.Application.Common;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

/// <summary>
/// "New Recovery Key" (UI-41, RULE-41): shown once and printed, then hidden while the principal types
/// back part of it from the paper. Only then does it replace the old one.
/// </summary>
public partial class RecoveryKeyBox : Window
{
    private const string NotPrinted = "The page could not be printed. Check the printer, then try again.";

    private readonly Func<string, Task<Result>> _save;
    private bool _saving;

    /// <param name="print">True if the key was sent to a printer.</param>
    /// <param name="save">Takes what was typed back.</param>
    public RecoveryKeyBox(string key, Func<string, bool> print, Func<string, Task<Result>> save)
    {
        _save = save;
        InitializeComponent();
        Key.Text = key;
        Loaded += (_, _) => Print.Focus();
        Print.Click += (_, _) =>
        {
            Problem.Text = string.Empty;

            try
            {
                if (print(key))
                {
                    Next.Focus();
                }
            }
            // Every kind of error, or the key would be lost with the window. The app logs it.
            catch (Exception)
            {
                Problem.Text = NotPrinted;
            }
        };
        Next.Click += (_, _) => Show(proving: true);
        Back.Click += (_, _) => Show(proving: false);
        Use.Click += async (_, _) => await UseAsync();
    }

    /// <summary>True once the new key is in use.</summary>
    public bool Saved { get; private set; }

    public async Task UseAsync()
    {
        Problem.Text = string.Empty;
        // DEC-52: nothing typed while it saves is lost. The box stays open, or its answer would not be seen.
        _saving = true;
        Typed.IsEnabled = Use.IsEnabled = Back.IsEnabled = false;
        Result saved;

        try
        {
            saved = await _save(Typed.Text);
        }
        finally
        {
            _saving = false;
            Typed.IsEnabled = Use.IsEnabled = Back.IsEnabled = true;
        }

        if (saved.IsSuccess)
        {
            Saved = true;
            Close();
            return;
        }

        Problem.Text = saved.Error!.Message;
        Typed.Focus();
        Typed.SelectAll();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= _saving;
    }

    private void Show(bool proving)
    {
        Problem.Text = string.Empty;
        Showing.Visibility = proving ? Visibility.Collapsed : Visibility.Visible;
        Proving.Visibility = proving ? Visibility.Visible : Visibility.Collapsed;
        Use.IsDefault = proving;
        UpdateLayout();

        if (proving)
        {
            Typed.Clear();
            Typed.Focus();
        }
        else
        {
            Print.Focus();
        }
    }
}
