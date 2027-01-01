using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using SchoolManager.Application.Security;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;

namespace SchoolManager.Desktop.Screens.UI35_IdCards;

/// <summary>
/// UI-35: choose a class or search, tick the students and print their ID cards, 9 to an A4 page, in the look the principal chose. Students
/// with no photo, or with an address that does not fit, are listed first and marked, so that they are not forgotten. It is a tab of the Certificates page.
/// </summary>
public sealed class IdCardsView : UserControl, IFitsNarrow
{
    private const int MostShown = 300;

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly MessageBar _message = new() { KeepsInView = true, Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly ComboBox _class = FormParts.List([]);
    private readonly TextBox _find = FormParts.Box(longest: 100);
    private readonly StackPanel _lines = new();
    private readonly TextBlock _count = FormParts.Text(string.Empty, "Label");
    private readonly Button _print;
    private readonly Button _show;
    private readonly ComboBox _style = FormParts.List([]);
    private readonly ComboBox _colour = FormParts.List([]);
    private readonly CheckBox _houses = new CheckBox { Content = "Use house colours", Margin = new Thickness(0, 0, 0, 8) }.With("Tick");
    private readonly TextBlock _notSaved = FormParts.Text(string.Empty, "Label", 8);
    private readonly Button _back;
    private IReadOnlySet<long> _doNotFit = new HashSet<long>();
    private readonly Button _saveLook;
    private readonly Image _picture = new() { Width = 180, Stretch = System.Windows.Media.Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _pictureNote = FormParts.Text(string.Empty, "Label", 8);
    private readonly bool _mayChooseLook;
    private IdCardLook _saved = new();
    private bool _lookRead;
    private bool _lookQuiet;
    private bool _hindi;
    private int _previewRun;
    private readonly List<(CheckBox Box, IdCardStudent Student)> _rows = [];
    private IReadOnlyList<SectionChoice> _sections = [];
    private bool _busy;
    private bool _prepared;
    private bool _sectionsRead;
    private readonly IdCardExportPanel? _export;

    public IdCardsView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _mayChooseLook = parts.IdCardLooks is not null && RolePermissions.For(user.Role, IdCardLookRules.Change) == Grant.Yes;
        _style.Name = "IdCardStyle";
        _style.Width = 180;
        _style.ItemsSource = new object[] { IdCardStyle.Band, IdCardStyle.Round, IdCardStyle.Stripe }.Select(one => (object)IdCardColours.Name((IdCardStyle)one)).ToList();
        _colour.Name = "IdCardColour";
        _colour.Width = 240;
        _colour.ItemsSource = IdCardColours.Names.Select((name, index) => (object)$"{index + 1}. {name}").ToList();
        _houses.Name = "IdCardUseHouses";
        _saveLook = FormParts.Button("Save look", "SecondButton", () => _ = SaveLookAsync());
        _saveLook.Name = "SaveIdCardLook";
        _saveLook.Margin = new Thickness(8, 0, 0, 0);
        _saveLook.IsEnabled = false;
        _back = FormParts.Button("Back to the saved look", "QuietButton", () => ShowSavedLook());
        _back.Name = "BackToSavedIdCardLook";
        _back.Visibility = Visibility.Collapsed;
        _back.Margin = new Thickness(0, 0, 0, 8);
        _back.HorizontalAlignment = HorizontalAlignment.Left;
        _notSaved.Name = "IdCardLookNotSaved";
        System.Windows.Automation.AutomationProperties.SetName(_style, "Style of the ID cards");
        System.Windows.Automation.AutomationProperties.SetName(_colour, "Colour of the ID cards");
        _picture.Name = "IdCardPreview";
        System.Windows.Automation.AutomationProperties.SetName(_picture, "Preview of the first chosen card");
        _style.SelectionChanged += (_, _) => LookChanged();
        _colour.SelectionChanged += (_, _) => LookChanged();
        _houses.Checked += (_, _) => LookChanged();
        _houses.Unchecked += (_, _) => LookChanged();
        _class.Name = "IdCardClass";
        _class.Width = 220;
        _find.Name = "FindIdCards";
        _find.Width = 260;
        _show = FormParts.Button("Show students", "SecondButton", () => _ = ShowAsync());
        _show.Name = "ShowIdCards";
        _show.Margin = new Thickness(8, 0, 0, 0);
        _print = FormParts.Button("Print cards", "MainButton", () => _ = PrintAsync());
        _print.Name = "PrintIdCards";
        _print.IsEnabled = false;
        _class.SelectionChanged += (_, _) =>
        {
            // The list shows the students of the class that was chosen when it was made. A new class empties it, so that
            // nobody prints the old students under the name of the new class (BUG-446).
            if (_prepared && _rows.Count > 0)
            {
                _lines.Children.Clear();
                _rows.Clear();
                _message.Text = string.Empty;
                Update();
                _ = ShowPictureAsync();
            }
        };
        _find.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = ShowAsync();
            }
        };

