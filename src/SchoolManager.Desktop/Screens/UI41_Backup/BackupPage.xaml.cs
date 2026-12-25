using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

/// <summary>What UI-41 needs from the app. The questions to the user can be answered by checks.</summary>
public sealed record BackupParts(
    CurrentUser User, IDailyData Data, IBackupPlace Place, IBackups Backups, IUnitOfWorkFactory Units,
    IRecoveryKeys Keys, BackupRunner Runner, IClock Clock)
{
    /// <summary>Opens the restore window, with the chosen backup if there is one.</summary>
    public required Action<string?> Restore { get; init; }

    /// <summary>Prints the new Recovery Key. True if it was sent to a printer.</summary>
    public required Func<string, bool> PrintKey { get; init; }

    /// <summary>For the top bar and the red message on Home.</summary>
    public required Action<BackupStatus> StatusChanged { get; init; }

    public Func<IReadOnlyList<UsbDrive>> Drives { get; init; } = UsbDrives.Find;

    /// <summary>Asks for the backup folder, starting at the one given. Null if the user cancels.</summary>
    public Func<string, string?> AskFolder { get; init; } = start =>
    {
        var box = new OpenFolderDialog { Title = "Choose a folder for the backups" };

        if (Directory.Exists(start))
        {
            box.InitialDirectory = start;
        }

        return box.ShowDialog() == true ? box.FolderName : null;
    };

    /// <summary>Whether the user wants another folder, when the disk of the old one is not there.</summary>
    public Func<Window?, bool> AskOtherFolder { get; init; } = owner => ConfirmBox.Ask(
        owner, "The backup folder cannot be found", "Connect its disk, or choose another folder for the backups.",
        "Choose a folder", "Cancel");
}

/// <summary>UI-41: back up, copy to USB, restore, check the history and make a new Recovery Key.</summary>
public partial class BackupPage : UserControl, IPageFooter
{
    private readonly BackupParts _parts;
    private BackupOverview? _shown;
    private bool _busy;

    public BackupPage(BackupParts parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = parts;
        InitializeComponent();
        MainButton = new Button { Content = "Back up now" };
        MainButton.SetResourceReference(StyleProperty, "MainButton");
        MainButton.Click += async (_, _) => await BackUpAsync();
        Usb.Click += async (_, _) => await CopyToUsbAsync();
        History.Click += async (_, _) => await CheckHistoryAsync();
        NewKey.Click += (_, _) => MakeNewKey();
        Restore.Click += (_, _) =>
        {
            Say(null, null);
            _parts.Restore((List.SelectedItem as Line)?.Path);
        };

        var principal = RolePermissions.For(parts.User.Role, RestoreBackupAction.Permission) == Grant.Yes;
        Restore.Visibility = NewKey.Visibility = principal ? Visibility.Visible : Visibility.Collapsed;

        async void Load(object sender, RoutedEventArgs e)
        {
            Loaded -= Load;
            await RefreshAsync();
        }

        Loaded += Load;
    }

    public Button MainButton { get; }

    // The button never changes, so nobody has to be told.
    public event EventHandler? MainButtonChanged
    {
        add { }
        remove { }
    }

    public async Task BackUpAsync()
    {
        Say(null, null);

        if (_busy || await FolderAsync() is not { } folder)
        {
            return;
        }

        await WorkAsync("Making a backup. Please wait.", MainButton, async () =>
        {
            var made = await _parts.Runner.AloneAsync(() => new MakeBackupAction(_parts.Backups).RunAsync(_parts.User, folder));
            Say(made.IsSuccess ? "The backup is ready." : null, made.Error);
            await RefreshAsync();
        });
    }

    public async Task CopyToUsbAsync()
    {
        Say(null, null);

        if (_busy)
        {
            return;
        }

        var box = new UsbBox(_parts.Drives, _parts.Place.DatabaseBytes * 2) { Owner = Window.GetWindow(this) };

        if (box.ShowDialog() == true && box.Chosen is { } drive)
        {
            await CopyToAsync(drive);
        }
    }

    public Task CopyToAsync(UsbDrive drive)
    {
        ArgumentNullException.ThrowIfNull(drive);

        return WorkAsync("Copying to USB. Please wait, and do not take the USB drive out.", Usb, async () =>
        {
            var made = await _parts.Runner.AloneAsync(
                () => new CopyBackupToUsbAction(_parts.Backups).RunAsync(_parts.User, drive.BackupFolder));
            Say(
                made.IsSuccess
                    ? $"The backup was copied to {drive.Name}. Eject it in Windows before you take it out."
                    : null,
                made.Error);
            await RefreshAsync();
        });
    }

    public Task CheckHistoryAsync()
    {
        Say(null, null);

        return WorkAsync("Checking the history. Please wait.", History, async () =>
        {
            var bad = await new CheckHistoryAction(_parts.Units).RunAsync(_parts.User);

            if (!bad.IsSuccess)
            {
                Say(null, bad.Error);
            }
            else if (bad.Value is { } row)
            {
                Problem.Text = $"Row {IndianFormat.Count(row)} of the history was changed, or a row before it was removed. "
                    + "Keep all your backups and ask for help.";
            }
            else
            {
                Say("The history is good. No row was changed, or removed from the middle.", null);
            }
        });
    }

