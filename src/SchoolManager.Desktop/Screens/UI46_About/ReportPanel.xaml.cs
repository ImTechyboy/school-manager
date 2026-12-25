using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI46_About;

/// <summary>Shows what a problem report holds, and saves it where the user says.</summary>
public partial class ReportPanel : UserControl
{
    public const string Saved = "The report was saved.";

    private readonly ProblemReport _report;
    private PreparedReport? _prepared;

    public ReportPanel(ProblemReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        _report = report;
        InitializeComponent();
        Save.Click += async (_, _) => await SaveAsync();
    }

    /// <summary>Asks where to save. Null if the user gave up. Screen checks put their own here.</summary>
    public Func<string, string?> ChoosePath { get; set; } = AskWhere;

    /// <summary>Builds and checks the report away from the screen's thread, then lists it.</summary>
    public async Task PrepareAsync()
    {
        Ready.Visibility = Visibility.Collapsed;
        Message.Text = string.Empty;
        Wait.Visibility = Visibility.Visible;
        var made = await Task.Run(_report.Prepare);
        Wait.Visibility = Visibility.Collapsed;

        if (!made.IsSuccess)
        {
            Show(MessageKind.Problem, made.Error!.Message);
            return;
        }

        _prepared = made.Value;
        Files.ItemsSource = _prepared.Items;
        Ready.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Builds the report for the button that asked for it, which is off meanwhile. A keyboard that was
    /// on that button goes to "Save report", or back to it if the report was refused (BUG-117).
    /// </summary>
    public async Task PrepareForAsync(Button asked)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var had = KeyboardPlace.IsOn(asked);
        asked.IsEnabled = false;
        await PrepareAsync();
        asked.IsEnabled = true;

        if (had)
        {
            KeyboardPlace.Return(asked, Ready.Visibility == Visibility.Visible ? Save : asked);
        }
    }

    public async Task SaveAsync()
    {
        if (_prepared is not { } prepared || ChoosePath(_report.SuggestedName) is not { } path)
        {
            return;
        }

        var had = KeyboardPlace.IsOn(Save);
        Save.IsEnabled = false;
        var saved = await Task.Run(() => _report.Save(prepared, path));
        Save.IsEnabled = true;

        if (had)
        {
            KeyboardPlace.Return(Save, Save);
        }
        Show(saved.IsSuccess ? MessageKind.Success : MessageKind.Problem, saved.IsSuccess ? Saved : saved.Error!.Message);
    }

    private void Show(MessageKind kind, string text)
    {
        Message.Kind = kind;
        Message.Text = text;
    }

    private static string? AskWhere(string name)
    {
        var box = new SaveFileDialog { FileName = name, DefaultExt = ".zip", Filter = "Zip files|*.zip" };

        return box.ShowDialog() == true ? box.FileName : null;
    }
}