        var all = FormParts.Button("Tick all", "QuietButton", () => Tick(true));
        all.Name = "TickAll";
        var none = FormParts.Button("Tick none", "QuietButton", () => Tick(false));
        none.Margin = new Thickness(8, 0, 0, 0);
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(_message);
        page.Children.Add(FormParts.Text(
            "Choose a class or type a name, tick the students and print. 9 cards go on each A4 page, 54 x 85.6 mm, with a line to cut along. "
            + "Students with no photo, or with an address that nobody has checked, are listed first. A student whose card has a line that does not fit in the chosen look is marked \"Does not fit\": check these before printing.", "Label", 8));
        // The preview sits beside the look, so the list of students keeps the whole width (BUG-582).
        var previewSide = new StackPanel { Margin = new Thickness(0, 0, 0, 12), VerticalAlignment = VerticalAlignment.Top };
        previewSide.Children.Add(_pictureNote);
        previewSide.Children.Add(_picture);
        page.Children.Add(new Flow { Gap = 24, Children = { LookPanel(), previewSide } });
        _show.Margin = default;
        none.Margin = default;
        _print.Margin = new Thickness(16, 0, 0, 0);
        page.Children.Add(new Flow { Margin = new Thickness(0, 0, 0, 8), Children = { _class, _find, _show } });
        page.Children.Add(new Flow { Margin = new Thickness(0, 0, 0, 8), Gap = 8, Children = { all, none, _print } });
        page.Children.Add(_count);
        page.Children.Add(_lines);
        _export = parts.IdCardPdf is not null && user.Role is Role.Principal or Role.Admin ? new IdCardExportPanel(parts, user, () => LookIsSaved() ? null : $"The look on the screen is not saved. The files are made in the saved look: {SavedWords()}.") : null;

        if (_export is not null)
        {
            page.Children.Add(_export);
        }

