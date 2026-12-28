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

        var left = new StackPanel { Width = 480 };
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
            Background = System.Windows.Media.Brushes.White, Child = _preview, HorizontalAlignment = HorizontalAlignment.Left,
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

    public bool HasChanges => _loaded && _chosen != _saved.Design;

    /// <summary>The keyboard goes to the chosen design (DEC-48).</summary>
    public void FocusStart() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _choices[_chosen].Focus());

    /// <summary>Leaves the page without saving: the saved choice shows again.</summary>
    public void Discard()
    {
        if (_loaded)
        {
            _message.Text = string.Empty;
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
        _school = new SchoolSnapshotHolder(school.Value, logo);
        _saved = look.Value;
        _chosen = Designs.Any(one => one.Design == _saved.Design) ? _saved.Design : CertificateDesign.Standard;
        _loaded = true;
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

        // Two drawings can run at once. Only the newest one is shown (BUG-480).
        var mine = ++_drawings;
        var design = _chosen;
        var picture = await PictureAsync(design, CertificateWords.KindOf((string)_kind.SelectedItem), 70);

        if (mine == _drawings)
        {
            _preview.Source = picture;
        }
    }

    private async Task<BitmapImage> PictureAsync(CertificateDesign design, CertificateKind kind, int dots)
    {
        var sample = CertificateLookRules.Sample(kind, design, _school!.School, _school.Logo, hindi: false);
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
            // The choice can change while it saves: what is saved is what was chosen when Save was pressed (BUG-478).
            var choice = _chosen;
            var saved = await new SaveCertificateLookAction(_parts.CertificateLook!).RunAsync(_user, _saved with { Design = choice });

            if (saved.IsSuccess)
            {
                _saved = _saved with { Design = choice };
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
            var printed = await new PrintCertificateTestAction(_parts.CertificateLook!, _parts.Pc!, _parts.CertificatePaper!)
                .RunAsync(_user, _saved with { Design = _chosen }, CertificateWords.KindOf((string)_kind.SelectedItem));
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

    private sealed record SchoolSnapshotHolder(SchoolManager.Application.Fees.SchoolSnapshot School, byte[]? Logo);
}
