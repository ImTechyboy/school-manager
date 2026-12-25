using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using SchoolManager.Application.Backup;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

public enum RestoreEnd
{
    /// <summary>Nothing was replaced. The app goes on.</summary>
    None,

    /// <summary>The app must start again to use the restored data.</summary>
    Restored,

    /// <summary>The old data could not be put back yet. The app must close and save nothing (DEC-37).</summary>
    MustClose,
}

/// <summary>
/// The steps of a restore (UI-41): the file and its password, what is inside, the word RESTORE, then
/// the restore itself. The same window opens from the Backup page and before login (DEC-36).
/// </summary>
public partial class RestoreWindow : Window
{
    public const string TheWord = "RESTORE";

    // The messages of ARCHITECTURE.md section 6, for an error nobody expected.
    private const string CouldNotRead =
        "The backup file could not be read. Check that the disk is connected, then try again.";
    private const string CouldNotRestore = "The backup could not be restored. Your current data has not changed.";

    private readonly IRestoreSteps _steps;
    private readonly string _folder;
    private string? _file;
    private IOpenedBackup? _opened;
    private bool _replacing;
    private bool _closed;

    /// <param name="folder">Where "Choose file" starts.</param>
    /// <param name="file">The backup chosen in the list, if any.</param>
    /// <param name="whatHappens">What becomes of the data on this PC.</param>
    public RestoreWindow(IRestoreSteps steps, string folder, string? file, string whatHappens)
    {
        _steps = steps;
        _folder = folder;
        PickFile = AskForFile;
        InitializeComponent();
        WhatHappens.Text = whatHappens;
        Use(file);
        Choose.Click += (_, _) =>
        {
            if (PickFile() is { } picked)
            {
                Use(picked);
                Problem.Text = string.Empty;
                Secret.TakeCursor();
            }
        };
        Check.Click += async (_, _) => await CheckAsync();
        Back.Click += (_, _) => StartOver(string.Empty);
        Word.TextChanged += (_, _) => Restore.IsEnabled = Word.Text.Trim() == TheWord;
        Restore.Click += async (_, _) => await RestoreAsync();
        Finish.Click += (_, _) => Close();
        Loaded += (_, _) => TakeCursor();
    }

    public RestoreEnd End { get; private set; }

    /// <summary>Called before the data is replaced, to let other work with it end.</summary>
    public Func<Task>? BeforeReplacing { get; init; }

    /// <summary>Called after a restore that failed and changed nothing.</summary>
    public Action? NotReplaced { get; init; }

    /// <summary>For an error nobody expected. The user sees only the plain message.</summary>
    public Action<Exception>? Log { get; init; }

    /// <summary>Asks for the file. Checks give their own.</summary>
    public Func<string?> PickFile { get; set; }

    public async Task CheckAsync()
    {
        Problem.Text = string.Empty;

        if (_file is null)
        {
            Problem.Text = "Choose a backup file first.";
            Choose.Focus();
            return;
        }

        if (Secret.Value.Length == 0)
        {
            Problem.Text = "Enter the backup password or Recovery Key.";
            Secret.TakeCursor();
            return;
        }

        var (file, secret) = (_file, Secret.Value);
        ShowWork("Checking the backup. Please wait.");

        try
        {
            var opened = await _steps.OpenAsync(file, secret);

            // The window can be closed while the backup is checked. The unlocked copy must not stay.
            if (_closed)
            {
                if (opened.IsSuccess)
                {
                    opened.Value.Dispose();
                }

                return;
            }

            if (!opened.IsSuccess)
            {
                StartOver(opened.Error!.Message);
                return;
            }

            _opened = opened.Value;
        }
        catch (Exception error)
        {
            Log?.Invoke(error);
            StartOver(CouldNotRead);
            return;
        }

        var inside = _opened.Contents;
        var made = inside.MadeAt.ToLocalTime().DateTime;
        School.Text = inside.SchoolName.Length > 0 ? inside.SchoolName : "No name yet";
        MadeAt.Text = $"{IndianFormat.Date(DateOnly.FromDateTime(made))}, {IndianFormat.Time(TimeOnly.FromDateTime(made))}";
        AnotherSchool.Text = inside.FromAnotherSchool
            ? "This backup has another school's name. Restoring it replaces the data of the school on this PC."
            : string.Empty;
        Word.Clear();
        Show(Confirming);
        Word.Focus();
    }

    public async Task RestoreAsync()
    {
        if (_opened is not { } backup || Word.Text.Trim() != TheWord)
        {
            return;
        }

        _replacing = true;
        ShowWork("Restoring the backup. Please wait, and do not switch off the PC.");
        string problem;

        try
        {
            if (BeforeReplacing is { } before)
            {
                await before();
            }

            var restored = await _steps.RestoreAsync(backup);

            if (restored.IsSuccess)
            {
                EndWith(RestoreEnd.Restored, "The backup was restored. School Manager will now start again.", "Start again");
                return;
            }

            problem = restored.Error!.Message;

            if (restored.Error.MustClose)
            {
                EndWith(RestoreEnd.MustClose, problem, "Close School Manager");
                return;
            }
        }
        catch (Exception error)
        {
            // The old data was put back before the error was passed on.
            Log?.Invoke(error);
            problem = CouldNotRestore;
        }

        // The working copy may be used up, so the file is opened again before another try (DEC-37).
        _replacing = false;
        NotReplaced?.Invoke();
        StartOver(problem);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= _replacing;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _closed = true;
        Forget();
    }

    private void EndWith(RestoreEnd end, string message, string button)
    {
        _replacing = false;
        End = end;
        Result.Text = message;
        Finish.Content = button;
        Finish.IsDefault = Finish.IsCancel = true;
        Show(Ended);
        Finish.Focus();
    }

    private void StartOver(string problem)
    {
        Forget();
        Secret.Clear();
        Problem.Text = problem;
        Show(Choosing);
        TakeCursor();
    }

    private void Forget()
    {
        _opened?.Dispose();
        _opened = null;
    }

    private void TakeCursor()
    {
        if (_file is null)
        {
            Choose.Focus();
        }
        else
        {
            Secret.TakeCursor();
        }
    }

    private void ShowWork(string words)
    {
        Doing.Text = words;
        Show(Working);
    }

    private void Show(FrameworkElement step)
    {
        foreach (var one in new FrameworkElement[] { Choosing, Confirming, Working, Ended })
        {
            one.Visibility = one == step ? Visibility.Visible : Visibility.Collapsed;
        }

        // Enter works only for the step on the screen, and never starts the restore by itself.
        Check.IsDefault = step == Choosing;
        Cancel.IsCancel = step == Choosing;
        Back.IsCancel = step == Confirming;
        UpdateLayout();
    }

    private void Use(string? file)
    {
        _file = file;
        FileName.Text = file is null ? "No file chosen" : Path.GetFileName(file);
    }

    private string? AskForFile()
    {
        var box = new OpenFileDialog { Title = "Choose a backup", Filter = "School Manager backup|*.smbackup" };

        if (Directory.Exists(_folder))
        {
            box.InitialDirectory = _folder;
        }

        return box.ShowDialog(this) == true ? box.FileName : null;
    }
}
