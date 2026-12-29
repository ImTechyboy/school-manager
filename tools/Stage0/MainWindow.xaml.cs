using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using QuestPDF.Fluent;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Desktop.Theme;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;

namespace SchoolManager.Stage0;

/// <summary>Every Stage 0 check in one window, with one report to send back (TASK-008).</summary>
public partial class MainWindow : Window
{
    private readonly ThemeService _themes;
    private readonly PrinterService _printers = new();
    private readonly string _work;
    private readonly string _stateFile;
    private readonly string _reportFile;
    private readonly Stage0State _state;
    private readonly bool _twoScreens = GetSystemMetrics(ScreenCount) > 1;

    private readonly Dictionary<string, TextBlock> _statuses = [];
    private readonly Dictionary<string, TextBlock> _details = [];

    // Off while a long check runs.
    private readonly List<Button> _actions = [];

    private readonly TextBox _writtenDown = new() { Width = 110 };
    private readonly TextBox _code = new() { Width = 420, IsReadOnly = true, Visibility = Visibility.Collapsed };
    private readonly TextBox _typedCode = new() { Width = 420 };
    private Button _keepSaving = null!;
    private Process? _writer;

    /// <summary>With a <paramref name="testFolder"/>, the automatic checks run at once and the window closes.</summary>
    internal MainWindow(ThemeService themes, string? testFolder = null)
    {
        InitializeComponent();
        _themes = themes;

        _work = testFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SchoolManagerStage0");
        var documents = testFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SchoolManagerStage0");
        _stateFile = Path.Combine(_work, "results.json");
        _reportFile = Path.Combine(documents, ReportWriter.FileName(Environment.OSVersion.Version));

        var firstRun = !File.Exists(_stateFile);
        _state = CheckList.Load(_stateFile, out var problem);

        if (firstRun)
        {
            _state.VirtualMachine = LooksVirtual();
        }

        // At 125% a 1366x768 screen is only about 1093x576, so the window may not be larger than the screen.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        Virtual.IsChecked = _state.VirtualMachine;
        Virtual.Click += (_, _) =>
        {
            _state.VirtualMachine = Virtual.IsChecked == true;
            Changed();
        };
        ListPrinters();
        OpenReport.Click += (_, _) => ShowReport();
        PrintRuler.Click += async (_, _) => await Run(PrintRulerPages);
        _actions.Add(PrintRuler);

        foreach (var row in CheckList.Rows.Where(r => r.Id != CheckList.SecondScreenRow || _twoScreens))
        {
            List.Children.Add(Row(row));
        }

        Refresh();
        Status.Text = problem ?? "";
        // Leaving the box saves a note that is still being typed.
        Closing += (_, _) =>
        {
            Keyboard.ClearFocus();

            // Closing stops the writer, so a restart after this would prove nothing.
            if (_writer is not null)
            {
                SavingHasStopped();
            }
        };
        Closed += (_, _) => _writer?.Kill();

        if (testFolder is not null)
        {
            Loaded += async (_, _) =>
            {
                await RunStart();
                Record("database", DatabaseChecks.LockedDatabase(_work));
                Record("windows-key", DatabaseChecks.WindowsKey(_work, new DpapiProtector()));
                Close();
            };
        }
    }

