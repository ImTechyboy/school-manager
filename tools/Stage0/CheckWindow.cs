using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Stage0;

/// <summary>
/// The buttons for the power-cut and speed checks. Open it with
/// "SchoolManager.Stage0.exe --checks". TASK-008 joins every check into one window.
/// </summary>
internal sealed class CheckWindow : Window
{
    private static readonly string Work = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SchoolManagerStage0");

    private static readonly string Results = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SchoolManagerStage0", "results.txt");

    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly Button _keepSaving;
    private Process? _writer;

    public CheckWindow()
    {
        Title = "School Manager - power-cut and speed checks";
        Width = 760;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Background");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Text");

        _keepSaving = Add("Keep saving", KeepSaving);
        Add("Check after restart", CheckAfterRestart);
        Add("50 sudden stops", SuddenStops);
        Add("Speed check", Speed);

        var page = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(_buttons, Dock.Top);
        page.Children.Add(_buttons);
        page.Children.Add(_status);
        Content = page;

        Closed += (_, _) => _writer?.Kill();
    }

    private Button Add(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.Click += async (_, _) =>
        {
            _buttons.IsEnabled = false;

            try
            {
                await action();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                or SqliteException or DatabaseException or KeyException)
            {
                _status.Text = SampleData.PlainMessage(error);
            }
            finally
            {
                _buttons.IsEnabled = true;
            }
        };
        _buttons.Children.Add(button);
        return button;
    }

    private async Task KeepSaving()
    {
        var folder = Path.Combine(Work, "power-cut");
        _status.Text = "Getting ready.";

        // Data from before is kept, so that saving can go on after a restart.
        if (await Task.Run(() => CrashCheck.Prepare(folder)) is { } problem)
        {
            _status.Text = problem;
            return;
        }

        _writer = CrashCheck.Start(folder, CrashCheck.Writer, line => Dispatcher.BeginInvoke(() =>
            _status.Text = line.StartsWith("saved ", StringComparison.Ordinal)
                ? $"Saving. Receipt {line[6..]} is saved. Now force-stop the virtual machine."
                : line));

        // Stays off while saving. Closing the window stops the writer.
        _keepSaving.IsEnabled = false;

        // The writer can end by itself, at its limit or on a full disk. It can then be started again.
        var started = _writer;
        started.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_writer == started)
            {
                _keepSaving.IsEnabled = true;
            }
        });
        started.EnableRaisingEvents = true;
    }

    private async Task CheckAfterRestart()
    {
        await StopSaving();
        var state = await Task.Run(() => CrashCheck.Check(Path.Combine(Work, "power-cut")));
        Report("Check after restart", [state.Message]);
    }

    private async Task SuddenStops()
    {
        await StopSaving();
        var result = await Task.Run(() => CrashCheck.Run(Path.Combine(Work, "sudden-stops"), 50, CrashCheck.Writer, Progress));
        Report("50 sudden stops", [result.Verdict]);
    }

    private async Task Speed()
    {
        await StopSaving();
        var lines = await Task.Run(() => SpeedCheck.Run(Path.Combine(Work, "speed"), progress: Progress));
        Report("Speed check", lines);
    }

    private async Task StopSaving()
    {
        if (_writer is { } writer)
        {
            writer.Kill();
            await writer.WaitForExitAsync();
            _writer = null;
            _keepSaving.IsEnabled = true;
        }
    }

    private void Progress(string text) => Dispatcher.BeginInvoke(() => _status.Text = text);

    private void Report(string title, IReadOnlyList<string> lines)
    {
        SpeedCheck.Save(Results, title, lines);
        _status.Text = string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine + "Saved in " + Results;
    }
}
