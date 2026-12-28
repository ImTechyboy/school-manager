using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI11_Profile;

namespace SchoolManager.Desktop.Screens.UI34_Certificates;

/// <summary>
/// The Look tab of UI-34 (principal only, DEC-121): the ready designs with a small picture each, a preview with
/// made-up details, Save, and a test page on A4. The choice counts for certificates issued from then on. A duplicate
/// keeps the look it was issued in.
/// </summary>
public sealed class LookView : UserControl
{
    private static readonly (CertificateDesign Design, string Name, string Words)[] Designs =
    [
        (CertificateDesign.Standard, "Standard", "The design most schools use."),
        (CertificateDesign.Classic, "Classic", "A double border around the page."),
        (CertificateDesign.Modern, "Modern", "A heavy line under the school's name."),
    ];

    private readonly StudentParts _parts;
    private readonly TextBox _top = FormParts.Box("40", 3);
    private readonly TextBox _bottom = FormParts.Box("25", 3);
    private readonly Button _choose;
    private readonly TextBlock _pictureName = new() { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Width = 130 };
    private readonly System.Windows.Controls.Canvas _bands = new() { IsHitTestVisible = false };
    private LetterheadPicture? _pending;
    private byte[]? _kept;
    private readonly CurrentUser _user;
    private readonly MessageBar _message = new() { KeepsInView = true, Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Dictionary<CertificateDesign, RadioButton> _choices = [];
    private readonly Dictionary<CertificateDesign, Image> _small = [];
    private readonly ComboBox _kind = FormParts.List([CertificateWords.Transfer, CertificateWords.Bonafide, CertificateWords.Character], CertificateWords.Transfer);
    private readonly Image _preview = new() { Width = 420, Stretch = System.Windows.Media.Stretch.Uniform };
    private readonly Button _save;
    private readonly Button _test;
    private SchoolSnapshotHolder? _school;
    private CertificateLook _saved = new(CertificateDesign.Standard);
    private CertificateDesign _chosen = CertificateDesign.Standard;
    private bool _busy;
    private bool _loaded;
    private int _drawings;
    private bool _loading;
    private readonly Button _again;

    /// <summary>Opens the file chooser and reads the file. A check replaces it, so that no window opens.</summary>
    public Func<LetterheadPicture?> PickPicture { get; set; } = ChooseFile;

    public LookView(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        _again = FormParts.Button("Try again", "SecondButton", () => _ = LoadAsync(retry: true));
        _again.Name = "RetryLook";
        _again.Visibility = Visibility.Collapsed;
        _again.Margin = new Thickness(0, 0, 0, 8);
        _again.HorizontalAlignment = HorizontalAlignment.Left;
        _kind.Name = "LookKind";
        _kind.Width = 240;
        _save = FormParts.Button("Save", "MainButton", () => _ = SaveAsync());
        _save.Name = "SaveLook";
        _test = FormParts.Button("Print test page", "SecondButton", () => _ = TestAsync());
        _test.Name = "PrintTestPage";
        _top.Name = "LetterheadTop";
        _bottom.Name = "LetterheadBottom";
        _top.Text = "40";
        _bottom.Text = "25";
        System.Windows.Automation.AutomationProperties.SetName(_top, "Space at the top in millimetres");
        System.Windows.Automation.AutomationProperties.SetName(_bottom, "Space at the bottom in millimetres");
        _top.TextChanged += (_, _) => SpacesChanged();
        _bottom.TextChanged += (_, _) => SpacesChanged();
        _choose = FormParts.Button("Choose picture...", "SecondButton", ChoosePicture);
        _choose.Name = "ChoosePicture";
        _kind.SelectionChanged += (_, _) =>
        {
            _message.Text = string.Empty;
            _ = DrawAsync();
        };

        var choices = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };

        foreach (var (design, name, words) in Designs)
        {
            var radio = new RadioButton { GroupName = "CertificateLook", Content = name, Name = $"Look{name}", Margin = new Thickness(0, 6, 0, 2) }.With("Dot");
            var picture = new Image { Width = 110, Stretch = System.Windows.Media.Stretch.Uniform };
            var card = new StackPanel { Width = 140, Margin = new Thickness(0, 0, 12, 0) };
            card.Children.Add(picture);
            card.Children.Add(radio);
            card.Children.Add(FormParts.Text(words, "Label"));
            radio.Checked += (_, _) =>
            {
                _chosen = design;
                _message.Text = string.Empty;
                _ = DrawAsync();
                Changed?.Invoke(this, EventArgs.Empty);
            };
            System.Windows.Automation.AutomationProperties.SetName(radio, $"{name} design");
            _choices[design] = radio;
            _small[design] = picture;
            choices.Children.Add(card);
        }

        var letter = new RadioButton { GroupName = "CertificateLook", Content = "Your letterhead", Name = "LookLetterhead", Margin = new Thickness(0, 6, 0, 2) }.With("Dot");
        var letterCard = new StackPanel { Width = 150, Margin = new Thickness(0, 0, 12, 0) };
        letterCard.Children.Add(letter);
        letterCard.Children.Add(FormParts.Text("Your own printed page. The certificate prints on top of it.", "Label"));
        letterCard.Children.Add(_choose);
        letterCard.Children.Add(_pictureName);
        letterCard.Children.Add(FormParts.Text("Space at the top (mm)", "Label"));
        letterCard.Children.Add(_top);
        letterCard.Children.Add(FormParts.Text("Space at the bottom (mm)", "Label"));
        letterCard.Children.Add(_bottom);
        letter.Checked += (_, _) =>
        {
            _chosen = CertificateDesign.Letterhead;
            _message.Text = string.Empty;
            _ = DrawAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        };
        System.Windows.Automation.AutomationProperties.SetName(letter, "Your letterhead design");
        _choices[CertificateDesign.Letterhead] = letter;
        choices.Children.Add(letterCard);

        var left = new StackPanel { Width = 640 };
        left.Children.Add(FormParts.Text(
            "Choose how the certificates look. The details and the words are the same in each design. The choice counts for certificates "
            + "issued from now on. A duplicate keeps the look it was issued in.", "Label", 8));
        left.Children.Add(choices);
        left.Children.Add(FormParts.Row(_save, new FrameworkElement { Width = 8 }, _test));

        var right = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
        right.Children.Add(FormParts.Text("Preview with made-up details", "SectionTitle", 8));
        right.Children.Add(_kind);
        right.Children.Add(new Border
        {
            Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(1), BorderBrush = System.Windows.Media.Brushes.Gray,
            Background = System.Windows.Media.Brushes.White, Child = new Grid { Children = { _preview, _bands } }, HorizontalAlignment = HorizontalAlignment.Left,
        });
        System.Windows.Automation.AutomationProperties.SetName(_preview, "Preview of the certificate");

        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(_message);
        page.Children.Add(_again);
        var both = new StackPanel { Orientation = Orientation.Horizontal };
        both.Children.Add(left);
        both.Children.Add(right);
        page.Children.Add(both);
        Content = page;
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>Raised when the choice differs from the saved one, or is the same again.</summary>
    public event EventHandler? Changed;

    public bool HasChanges => _loaded && (_chosen != _saved.Design || _pending is not null || SpacesFromBoxes() != (_saved.TopMm, _saved.BottomMm));

    /// <summary>The keyboard goes to the chosen design (DEC-48).</summary>
    public void FocusStart() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _choices[_chosen].Focus());