    private UIElement Row(CheckRow row)
    {
        var panel = new StackPanel();

        var status = new TextBlock { FontWeight = FontWeights.Bold, Width = 190, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap };
        var head = new DockPanel();
        DockPanel.SetDock(status, Dock.Right);
        head.Children.Add(status);
        head.Children.Add(new TextBlock { Text = row.Title, FontWeight = FontWeights.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(head);
        panel.Children.Add(Muted(row.Help));
        _statuses[row.Id] = status;

        var actions = new WrapPanel();

        switch (row.Id)
        {
            case "start":
                actions.Children.Add(Action("Run", RunStart));
                break;
            case "database":
                actions.Children.Add(Action("Run", () => RunOutcome(row.Id, () => DatabaseChecks.LockedDatabase(_work))));
                break;
            case "stops":
                actions.Children.Add(Action("Run", RunStops));
                break;
            case "windows-key":
                actions.Children.Add(Action("Run", () => RunOutcome(row.Id, () => DatabaseChecks.WindowsKey(_work, new DpapiProtector()))));
                break;
            case "recovery-key":
                actions.Children.Add(Action("Save key test", SaveKeyTest));
                actions.Children.Add(Action("Open key test", OpenKeyTest));
                actions.Children.Add(Labelled("Code to type on the second PC", _typedCode));
                actions.Children.Add(_code);
                break;
            case "force-stop":
                _keepSaving = Action("Keep saving", KeepSaving);
                actions.Children.Add(_keepSaving);
                actions.Children.Add(Action("Check after restart", CheckAfterRestart));
                actions.Children.Add(Labelled("Last receipt number written down", _writtenDown));
                actions.Children.Add(Action("Start this test again", StartForceStopAgain));
                panel.Children.Add(new TextBlock { Text = PowerCut.Reminder, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
                break;
            case "light" or "dark" or "scale-100" or "scale-125" or "high-contrast" or "tab-order" or "window-buttons" or CheckList.SecondScreenRow:
                actions.Children.Add(Action("Open the Collect Fee sample", OpenSample));
                break;
            case "a4-print":
                actions.Children.Add(Action("Print", () => Print(row.Id, new SampleReceiptA4())));
                break;
            case "a4-pdf":
                actions.Children.Add(Action("Save PDF", SavePdf));
                break;
            case "receipt-80mm":
                actions.Children.Add(Action("Print 80mm", () => Print(row.Id, new SampleReceiptThermal().OnA4())));
                break;
            case CheckList.SpeedRow:
                actions.Children.Add(Action("Run", RunSpeed));
                break;
        }

        panel.Children.Add(actions);

        var details = Muted("");
        _details[row.Id] = details;
        panel.Children.Add(details);

        if (row.Question is { } question)
        {
            panel.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
        }

        var answers = new WrapPanel();

        if (row.Question is not null)
        {
            answers.Children.Add(Answer("Yes", row.Id, CheckStatus.Passed));
            answers.Children.Add(Answer("No", row.Id, CheckStatus.Failed));
            answers.Children.Add(Answer("Not tested", row.Id, CheckStatus.NotTested));
        }

        var note = new TextBox { Width = 420, Text = _state.Result(row.Id).Note };
        note.LostKeyboardFocus += (_, _) =>
        {
            if (_state.Result(row.Id).Note != note.Text)
            {
                _state.Result(row.Id).Note = note.Text;
                Changed();
            }
        };
        answers.Children.Add(Labelled("Note", note));
        panel.Children.Add(answers);

        var box = new Border { Child = panel, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 0, 8, 8) };
        box.SetResourceReference(Border.BackgroundProperty, "Surface");
        box.SetResourceReference(Border.BorderBrushProperty, "Line");
        return box;
    }

    private static TextBlock Muted(string text)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
        block.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        return block;
    }

    private static FrameworkElement Labelled(string label, TextBox box)
    {
        box.SetResourceReference(StyleProperty, "InputBox");
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 6) };
        panel.Children.Add(new TextBlock { Text = label + ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        panel.Children.Add(box);
        return panel;
    }

    private Button Answer(string text, string id, CheckStatus status)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6) };
        button.SetResourceReference(StyleProperty, "SecondButton");
        button.Click += (_, _) =>
        {
            _state.Result(id).Status = status;
            Changed();
        };
        return button;
    }

    private Button Action(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6) };
        button.SetResourceReference(StyleProperty, "SecondButton");
        button.Click += async (_, _) => await Run(action);
        _actions.Add(button);
        return button;
    }

    // One action at a time: every action button is off until it ends, and a problem is shown in plain words.
    private async Task Run(Func<Task> action)
    {
        Busy(true);

        try
        {
            await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException
            or Win32Exception or ExternalException or SqliteException or DatabaseException or KeyException)
        {
            Status.Text = SampleData.PlainMessage(error);
        }
        finally
        {
            Busy(false);
        }
    }

    private void Busy(bool busy)
    {
        foreach (var button in _actions)
        {
            button.IsEnabled = !busy;
        }

        // "Keep saving" also stays off while the writer runs.
        _keepSaving.IsEnabled = !busy && _writer is not { HasExited: false };
    }

    private async Task RunStart()
    {
        await StopSaving();
        Record("start", await Task.Run(() => StartCheck.Run(Environment.ProcessPath!, Progress)));
    }

    private async Task RunOutcome(string id, Func<CheckOutcome> check)
    {
        await StopSaving();
        Status.Text = "Checking.";
        Record(id, await Task.Run(check));
    }

    private async Task RunStops()
    {
        await StopSaving();
        var result = await Task.Run(() => CrashCheck.Run(Path.Combine(_work, "sudden-stops"), 50, CrashCheck.Writer, Progress));
        var status = result.Passed ? CheckStatus.Passed : result.StopsTried == 0 ? CheckStatus.NotTested : CheckStatus.Failed;
        Record("stops", new(status, result.Verdict));
    }

    private async Task RunSpeed()
    {
        await StopSaving();
        var lines = await Task.Run(() => SpeedCheck.Run(Path.Combine(_work, "speed"), progress: Progress));

        var result = _state.Result(CheckList.SpeedRow);
        result.Status = SpeedCheck.Judge(lines);
        result.Details = [.. lines];
        Status.Text = "The speed check has ended.";
        Changed();
    }

    private async Task KeepSaving()
    {
        if (_state.SavingStarted is { } started && PowerCut.RestartedSince(started, BootedUtc()))
        {
            Status.Text = PowerCut.CheckFirst;
            return;
        }

        var folder = Path.Combine(_work, "power-cut");
        Status.Text = "Getting ready.";

        // Data from before is kept, so that saving can go on after a restart.
        if (await Task.Run(() => CrashCheck.Prepare(folder)) is { } problem)
        {
            Status.Text = problem;
            return;
        }

        // Written to disk before any saving, so that it is there after the force-stop.
        _state.SavingStarted = DateTime.UtcNow;

        if (!Changed())
        {
            return;
        }

        _writer = CrashCheck.Start(folder, CrashCheck.Writer, line => Dispatcher.BeginInvoke(() =>
            Status.Text = line.StartsWith("saved ", StringComparison.Ordinal)
                ? $"Saving. Receipt {line[6..]} is saved. Write this number down, then force-stop the virtual machine."
                : line));

        // The writer can end by itself, at its limit or on a full disk. It can then be started again.
        var writer = _writer;
        writer.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_writer == writer)
            {
                _keepSaving.IsEnabled = true;
                SavingHasStopped();
            }
        });
        writer.EnableRaisingEvents = true;
    }

    private async Task CheckAfterRestart()
    {
        if (!PowerCut.TryReadNumber(_writtenDown.Text, out var writtenDown))
        {
            Status.Text = PowerCut.TypeNumber;
            return;
        }

        // Judge is told that saving was on, so that it can say that it has now stopped.
        await StopSaving(forget: false);
        var data = await Task.Run(() => CrashCheck.Check(Path.Combine(_work, "power-cut")));
        Status.Text = PowerCut.Judge(_state, data, writtenDown, BootedUtc());
        _writtenDown.Clear();
        Changed();
    }

    private async Task StartForceStopAgain()
    {
        await StopSaving();
        PowerCut.StartAgain(_state, Path.Combine(_work, "power-cut"));
        Status.Text = "The force-stop test starts again. Press Keep saving.";
        Changed();
    }

    private async Task StopSaving(bool forget = true)
    {
        if (_writer is { } writer)
        {
            // Cleared first, so that the writer's own "ended" handler does nothing.
            _writer = null;
            writer.Kill();
            await writer.WaitForExitAsync();

            if (forget)
            {
                SavingHasStopped();
            }
        }
    }

    // A force-stop runs none of the code that calls this, so only then is the saving still remembered.
    private void SavingHasStopped()
    {
        if (_state.SavingStarted is not null)
        {
            _state.SavingStarted = null;
            Changed();
        }
    }

    private Task SaveKeyTest()
    {
        var dialog = new OpenFolderDialog { Title = "Choose where to save the key test, for example a USB stick" };

        if (dialog.ShowDialog(this) != true)
        {
            return Task.CompletedTask;
        }

        var (code, testId) = DatabaseChecks.SaveKeyTest(dialog.FolderName, new DpapiProtector());
        _state.KeyTestsMadeHere.Add(testId);
        _state.Result("recovery-key").Details.Add("A key test was saved on this PC.");
        _code.Text = code;
        _code.SetResourceReference(StyleProperty, "InputBox");
        _code.Visibility = Visibility.Visible;
        Status.Text = "Saved. Write down the code now shown in the Recovery Key row. It is not kept anywhere else.";
        Changed();
        return Task.CompletedTask;
    }

    private async Task OpenKeyTest()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder that holds the key test" };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var (folder, typed) = (dialog.FolderName, _typedCode.Text);
        var outcome = await Task.Run(() => DatabaseChecks.OpenKeyTest(folder, typed, new DpapiProtector(), _state.KeyTestsMadeHere));

        // The wrong folder, or this PC's own test, says nothing about the other PC.
        if (outcome.Status == CheckStatus.NotTested)
        {
            Status.Text = outcome.Message;
            return;
        }

        Record("recovery-key", outcome);
    }

    private Task OpenSample()
    {
        new SampleWindow(_themes).Show();
        return Task.CompletedTask;
    }

    private async Task Print(string id, QuestPDF.Infrastructure.IDocument document)
    {
        if (Printers.SelectedItem is not string printer)
        {
            Status.Text = PrinterService.NoPrinter;
            return;
        }

        var driver = DriverOf(printer);

        if (!_state.PrinterDrivers.Contains(driver))
        {
            _state.PrinterDrivers.Add(driver);
        }

        Status.Text = "Printing.";
        var printed = await Task.Run(() => _printers.Print(document, printer));
        var tries = string.Join(", ", printed.Attempts.Select(a => $"{a.Dpi} dpi {(a.Printed ? "sent" : "failed")}"));
        _state.Result(id).Details.Add($"Print: {printed.Message}{(tries.Length == 0 ? "" : $" ({tries})")}");
        AddPrintNumbers(id, printed);
        Status.Text = printed.Message;
        Changed();
    }

    /// <summary>
    /// Issue 168: three sheets. Each has seven strips, each with a bar that should be 100 mm long. Strip 0 is a plain filled bar;
    /// strips 1 to 6 are pictures of a bar sent six ways (one to six small squares under the bar). Sheet 1 is printed as the app
    /// runs, sheet 2 with system DPI awareness, sheet 3 with none (one to three small squares at the right edge).
    /// </summary>
    private async Task PrintRulerPages()
    {
        if (Printers.SelectedItem is not string printer)
        {
            Status.Text = PrinterService.NoPrinter;
            return;
        }

        Status.Text = "Printing the ruler pages.";
        var printed = await Task.Run(() => _printers.PrintRuler(printer));
        var screen = VisualTreeHelper.GetDpi(this);
        var line = FormattableString.Invariant($"Screen dpi {screen.PixelsPerInchX:0.##}x{screen.PixelsPerInchY:0.##} (scale {screen.DpiScaleX:0.###})");
        _state.Result("a4-print").Details.AddRange(printed.Notes.Select(note => $"{note}; {line}"));
        Changed();
        Status.Text = printed.Printed
            ? FormattableString.Invariant($"Three ruler sheets were sent (Windows Scale now {screen.DpiScaleX * 100:0}%). Each sheet has seven strips, each with a black bar that should be 100 mm long. Measure every bar with a ruler and write down the length, sheet by sheet and strip by strip from the top. The sheets have one, two and three small squares at the right edge. {(printed.Message == "Sent to the printer." ? "" : printed.Message)}")
            : printed.Message;
    }

    /// <summary>Issue 168: the numbers the print used and the screen's own scale. Numbers only.</summary>
    private void AddPrintNumbers(string id, PrintResult printed)
    {
        if (printed.Numbers is not { } numbers)
        {
            return;
        }

        var screen = VisualTreeHelper.GetDpi(this);
        _state.Result(id).Details.Add(
            FormattableString.Invariant($"Print numbers: {numbers.Words()}; screen dpi {screen.PixelsPerInchX:0.##}x{screen.PixelsPerInchY:0.##} (scale {screen.DpiScaleX:0.###})"));
    }

    private async Task SavePdf()
    {
        var file = Path.Combine(Path.GetDirectoryName(_reportFile)!, "stage0-receipt-a4.pdf");
        await Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            new SampleReceiptA4().GeneratePdf(file);
        });
        _state.Result("a4-pdf").Details = ["The PDF was saved."];
        Status.Text = "Saved as " + file;
        Changed();
    }

    private void Progress(string text) => Dispatcher.BeginInvoke(() => Status.Text = text);

    private void Record(string id, CheckOutcome outcome)
    {
        var result = _state.Result(id);
        result.Status = outcome.Status;
        result.Details = [outcome.Message];
        Status.Text = outcome.Message;
        Changed();
    }

    private void Refresh()
    {
        foreach (var (id, block) in _statuses)
        {
            var text = ReportWriter.StatusText(_state, id);
            block.Text = text;
            block.SetResourceReference(TextBlock.ForegroundProperty, text switch
            {
                "Passed" => "Success",
                "Failed" => "Danger",
                _ => "TextMuted",
            });
            var lines = _state.Result(id).Details;
            _details[id].Text = string.Join(Environment.NewLine, lines);
            _details[id].Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Saves the results and the report. False, with a plain message, if they could not be written.</summary>
    private bool Changed()
    {
        Refresh();

        try
        {
            CheckList.Save(_stateFile, _state);
            CheckList.WriteWhole(_reportFile, ReportWriter.Write(_state, Pc(), _twoScreens, DateTime.Now));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status.Text = "The results could not be saved. Check that the disk is not full, then try again.";
            return false;
        }
    }

    private void ShowReport()
    {
        if (!Changed())
        {
            return;
        }

        try
        {
            // Opens the folder with the report picked out, ready to send.
            using var shown = Process.Start("explorer.exe", $"/select,\"{_reportFile}\"");
            Status.Text = "The report is " + _reportFile;
        }
        catch (Win32Exception)
        {
            Status.Text = "The report is " + _reportFile;
        }
    }

    private PcInfo Pc()
    {
        var version = Environment.OSVersion.Version;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;

        return new(
            $"{ReportWriter.WindowsName(version)} (version {version})",
            GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024),
            SpeedCheck.Processor(),
            Environment.ProcessorCount,
            (int)Math.Round(scale * 100),
            $"{Math.Round(SystemParameters.PrimaryScreenWidth * scale)}x{Math.Round(SystemParameters.PrimaryScreenHeight * scale)}");
    }

    private void ListPrinters()
    {
        var names = _printers.Printers();
        Printers.ItemsSource = names;
        Printers.SelectedItem = names.FirstOrDefault(n => n.Contains("LaserJet", StringComparison.OrdinalIgnoreCase))
            ?? names.FirstOrDefault();
    }

    // The driver's name only: a printer's own name can hold a PC's or a person's name.
    private static string DriverOf(string printer)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Print\Printers\{printer}");
            return key?.GetValue("Printer Driver") as string ?? "unknown";
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or ArgumentException or IOException)
        {
            return "unknown";
        }
    }

    // UTM runs on QEMU, which names itself here. The tick box can always be changed.
    private static bool LooksVirtual()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        var maker = key?.GetValue("SystemManufacturer") as string;
        return maker?.Contains("QEMU", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static DateTime BootedUtc() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    private const int ScreenCount = 80;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
