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
    IHistoryRecords History, IRecoveryKeys Keys, BackupRunner Runner, BackupWork Work, IClock Clock)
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
public partial class BackupPage : UserControl, IPageFooter, IFitsNarrow
{
    private readonly BackupParts _parts;
    private BackupOverview? _shown;
    private bool _wasBusy;
    private bool _mine;
    private string _notRead = string.Empty;

    /// <summary>The page wraps and gives up room at half a screen (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => true;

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

        // Work begun on an earlier visit shows here too.
        Loaded += (_, _) =>
        {
            Work.Changed -= OnWorkChanged;
            Work.Changed += OnWorkChanged;
            ShowWork();
        };
        Unloaded += (_, _) =>
        {
            Work.Changed -= OnWorkChanged;

            // Good news was seen. A problem stays until the next piece of work.
            if (Work.Doing is null && Done.Text.Length > 0)
            {
                Work.Say(null, Work.Problem);
            }
        };
    }

    public Button MainButton { get; }

    private BackupWork Work => _parts.Work;

    // The button never changes, so nobody has to be told.
    public event EventHandler? MainButtonChanged
    {
        add { }
        remove { }
    }

    public async Task BackUpAsync()
    {
        Say(null, null);

        if (Work.Doing is not null || await FolderAsync() is not { } folder)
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

        if (Work.Doing is not null)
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
            var bad = await new CheckHistoryAction(_parts.History).RunAsync(_parts.User);

            if (!bad.IsSuccess)
            {
                Say(null, bad.Error);
            }
            else if (bad.Value is { } row)
            {
                Work.Say(null, $"Row {IndianFormat.Count(row)} of the history was changed, or a row before it was removed. "
                    + "Keep all your backups and ask for help.");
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

        _notRead = read.Error?.Message ?? string.Empty;
        ShowWork();

        if (!read.IsSuccess)
        {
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
            Work.Say(null, "No backup was made. Choose a folder for the backups first.");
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

    // The keyboard returns to the button that was pressed (DEC-48).
    private async Task WorkAsync(string words, Button pressed, Func<Task> work)
    {
        if (Work.Doing is not null)
        {
            return;
        }

        _mine = true;

        try
        {
            await Work.RunAsync(words, work);
        }
        finally
        {
            _mine = false;

            // Not if the user has gone to another page meanwhile.
            if (IsVisible)
            {
                KeyboardPlace.Return(pressed, pressed);
                (Problem.Text.Length > 0 ? Problem : Done).BringIntoView();
            }
        }
    }

    private void Say(string? done, AppError? problem) => Work.Say(done, problem?.Message);

    private async void OnWorkChanged(object? sender, EventArgs e)
    {
        var ended = _wasBusy && Work.Doing is null;
        ShowWork();

        // The page that began it reads the backups again by itself.
        if (ended && !_mine)
        {
            await RefreshAsync();
        }
    }

    private void ShowWork()
    {
        _wasBusy = Work.Doing is not null;
        Doing.Text = Work.Doing ?? string.Empty;
        Working.Visibility = _wasBusy ? Visibility.Visible : Visibility.Collapsed;
        MainButton.IsEnabled = Buttons.IsEnabled = !_wasBusy;
        Done.Text = Work.Done;

        // A message about the work just done comes first.
        Problem.Text = Work.Problem.Length > 0 ? Work.Problem : _notRead;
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