    /// <summary>Leaves the page without saving: the saved choice shows again.</summary>
    public void Discard()
    {
        if (_loaded)
        {
            _message.Text = string.Empty;
            _pending = null;
            _top.Text = _saved.TopMm.ToString(CultureInfo.InvariantCulture);
            _bottom.Text = _saved.BottomMm.ToString(CultureInfo.InvariantCulture);
            _pictureName.Text = _kept is null ? "No picture chosen yet." : "The picture you chose before.";
            _choices[_saved.Design].IsChecked = true;
        }
    }

    private async Task LoadAsync(bool retry = false)
    {
        // Once at a time: Try again pressed twice reads only once.
        if (_loaded || _loading)
        {
            return;
        }

        _loading = true;

        try
        {
            await ReadAsync(retry);
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task ReadAsync(bool retry)
    {

        var look = await new ReadCertificateLookAction(_parts.CertificateLook!).RunAsync(_user);

        if (!look.IsSuccess)
        {
            ShowProblem(look.Error!.Message);
            _again.Visibility = Visibility.Visible;
            return;
        }

        var school = await Task.Run(() => _parts.CertificateLook!.School());

        if (!school.IsSuccess || school.Value is null)
        {
            ShowProblem(school.IsSuccess ? "Finish the school's setup first." : school.Error!.Message);
            _again.Visibility = Visibility.Visible;
            return;
        }

        // A good load: the old problem is gone (BUG-482).
        _message.Text = string.Empty;
        _again.Visibility = Visibility.Collapsed;

        var logo = school.Value.LogoId is { } id && await Task.Run(() => _parts.CertificateLook!.Logo(id)) is { IsSuccess: true } read ? read.Value : null;
        _school = new SchoolSnapshotHolder(school.Value, logo, _parts.CertificateLook!.HindiNames() is { IsSuccess: true, Value: true });
        _saved = look.Value;
        _chosen = _saved.Design;
        _loaded = true;
        _top.Text = _saved.TopMm.ToString(CultureInfo.InvariantCulture);
        _bottom.Text = _saved.BottomMm.ToString(CultureInfo.InvariantCulture);
        _kept = _saved.LetterheadId is { } kept && await Task.Run(() => _parts.CertificateLook!.Logo(kept)) is { IsSuccess: true } got ? got.Value : null;
        _pictureName.Text = _kept is null ? "No picture chosen yet." : "The picture you chose before.";
        _choices[_chosen].IsChecked = true;

        foreach (var (design, _, _) in Designs)
        {
            _small[design].Source = await PictureAsync(design, CertificateKind.Transfer, 40);
        }

        await DrawAsync();

        // Try again was pressed: the button is gone, so the keyboard goes to the chosen design (BUG-488, DEC-48).
        if (retry)
        {
            FocusStart();
        }
    }

    private async Task DrawAsync()
    {
        if (_school is null)
        {
            return;
        }

        // Two drawings can run at once. Only the newest one is shown, with its bands (BUG-480).
        var mine = ++_drawings;
        var design = _chosen;
        _bands.Children.Clear();

        if (design == CertificateDesign.Letterhead && (_pending?.Content ?? _kept) is null)
        {
            _preview.Source = null;
            _message.Kind = MessageKind.Problem;
            _message.Text = LetterheadRules.NoPicture;
            return;
        }

        var spaces = SpacesFromBoxes();
        var picture = await PictureAsync(design, CertificateWords.KindOf((string)_kind.SelectedItem), 70);

        if (mine != _drawings)
        {
            return;
        }

        _preview.Source = picture;

        // The details of a long Transfer Certificate may not fit in the space left: say so here as well as when issuing (BUG-439).
        if (design == CertificateDesign.Letterhead && spaces is var (shownTop, shownBottom) && _parts.CertificateFit is { } fit && _school is not null)
        {
            var sample = CertificateLookRules.Sample(
                CertificateKind.Transfer, _saved with { Design = design, TopMm = shownTop, BottomMm = shownBottom }, _school.School, null, null, _school.Hindi);

            if (!await Task.Run(() => fit.Fits(sample.Saved)))
            {
                ShowProblem(LetterheadRules.DoesNotFit);
            }
        }

        // The header space and the footer space are shaded grey: nothing of the certificate prints there.
        if (design == CertificateDesign.Letterhead && spaces is var (top, bottom))
        {
            var height = _preview.Width * 297 / 210;
            AddBand(0, height * top / 297);
            AddBand(height - (height * bottom / 297), height * bottom / 297);
        }
    }

    private void AddBand(double at, double height)
    {
        var band = new System.Windows.Shapes.Rectangle
        {
            Width = _preview.Width, Height = Math.Max(0, height),
            Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(110, 120, 120, 120)),
        };
        System.Windows.Controls.Canvas.SetTop(band, at);
        _bands.Children.Add(band);
    }

    /// <summary>The two spaces in the boxes, or null if one is not a whole number of millimetres from 0 to 100.</summary>
    private (int Top, int Bottom)? SpacesFromBoxes() =>
        int.TryParse(_top.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var top) && CertificateLookRules.SpaceIsRight(top)
        && int.TryParse(_bottom.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var bottom) && CertificateLookRules.SpaceIsRight(bottom)
            ? (top, bottom)
            : null;

    private void SpacesChanged()
    {
        if (_loaded)
        {
            _message.Text = string.Empty;
            _ = DrawAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ChoosePicture()
    {
        LetterheadPicture? picture;

        try
        {
            picture = PickPicture();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Open in another program, or the stick was pulled out (BUG-443).
            ShowProblem("This picture file could not be read. Close it in other programs and choose it again, or choose another picture.");
            return;
        }

        if (picture is null)
        {
            return;
        }

        if (LetterheadRules.Problem(picture) is { } problem)
        {
            ShowProblem(problem);
            return;
        }

        // A picture that is cut off or damaged is refused here, before it is saved (BUG-441).
        if (!CanOpen(picture.Content))
        {
            ShowProblem("This picture is damaged and cannot be opened. Choose another picture or a ready design.");
            return;
        }

        _pending = picture;
        _pictureName.Text = picture.FileName;
        _message.Text = string.Empty;
        _choices[CertificateDesign.Letterhead].IsChecked = true;
        _ = DrawAsync();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool CanOpen(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            return image.PixelWidth > 0;
        }
        catch (Exception error) when (error is NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static LetterheadPicture? ChooseFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png", Title = "Choose your letterhead" };

        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var info = new FileInfo(dialog.FileName);

        // A file far over the limit is not read at all.
        return new LetterheadPicture(info.Name, info.Length > LetterheadRules.LargestBytes ? new byte[LetterheadRules.LargestBytes + 1] : File.ReadAllBytes(dialog.FileName));
    }

    private async Task<BitmapImage> PictureAsync(CertificateDesign design, CertificateKind kind, int dots)
    {
        var (top, bottom) = SpacesFromBoxes() ?? (_saved.TopMm, _saved.BottomMm);
        var sample = CertificateLookRules.Sample(
            kind, _saved with { Design = design, TopMm = top, BottomMm = bottom }, _school!.School, _school.Logo, _pending?.Content ?? _kept, _school.Hindi);
        var png = await Task.Run(() => _parts.CertificatePictures!.Picture(sample, dots));
        var image = new BitmapImage();

        using var stream = new MemoryStream(png);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private async Task SaveAsync()
    {
        if (_busy || !_loaded)
        {
            return;
        }

        _busy = true;
        _save.IsEnabled = false;
        _test.IsEnabled = false;

        try
        {
            if (SpacesFromBoxes() is not var (top, bottom))
            {
                ShowProblem(LetterheadRules.WrongSpace);
                return;
            }

            // The choice can change while it saves: what is saved is what was chosen when Save was pressed (BUG-478).
            var choice = _chosen;
            var pending = _pending;
            var saved = await new SaveCertificateLookAction(_parts.CertificateLook!)
                .RunAsync(_user, _saved with { Design = choice, TopMm = top, BottomMm = bottom }, pending);

            if (saved.IsSuccess)
            {
                var again = await new ReadCertificateLookAction(_parts.CertificateLook!).RunAsync(_user);
                _saved = again.IsSuccess ? again.Value : _saved with { Design = choice, TopMm = top, BottomMm = bottom };

                // A new picture is kept only when the letterhead was the saved design. Otherwise it is still waiting (BUG-433).
                if (choice == CertificateDesign.Letterhead && pending is not null)
                {
                    _kept = pending.Content;

                    if (ReferenceEquals(_pending, pending))
                    {
                        _pending = null;
                    }
                }
                _message.Kind = MessageKind.Success;
                _message.Text = "The look was saved. It counts for the certificates issued from now on.";
                Changed?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                ShowProblem(saved.Error!.Message);
            }
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = true;
            _test.IsEnabled = true;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _save.Focus());
        }
    }

    private async Task TestAsync()
    {
        if (_busy || !_loaded)
        {
            return;
        }

        _busy = true;
        _save.IsEnabled = false;
        _test.IsEnabled = false;

        try
        {
            if (SpacesFromBoxes() is not var (top, bottom))
            {
                ShowProblem(LetterheadRules.WrongSpace);
                return;
            }

            var printed = await new PrintCertificateTestAction(_parts.CertificateLook!, _parts.Pc!, _parts.CertificatePaper!, _parts.CertificateFit)
                .RunAsync(_user, _saved with { Design = _chosen, TopMm = top, BottomMm = bottom }, CertificateWords.KindOf((string)_kind.SelectedItem), _pending);
            var worked = printed is { IsSuccess: true, Value.Printed: true };
            _message.Kind = worked ? MessageKind.Success : MessageKind.Problem;
            _message.Text = worked
                ? "A test page with made-up details was sent to the printer."
                : printed.IsSuccess ? printed.Value.Message : printed.Error!.Message;
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = true;
            _test.IsEnabled = true;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _test.Focus());
        }
    }

    private void ShowProblem(string text)
    {
        _message.Kind = MessageKind.Problem;
        _message.Text = text;
    }

    private sealed record SchoolSnapshotHolder(SchoolManager.Application.Fees.SchoolSnapshot School, byte[]? Logo, bool Hindi);
}
