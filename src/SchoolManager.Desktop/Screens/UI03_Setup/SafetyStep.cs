using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI42_Settings;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>What step 5 needs.</summary>
/// <param name="IsDone">The step was finished earlier. Its codes are not shown again.</param>
/// <param name="SheetMayExist">The step was shown before, so an earlier sheet may be on paper.</param>
public sealed record SafetyParts(
    ISafetyStore Store, IRecoveryKeys Keys, IRecoverySheet Sheet, IClock Clock, string School, string BackupFolder,
    bool IsDone, bool SheetMayExist,
    string PrincipalUsername = "");

/// <summary>
/// Step 5: the backup password and folder, and the two codes of RULE-41. The codes are shown once
/// and printed, then hidden while part of the Recovery Key is typed back from the paper.
/// </summary>
public sealed class SafetyStep : SettingsSection
{
    public const string BothLost =
        "If the backup password and the Recovery Key are both lost, nobody can open the school's backups. "
        + "Keep the paper safe, away from this PC.";

    public const string WindowsPassword =
        "Keep a Windows login password switched on for this PC. Without it, a stolen PC can be opened.";

    public const string MovePdf =
        "The PDF is saved. It can open the school's data, so move it off this PC: copy it to a USB drive, print it, "
        + "and delete it here.";

    public const string OldSheet = "If a sheet was printed before, throw it away. Only this new one will work.";

    private const string DifferentPasswords = "The two backup passwords are not the same. Type them again.";

    private readonly SafetyParts _parts;
    private readonly SaveSafetyAction _action;
    private readonly CurrentUser _user;
    private readonly SecretField _password = new() { Name = "BackupPassword", Label = "Backup password" };
    private readonly SecretField _again = new() { Name = "BackupPasswordAgain", Label = "Backup password again" };
    private readonly TextBox _folder = Box(300);
    private readonly StackPanel _showing = new();
    private readonly StackPanel _proving = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _key = Text(string.Empty, "SectionTitle");
    private readonly TextBlock _code = Text(string.Empty, "SectionTitle");
    private readonly ComboBox _printers = FormParts.List([]);
    private readonly TextBlock _noPrinter = Text("No printer was found. Save the sheet as a PDF.");
    private readonly Button _print = Second("Print the sheet");
    private readonly Button _pdf = Second("Save as PDF");
    private readonly TextBox _typed = Box(12);
    private SafetyCodes? _codes;
    private bool _saved;

    public SafetyStep(SafetyParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = parts;
        _user = user;
        _action = new SaveSafetyAction(parts.Store, parts.Keys, parts.Sheet, parts.Clock);
        _saved = parts.IsDone;

        if (_saved)
        {
            Fields.Children.Add(Text(
                "✓ The backup password, the backup folder and the two codes are saved. They can be changed later on the Backup page.",
                "Body"));
            Fields.Children.Add(Text(WindowsPassword, "Body"));
            return;
        }

        _folder.Name = "BackupFolder";
        _folder.IsReadOnly = true;
        _folder.Text = parts.BackupFolder;
        _printers.Name = "SheetPrinter";
        _print.Name = "PrintSheet";
        _pdf.Name = "SavePdf";
        _typed.Name = "TypedBack";
        _key.Name = "RecoveryKey";
        _code.Name = "ResetCode";
        _printers.SelectionChanged += (_, _) => _print.IsEnabled = _printers.SelectedItem is not null;
        _print.Click += async (_, _) => await PrintAsync();
        _pdf.Click += async (_, _) => await SavePdfAsync();
        var choose = Second("Choose folder");
        choose.Name = "ChooseFolder";
        choose.VerticalAlignment = VerticalAlignment.Bottom;
        choose.Click += (_, _) => _folder.Text = AskFolder(_folder.Text) ?? _folder.Text;
        var show = Second("Show the codes again");
        show.Name = "ShowCodes";
        show.HorizontalAlignment = HorizontalAlignment.Left;
        show.Click += (_, _) =>
        {
            Clear();
            Prove(false);
            UpdateLayout();
            _pdf.Focus();
        };

        Fields.Children.Add(Text("Backups", "SectionTitle"));
        Fields.Children.Add(Text("A backup is made every day. This password opens the backups on another PC."));
        Fields.Children.Add(Row(
            Field("Backup password (8 characters or more)", _password), Field("Backup password again", _again)));
        Fields.Children.Add(Row(Field("Backup folder", _folder, 480), choose));

        Fields.Children.Add(Text("The two codes", "SectionTitle"));
        Fields.Children.Add(Text(BothLost, "Body"));
        Fields.Children.Add(_showing);
        Fields.Children.Add(_proving);
        Fields.Children.Add(Text(WindowsPassword, "Body"));

        if (parts.SheetMayExist)
        {
            _showing.Children.Add(Text(OldSheet));
        }

        _showing.Children.Add(Text("Print both on one sheet, then press Next. They are not shown again after this step."));
        _showing.Children.Add(Text("Recovery Key: opens the school's data and backups on a new PC"));
        _showing.Children.Add(_key);
        _showing.Children.Add(Text("Password reset code: lets the principal choose a new password, once"));
        _showing.Children.Add(_code);
        _showing.Children.Add(_noPrinter);
        _showing.Children.Add(Row(Field("Printer", _printers)));
        _showing.Children.Add(Row(_print, _pdf));

        _proving.Children.Add(Row(Field("Last 6 characters of the Recovery Key, from your paper", _typed, 420)));
        _proving.Children.Add(show);
    }