        Content = page;
        Loaded += async (_, _) => await PrepareAsync();
    }

    // The words of a student wrap when the window is narrow, and are never cut (DEC-155).
    private static readonly DataTemplate WrappingWords = MakeWrappingWords();

    private static DataTemplate MakeWrappingWords()
    {
        var words = new FrameworkElementFactory(typeof(TextBlock));
        words.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        words.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        var template = new DataTemplate { VisualTree = words };
        template.Seal();
        return template;
    }

    /// <summary>Every part fits a window down to 540 (Issue 253): the rows of boxes wrap, the preview goes under the look, the words of a student wrap.</summary>
    public bool FitsNarrow => true;

    /// <summary>The keyboard goes to the class box (DEC-48).</summary>
    public void FocusStart() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _class.Focus());

    private Task _preparing = Task.CompletedTask;

    /// <summary>Reads the classes once. A second call while it is still reading waits for the same read, so that Show students
    /// pressed at once does not run before the class box is filled (BUG-612).</summary>
    private Task PrepareAsync()
    {
        if (_prepared)
        {
            return _preparing;
        }

        _prepared = true;
        return _preparing = PrepareNowAsync();
    }

    private async Task PrepareNowAsync()
    {
        _sectionsRead = false;
        await ReadLookAsync();
        var sections = await new ReadStudentsAction(_parts.Queries).SectionsAsync(_user);
        _sections = sections.IsSuccess ? [.. sections.Value.Where(one => one.InUse)] : [];
        var choices = new List<object> { "All classes" };
        choices.AddRange(_sections.Select(Words));
        _class.ItemsSource = choices;
        _class.SelectedIndex = 0;

        if (_export is not null)
        {
            await _export.SetChoicesAsync(_sections);
        }

        if (!sections.IsSuccess)
        {
            // Show students tries again to read the classes.
            _prepared = false;
            ShowProblem(sections.Error!.Message + " Press Show students to try again.");
        }
        else
        {
            _sectionsRead = true;
        }
    }

    private static string Words(SectionChoice section) => $"{section.GroupName} {section.Name}";

    private async Task ShowAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _show.IsEnabled = false;
        _message.Text = string.Empty;

        try
        {
            if (!_sectionsRead)
            {
                await PrepareAsync();
            }

            // A look that could not be read is read again here (BUG-574).
            if (!_lookRead && _parts.IdCardLooks is not null)
            {
                await ReadLookAsync();
            }

            var chosenClass = _class.SelectedIndex;
            var section = _class.SelectedIndex > 0 ? _sections[_class.SelectedIndex - 1] : null;
            var text = _find.Text.Trim();
            var read = await new ReadIdCardStudentsAction(_parts.IdCards!)
                .RunAsync(_user, new StudentFilter(SectionId: section?.Id, Text: text.Length == 0 ? null : text));

            // Another class was chosen while it read: these students belong to the old choice, so they are not shown.
            if (_class.SelectedIndex != chosenClass)
            {
                return;
            }

            // A reading that failed leaves the list and the ticks as they were (BUG-466).
            if (!read.IsSuccess)
            {
                ShowProblem(read.Error!.Message);
                Update();
                return;
            }

            // The students who are ticked stay, above the ones found now, so that a search never drops them (BUG-446).
            var kept = _rows.Where(row => row.Box.IsChecked == true).Select(row => row.Student).ToList();

            // Cleared after the reading, so that a student is never listed twice.
            _lines.Children.Clear();
            _rows.Clear();

            if (read.Value.Count == 0)
            {
                _lines.Children.Add(FormParts.Text("No student was found.", below: 8));
            }

            if (read.Value.Any(student => student.AddressCheck))
            {
                _lines.Children.Add(FormParts.Text(
                    "A student marked \"Address not checked\" has a card address that nobody has checked yet. Open the student, read it and save it.", "Label", 8));
            }

            var listed = kept.Select(student => (Student: student, Ticked: true))
                .Concat(read.Value.Where(student => kept.All(one => one.Id != student.Id)).Take(MostShown).Select(student => (Student: student, Ticked: false)));

            foreach (var (student, ticked) in listed)
            {
                var box = new CheckBox
                {
                    Content = Words(student),
                    ContentTemplate = WrappingWords,
                    Margin = new Thickness(0, 0, 0, 6),
                    IsChecked = ticked,
                }.With("Tick");
                System.Windows.Automation.AutomationProperties.SetName(box, $"Card of {student.Name}, admission no. {student.AdmissionNo}");
                box.Checked += OnTick;
                box.Unchecked += OnTick;
                _rows.Add((box, student));
                _lines.Children.Add(box);
            }

            if (read.Value.Count > MostShown)
            {
                _lines.Children.Add(FormParts.Text($"Only the first {MostShown} are shown. Choose a class or type more of the name.", "Label"));
            }

            RefreshFit();
            Update();
        }
        finally
        {
            _busy = false;
            _show.IsEnabled = true;
            Update();

            // The button was switched off while it read, so the keyboard goes to the first tick box, or back to the button (DEC-48).
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (_rows.Count > 0 ? (UIElement)_rows[0].Box : _show).Focus());
        }
    }

    private string Words(IdCardStudent student) =>
        $"{(student.HasPhoto ? string.Empty : "No photo  ·  ")}{(_doNotFit.Contains(student.Id) ? "Does not fit  ·  " : string.Empty)}"
        + $"{(student.AddressCheck ? "Address not checked  ·  " : string.Empty)}{student.Name}  ·  {student.ClassName}  ·  Adm. no. {student.AdmissionNo}";

    // The students with a line that does not fit in the look chosen now (DEC-125). It changes with the style and the houses.
    private void RefreshFit()
    {
        _doNotFit = _parts.IdCardFit is null ? new HashSet<long>() : _parts.IdCardFit.DoNotFit([.. _rows.Select(row => row.Student)], Chosen(), _hindi);

        foreach (var (box, student) in _rows)
        {
            box.Content = Words(student);
        }
    }

    private void OnTick(object? sender, RoutedEventArgs e) => Changed();

    private StackPanel LookPanel()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(FormParts.Text("Look of the cards", "Label", 4));
        var row = new Flow { Margin = new Thickness(0, 0, 0, 8) };
        _saveLook.Margin = default;
        row.Children.Add(_style);
        row.Children.Add(_colour);

        if (_mayChooseLook)
        {
            row.Children.Add(_saveLook);
        }

        panel.Children.Add(row);
        panel.Children.Add(_houses);
        panel.Children.Add(_notSaved);
        panel.Children.Add(_back);

        if (!_mayChooseLook)
        {
            panel.Children.Add(FormParts.Text("Only the principal saves the look of the cards. You can try the choices and see the preview.", "Label", 8));
        }

        return panel;
    }

    private IdCardLook Chosen() => new(
        (IdCardStyle)Math.Max(0, _style.SelectedIndex), Math.Max(0, _colour.SelectedIndex) + 1, _houses.IsChecked == true);

    private async Task ReadLookAsync()
    {
        if (_parts.IdCardLooks is null)
        {
            return;
        }

        var read = await new ReadIdCardLookAction(_parts.IdCardLooks).RunAsync(_user);

        if (!read.IsSuccess)
        {
            ShowProblem(read.Error!.Message);
            return;
        }

        _saved = read.Value;
        _hindi = _parts.IdCardLooks.HindiNames() is { IsSuccess: true, Value: true };
        _lookQuiet = true;
        _style.SelectedIndex = (int)_saved.Style;
        _colour.SelectedIndex = _saved.Colour - 1;
        _houses.IsChecked = _saved.UseHouses;
        _lookQuiet = false;
        _lookRead = true;
        _saveLook.IsEnabled = true;
        ShowNotSaved();
        await ShowPictureAsync();
    }

    private void LookChanged()
    {
        if (_lookQuiet || !_lookRead)
        {
            return;
        }

        _message.Text = string.Empty;
        ShowNotSaved();
        RefreshFit();
        _ = ShowPictureAsync();
    }

    // The look on the screen is not the look that is printed until it is saved (BUG-568).
    private bool LookIsSaved() => !_lookRead || Chosen() == _saved;

    private void ShowNotSaved()
    {
        var same = LookIsSaved();
        _back.Visibility = same ? Visibility.Collapsed : Visibility.Visible;
        _notSaved.Text = same ? string.Empty : $"This look is not saved. The cards print in the saved look: {SavedWords()}.";
    }

    private string SavedWords() =>
        $"{IdCardColours.Name(_saved.Style)}, {IdCardColours.Name(_saved.Colour)}{(_saved.UseHouses ? ", house colours" : string.Empty)}";

    private void ShowSavedLook()
    {
        // The button hides itself, so the keyboard goes to the style box first (BUG-580, DEC-48).
        _style.Focus();
        _lookQuiet = true;
        _style.SelectedIndex = (int)_saved.Style;
        _colour.SelectedIndex = _saved.Colour - 1;
        _houses.IsChecked = _saved.UseHouses;
        _lookQuiet = false;
        LookChanged();
    }

    private async Task SaveLookAsync()
    {
        if (_parts.IdCardLooks is null || _busy)
        {
            return;
        }

        var look = Chosen();
        var saved = await new SaveIdCardLookAction(_parts.IdCardLooks).RunAsync(_user, look);

        if (saved.IsSuccess)
        {
            _saved = look;
            ShowNotSaved();
            _message.Kind = MessageKind.Success;
            _message.Text = "The look of the ID cards was saved.";
        }
        else
        {
            ShowProblem(saved.Error!.Message);
        }
    }

    // The first ticked card, drawn like the print, in the look that is chosen now (BUG-448).
    private async Task ShowPictureAsync()
    {
        var run = ++_previewRun;
        var first = _rows.FirstOrDefault(row => row.Box.IsChecked == true).Student;

        if (first is null || _parts.IdCards is null || _parts.IdCardPreview is null)
        {
            _picture.Source = null;
            _pictureNote.Text = _parts.IdCardPreview is null ? string.Empty : "Tick a student to see how the card will look.";
            return;
        }

        var shown = await new PreviewIdCardAction(_parts.IdCards, _parts.IdCardPreview).RunAsync(_user, first.Id, Chosen());

        if (run != _previewRun)
        {
            return;
        }

        if (!shown.IsSuccess)
        {
            _picture.Source = null;
            ShowProblem(shown.Error!.Message);
            return;
        }

        var image = new BitmapImage();
        using var stream = new MemoryStream(shown.Value);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        _picture.Source = image;
        _pictureNote.Text = $"Preview of the card of {first.Name}.";
    }

    // A tick that changes makes the last message old: it no longer says what will be printed (BUG-444).
    private void Changed()
    {
        _message.Text = string.Empty;
        Update();
        _ = ShowPictureAsync();
    }

    private void Tick(bool on)
    {
        // One change for all the boxes: one preview, not one for each student.
        foreach (var (box, _) in _rows)
        {
            box.Checked -= OnTick;
            box.Unchecked -= OnTick;
            box.IsChecked = on;
            box.Checked += OnTick;
            box.Unchecked += OnTick;
        }

        Changed();
    }

    private void Update()
    {
        var chosen = _rows.Count(row => row.Box.IsChecked == true);
        var pages = IdCardRules.Pages(chosen);
        _print.IsEnabled = chosen > 0 && !_busy;
        _count.Text = _rows.Count == 0
            ? string.Empty
            : $"{chosen} chosen of {_rows.Count}  ·  {pages} {(pages == 1 ? "page" : "pages")}"
                + (_rows.Any(row => !row.Student.HasPhoto) ? $"  ·  {_rows.Count(row => !row.Student.HasPhoto)} with no photo" : string.Empty);
    }

    private async Task PrintAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _print.IsEnabled = false;
        _show.IsEnabled = false;

        try
        {
            var ids = _rows.Where(row => row.Box.IsChecked == true).Select(row => row.Student.Id).ToList();

            // The cards print in the saved look, so a look that is only tried on the screen is not printed without a word (BUG-568).
            if (!LookIsSaved())
            {
                ShowProblem($"The look on the screen is not saved, and the cards print in the saved look: {SavedWords()}. "
                    + (_mayChooseLook ? "Press Save look first, or " : "Press ") + "Back to the saved look.");
                return;
            }

            var printed = await new PrintIdCardsAction(_parts.IdCards!, _parts.Pc!, _parts.IdCardPaper!).RunAsync(_user, ids);
            var worked = printed is { IsSuccess: true, Value.Printed: true };
            _message.Kind = worked ? MessageKind.Success : MessageKind.Problem;

            // After a good print nobody stays ticked, so that the next search never prints the same students again (BUG-466).
            if (worked)
            {
                foreach (var (box, _) in _rows)
                {
                    box.Checked -= OnTick;
                    box.Unchecked -= OnTick;
                    box.IsChecked = false;
                    box.Checked += OnTick;
                    box.Unchecked += OnTick;
                }

                // Nobody is ticked, so there is no card to show (BUG-576).
                _ = ShowPictureAsync();
            }

            _message.Text = worked
                ? $"{ids.Count} {(ids.Count == 1 ? "card was" : "cards were")} sent to the printer ({IdCardRules.Pages(ids.Count)} A4 {(ids.Count <= IdCardRules.PerPage ? "page" : "pages")})."
                : printed.IsSuccess ? printed.Value.Message : printed.Error!.Message;
        }
        finally
        {
            _busy = false;
            _show.IsEnabled = true;
            Update();
            // After a good print nobody is ticked, so Print cards is off: the keyboard goes to the first tick box, or the button (BUG-474, DEC-48).
            _ = Dispatcher.BeginInvoke(
                DispatcherPriority.Input, () => (_print.IsEnabled ? _print : _rows.Count > 0 ? (UIElement)_rows[0].Box : _show).Focus());
        }
    }

    private void ShowProblem(string text)
    {
        _message.Kind = MessageKind.Problem;
        _message.Text = text;
    }
}
