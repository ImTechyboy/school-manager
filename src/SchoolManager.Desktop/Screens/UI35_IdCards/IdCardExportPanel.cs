using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;

namespace SchoolManager.Desktop.Screens.UI35_IdCards;

/// <summary>
/// TASK-089: "Export for printer" in UI-35. The principal or an admin chooses the whole school, a class or a house, the page type and a folder,
/// and gets one PDF for each class, with the A4 sheets of 9 (cut marks outside the cards) or one card on each page (with the bleed).
/// Students whose card address is not checked are listed with a warning, and the cards are still made. A long export shows its progress and can be stopped.
/// </summary>
public sealed class IdCardExportPanel : StackPanel
{
    private const string WholeSchool = "Whole school";
    private const string Sheets = "A4 sheets of 9 cards, with cut marks";
    private const string SingleCards = "One card on each page, with 2 mm bleed";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly MessageBar _message = new() { KeepsInView = true, Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _scope = FormParts.List([WholeSchool]);
    private readonly ComboBox _pages = FormParts.List([Sheets, SingleCards]);
    private readonly TextBox _folder = FormParts.Box(longest: 260);
    private readonly Button _choose;
    private readonly Button _export;
    private readonly Button _cancel;
    private readonly TextBlock _progress = FormParts.Text(string.Empty, "Label", 8);
    private readonly TextBlock _warning = FormParts.Text(string.Empty, "Label", 8);
    private List<(string Text, long? Section, string? House)> _scopes = [(WholeSchool, null, null)];
    private readonly Func<string?>? _lookNote;
    private CancellationTokenSource? _running;

    /// <param name="lookNote">Says that the look on the screen is not saved, when it is not: the files are made in the saved look (BUG-551).</param>
    public IdCardExportPanel(StudentParts parts, CurrentUser user, Func<string?>? lookNote = null)
    {
        _lookNote = lookNote;
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Margin = new Thickness(0, 16, 0, 0);
        Name = "IdCardExport";
        _scope.Name = "ExportIdCardScope";
        _scope.Width = 260;
        _scope.SelectedIndex = 0;
        _pages.Name = "ExportIdCardPages";
        _pages.Width = 320;
        _pages.SelectedIndex = 0;
        _folder.Name = "ExportIdCardFolder";
        _folder.Width = 420;
        System.Windows.Automation.AutomationProperties.SetName(_scope, "Whole school, a class or a house");
        System.Windows.Automation.AutomationProperties.SetName(_pages, "Page type");
        System.Windows.Automation.AutomationProperties.SetName(_folder, "Folder for the PDF files");
        _choose = FormParts.Button("Choose folder", "SecondButton", ChooseFolder);
        _choose.Name = "ChooseIdCardFolder";
        _choose.Margin = new Thickness(8, 0, 0, 0);
        _export = FormParts.Button("Export for printer", "MainButton", () => _ = ExportAsync());
        _export.Name = "ExportIdCards";
        _cancel = FormParts.Button("Stop saving", "QuietButton", () => _running?.Cancel());
        _cancel.Name = "CancelExportIdCards";
        _cancel.Margin = new Thickness(8, 0, 0, 0);
        _cancel.Visibility = Visibility.Collapsed;
        _warning.Name = "IdCardExportWarning";
        _progress.Name = "IdCardExportProgress";

        Children.Add(FormParts.Text("Export for printer", "Heading", 4));
        Children.Add(FormParts.Text(
            "Save the cards as PDF files for an outside printer, one file for each class. A4 sheets have 9 upright cards with cut marks outside the cards. "
            + "One card on each page has the exact card size with 2 mm bleed. The file names have the class and no student's name. Each export is written to the history.", "Label", 8));
        Children.Add(_message);
        Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8),
            Children = { _scope, new FrameworkElement { Width = 8 }, _pages },
        });
        Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8),
            Children = { _folder, _choose },
        });
        Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8),
            Children = { _export, _cancel },
        });
        Children.Add(_progress);
        Children.Add(_warning);
    }

    /// <summary>The classes and houses that can be chosen. Whole school is always the first.</summary>
    public async Task SetChoicesAsync(IReadOnlyList<SectionChoice> sections)
    {
        var scopes = new List<(string Text, long? Section, string? House)> { (WholeSchool, null, null) };
        scopes.AddRange(sections.Select(one => ($"{one.GroupName} {one.Name}", (long?)one.Id, (string?)null)));

        if (_parts.Houses is { } houses)
        {
            var choices = await Task.Run(() => houses.Choices(null));

            if (choices.IsSuccess)
            {
                scopes.AddRange(choices.Value.Where(one => one.Active).Select(one => ($"House {one.Name}", (long?)null, (string?)one.Name)));
            }
        }

        _scopes = scopes;
        _scope.ItemsSource = scopes.Select(one => (object)one.Text).ToList();
        _scope.SelectedIndex = 0;
    }

    private void ChooseFolder()
    {
        var box = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for the ID card files" };

        if (box.ShowDialog() == true)
        {
            _folder.Text = box.FolderName;
        }
    }

    private async Task ExportAsync()
    {
        if (_running is not null)
        {
            return;
        }

        var index = Math.Max(0, _scope.SelectedIndex);
        var (_, section, house) = _scopes[Math.Min(index, _scopes.Count - 1)];
        var type = _pages.SelectedIndex == 1 ? IdCardPageType.Card : IdCardPageType.Sheet;
        var run = new CancellationTokenSource();
        _running = run;
        _export.IsEnabled = false;
        _cancel.Visibility = Visibility.Visible;
        _message.Text = string.Empty;
        _warning.Text = string.Empty;
        _progress.Text = "Starting";

        try
        {
            var progress = new Progress<IdCardExportProgress>(
                step => _progress.Text = step.Done >= step.Total ? string.Empty : $"Saving {step.ClassName}: {step.Done + 1} of {step.Total} classes");
            var result = await new ExportIdCardsAction(_parts.IdCards!, _parts.IdCardPdf!, _parts.IdCardFit)
                .RunAsync(_user, new IdCardExportRequest(_folder.Text, type, section, house), progress, run.Token);

            if (!result.IsSuccess)
            {
                _message.Kind = MessageKind.Problem;
                _message.Text = result.Error!.Message;

                return;
            }

            var done = result.Value;
            var cards = done.Files.Sum(one => one.Cards);
            _message.Kind = done.Cancelled || done.Problem is not null ? MessageKind.Problem : MessageKind.Success;
            _message.Text = (done.Cancelled ? "Stopped. " : string.Empty)
                + (done.Problem is null ? string.Empty : $"It stopped after {done.Files.Count} {(done.Files.Count == 1 ? "file" : "files")}: {done.Problem} ")
                + $"{done.Files.Count} {(done.Files.Count == 1 ? "file" : "files")} with {cards} {(cards == 1 ? "card" : "cards")} saved in {_folder.Text.Trim()}."
                + (done.Files.Count > 0 ? " " + string.Join(", ", done.Files.Take(5).Select(one => one.FileName)) + (done.Files.Count > 5 ? ", and more." : ".") : string.Empty);

            var warnings = new List<string>();

            if (_lookNote?.Invoke() is { Length: > 0 } note)
            {
                warnings.Add(note);
            }

            if (done.Flagged.Count > 0)
            {
                warnings.Add($"Check the card address of {Names(done.Flagged)} before the cards are printed.");
            }

            if (done.DoNotFit is { Count: > 0 } wide)
            {
                warnings.Add($"A line does not fit on the card of {Names(wide)}. Check these before the cards are printed.");
            }

            if (done.NoPhoto > 0)
            {
                warnings.Add($"{done.NoPhoto} {(done.NoPhoto == 1 ? "card has" : "cards have")} an empty photo box.");
            }

            _warning.Text = string.Join(' ', warnings);
        }
        finally
        {
            _progress.Text = string.Empty;
            _running = null;
            run.Dispose();
            _cancel.Visibility = Visibility.Collapsed;
            _export.IsEnabled = true;

            // Export was off while it ran and Stop saving hides itself: the keyboard comes back to Export for printer (BUG-545, DEC-48).
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => _export.Focus());
        }
    }

    private static string Names(IReadOnlyList<IdCardStudent> students) =>
        $"{students.Count} {(students.Count == 1 ? "student" : "students")}: "
        + string.Join(", ", students.Take(20).Select(one => $"{one.Name} ({one.ClassName})")) + (students.Count > 20 ? ", and more" : string.Empty);
}