    /// <summary>A folder, or null. Screen checks answer here.</summary>
    public Func<string, string?> AskFolder { get; set; } = AskForFolder;

    /// <summary>Where to save the PDF, or null. Screen checks answer here.</summary>
    public Func<string?> AskFile { get; set; } = AskForFile;

    protected override async Task<Result> ReadAsync()
    {
        if (_saved)
        {
            return Result.Success();
        }

        var made = _action.Make(_user, _parts.PrincipalUsername);

        if (!made.IsSuccess)
        {
            return made;
        }

        _codes = made.Value;
        _key.Text = _codes.RecoveryKey;
        _code.Text = _codes.ResetCode;
        var printers = await Task.Run(_parts.Sheet.Printers);
        _printers.ItemsSource = printers;
        _printers.SelectedIndex = printers.Count > 0 ? 0 : -1;
        _print.IsEnabled = printers.Count > 0;
        _noPrinter.Visibility = printers.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        return made;
    }

    protected override async Task<Result?> WriteAsync()
    {
        if (_saved)
        {
            return Result.Success();
        }

        if (SaveSafetyAction.Problem(_password.Value, _folder.Text) is { } problem)
        {
            return Result.Failure(problem);
        }

        if (_password.Value != _again.Value)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, DifferentPasswords));
        }

        // The first Next hides the codes, so that the characters can only come from the paper.
        if (_codes is { IsOnPaper: true } && _proving.Visibility != Visibility.Visible)
        {
            Prove(true);
            // It can take the keyboard only once it is on the screen.
            UpdateLayout();
            Wrong = _typed;
            return null;
        }

        var saved = await _action.SaveAsync(_user, _codes!, _typed.Text, _password.Value, _folder.Text);

        if (saved.IsSuccess)
        {
            _saved = true;
            _codes = null;
            _key.Text = _code.Text = string.Empty;
            _password.Clear();
            _again.Clear();
            _typed.Clear();
        }
        else if (_proving.Visibility == Visibility.Visible)
        {
            Wrong = _typed;
        }

        return saved;
    }

    // A printed sheet is of no use if the step is left, so it counts as work.
    protected override string Snapshot() => string.Join(
        '\u001f', _password.Value, _again.Value, _folder.Text, _typed.Text, _codes is { IsOnPaper: true });

    private async Task PrintAsync()
    {
        if (_printers.SelectedItem is string printer)
        {
            await PutOnPaperAsync(_print, async () =>
            {
                var printed = await _action.PrintAsync(_parts.School, _codes!, printer);
                return (printed.Printed, printed.Message);
            });
        }
    }

    private async Task SavePdfAsync()
    {
        if (AskFile() is { } path)
        {
            await PutOnPaperAsync(_pdf, async () =>
            {
                var saved = await _action.SavePdfAsync(_parts.School, _codes!, path);
                return (saved.IsSuccess, saved.Error?.Message ?? MovePdf);
            });
        }
    }

    private async Task PutOnPaperAsync(Button pressed, Func<Task<(bool Done, string Message)>> put)
    {
        Clear();
        var had = KeyboardPlace.IsOn(pressed);
        // A second press would print a second sheet.
        _showing.IsEnabled = false;

        try
        {
            var (done, message) = await put();

            if (done)
            {
                Say(message);
            }
            else
            {
                Refuse(message);
            }
        }
        finally
        {
            _showing.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(pressed, pressed);
            }
        }
    }

    private void Prove(bool proving)
    {
        _showing.Visibility = proving ? Visibility.Collapsed : Visibility.Visible;
        _proving.Visibility = proving ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string? AskForFolder(string now)
    {
        var box = new OpenFolderDialog { Title = "Choose a folder for the backups", InitialDirectory = now };

        return box.ShowDialog() == true ? box.FolderName : null;
    }

    private static string? AskForFile()
    {
        var box = new SaveFileDialog
        {
            Title = "Save the recovery sheet",
            Filter = "PDF|*.pdf",
            DefaultExt = ".pdf",
            FileName = "Recovery sheet.pdf",
        };

        return box.ShowDialog() == true ? box.FileName : null;
    }
}