    /// <summary>Shows what the data and the backup folder say now.</summary>
    public async Task RefreshAsync()
    {
        var read = await new ShowBackupsAction(_parts.Data, _parts.Place, _parts.Clock).RunAsync(_parts.User);

        if (!read.IsSuccess)
        {
            // A message about the work just done stays.
            if (Problem.Text.Length == 0)
            {
                Problem.Text = read.Error!.Message;
            }

            return;
        }

        var now = _shown = read.Value;
        Last.Text = Moment(now.Facts.LastBackupAt, "None yet")
            + (now.Status.Failed ? ". The last try did not work." : string.Empty);
        LastUsb.Text = Moment(now.Facts.LastUsbAt, "None yet");
        Next.Text = !now.Status.SetUp ? "Choose a backup folder first, with Back up now."
            : now.NextAt is { } next ? Written(next)
            : "Within the hour";
        var lines = now.Files.Select(file => new Line(file)).ToList();
        List.ItemsSource = lines;
        List.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        AboutList.Visibility = now.FolderRead && lines.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        AboutList.Text = now.FolderRead
            ? "No backups on this PC yet."
            : "The backup folder could not be read. Check that its disk is connected.";
        _parts.StatusChanged(now.Status);
    }

    // The folder for "Back up now". Asked for if none is set (DEC-37), or if its disk is not on this PC,
    // as after a move to a new PC. Null if there is none, and the reason is on the screen.
    private async Task<string?> FolderAsync()
    {
        if (_shown is null)
        {
            await RefreshAsync();
        }

        if (_shown is not { } shown)
        {
            return null;
        }

        if (shown.Status.SetUp
            && (Directory.Exists(Path.GetPathRoot(shown.Facts.Folder)) || !_parts.AskOtherFolder(Window.GetWindow(this))))
        {
            return shown.Facts.Folder;
        }

        if (_parts.AskFolder(_parts.Place.OwnBackupFolder) is not { } folder)
        {
            Problem.Text = "No backup was made. Choose a folder for the backups first.";
            return null;
        }

        var saved = await new ChooseBackupFolderAction(_parts.Units).RunAsync(_parts.User, folder);
        Say(null, saved.Error);
        return saved.IsSuccess ? folder : null;
    }

    private void MakeNewKey()
    {
        Say(null, null);
        var action = new NewRecoveryKeyAction(_parts.Keys);
        var made = action.Make(_parts.User);

        if (!made.IsSuccess)
        {
            Say(null, made.Error);
            return;
        }

        // No backup may be made while the copy of the key is changing.
        var box = new RecoveryKeyBox(
            made.Value, _parts.PrintKey,
            typed => _parts.Runner.AloneAsync(() => action.SaveAsync(_parts.User, made.Value, typed)))
        {
            Owner = Window.GetWindow(this),
        };
        box.ShowDialog();

        if (box.Saved)
        {
            Say("The new Recovery Key is in use. Press Back up now, so that a backup opens with it.", null);
        }
    }

    // One thing at a time. The keyboard returns to the button that was pressed (DEC-48).
    private async Task WorkAsync(string words, Button pressed, Func<Task> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        Doing.Text = words;
        Working.Visibility = Visibility.Visible;
        MainButton.IsEnabled = Buttons.IsEnabled = false;

        try
        {
            await work();
        }
        finally
        {
            _busy = false;
            Working.Visibility = Visibility.Collapsed;
            MainButton.IsEnabled = Buttons.IsEnabled = true;

            // Not if the user has gone to another page meanwhile.
            if (IsVisible)
            {
                KeyboardPlace.Return(pressed, pressed);
                (Problem.Text.Length > 0 ? Problem : Done).BringIntoView();
            }
        }
    }

    private void Say(string? done, AppError? problem)
    {
        Done.Text = done ?? string.Empty;
        Problem.Text = problem?.Message ?? string.Empty;
    }

    private static string Moment(DateTimeOffset? at, string none) =>
        at is { } known ? Written(known.ToLocalTime().DateTime) : none;

    private static string Written(DateTime local) =>
        $"{IndianFormat.Date(DateOnly.FromDateTime(local))}, {IndianFormat.Time(TimeOnly.FromDateTime(local))}";

    /// <summary>One row of the list.</summary>
    private sealed class Line(BackupOnPc file)
    {
        public string Path => file.Path;

        public DateTime MadeAt => file.MadeAt;

        public string Made => Written(file.MadeAt);

        public long SizeBytes => file.SizeBytes;

        public string Size => FileSize.Text(file.SizeBytes);

        public string Kind => file.Kind switch
        {
            BackupKind.Daily => "Daily",
            BackupKind.Usb => "USB copy",
            BackupKind.PreUpdate => "Before an update",
            BackupKind.PreRestore => "Before a restore",
            _ => "Back up now",
        };
    }
}
