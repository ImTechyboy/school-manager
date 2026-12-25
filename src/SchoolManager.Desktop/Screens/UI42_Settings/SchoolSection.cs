using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>"School" on UI-42: the details that are printed, and the logo.</summary>
public sealed class SchoolSection : SettingsSection
{
    private readonly ISchoolStore _store;
    private readonly CurrentUser _user;
    private readonly string _publicKey;
    private readonly TextBox[] _boxes;
    private readonly Image _logo = new() { Name = "Logo", MaxWidth = 120, MaxHeight = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _noLogo = Text("No logo.");
    private byte[]? _picture;
    private LogoChange? _change;
    private long _version;

    /// <param name="nameIsSet">In setup, the name was entered with its licence key one step earlier.</param>
    public SchoolSection(
        ISchoolStore store, CurrentUser user, string publicKey = LicenceKey.AppPublicKey, bool nameIsSet = false)
    {
        _store = store;
        _user = user;
        _publicKey = publicKey;
        (string Name, string Label, int Longest, bool Optional)[] fields =
        [
            ("SchoolName", "School name", 120, false),
            ("NameHindi", "Name in Hindi", 120, true),
            ("Address", "Address", 200, false),
            ("AddressHindi", "Address in Hindi", 200, true),
            ("Phone", "Phone", 40, false),
            ("Email", "Email", 100, true),
            ("Board", "Board", 60, true),
            ("Affiliation", "Affiliation number", 40, true),
            ("Udise", "UDISE code", 40, true),
            ("Registration", "Registration number", 40, true),
            ("Gstin", "GSTIN", 20, true),
        ];
        _boxes = fields.Select(field =>
        {
            var box = Box(field.Longest);
            box.Name = field.Name;
            return box;
        }).ToArray();

        if (nameIsSet)
        {
            _boxes[0].IsEnabled = false;
            Fields.Children.Add(Text("The school's name belongs to the licence key. Press Back to change it."));
        }

        Fields.Children.Add(Row(fields.Select((field, i) => (UIElement)Field(field.Label, _boxes[i], optional: field.Optional)).ToArray()));

        var choose = Second("Choose logo");
        choose.Name = "ChooseLogo";
        choose.Click += (_, _) => Choose();
        var remove = Second("Remove logo");
        remove.Name = "RemoveLogo";
        remove.Click += (_, _) =>
        {
            Clear();
            _change = _picture is null ? null : new LogoChange(null);
            Show(null);
        };
        Fields.Children.Add(Text("Logo", "SectionTitle"));
        Fields.Children.Add(_logo);
        Fields.Children.Add(_noLogo);
        Fields.Children.Add(Row(choose, remove));
    }

    /// <summary>The file to take as the logo, or null. Screen checks put their own here.</summary>
    public Func<string?> ChooseFile { get; set; } = AskForFile;

    /// <summary>The licence key warning before a new name is saved. Screen checks answer here.</summary>
    public Func<string, bool>? ConfirmName { get; set; }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadSchoolAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        var p = read.Value.Profile;
        string?[] values =
        [
            p.Name, p.NameHindi, p.Address, p.AddressHindi, p.Phone, p.Email, p.Board, p.AffiliationNo,
            p.UdiseCode, p.RegistrationNo, p.Gstin,
        ];

        for (var i = 0; i < values.Length; i++)
        {
            _boxes[i].Text = values[i] ?? string.Empty;
        }

        _version = read.Value.Version;
        _picture = read.Value.Logo;
        _change = null;
        Show(_picture);
        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var t = _boxes.Select(box => box.Text).ToArray();
        var profile = new SchoolProfile(t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[9], t[10]);
        var save = new SaveSchoolAction(_store, _publicKey);
        var saved = await save.RunAsync(_user, profile, _version, _change, nameConfirmed: false);

        if (saved.Error?.Message == SaveSchoolAction.NameWarning)
        {
            var go = ConfirmName?.Invoke(SaveSchoolAction.NameWarning)
                ?? Ask("Change the school's name?", SaveSchoolAction.NameWarning, "Change name", "Keep the old name");

            return go ? await save.RunAsync(_user, profile, _version, _change, nameConfirmed: true) : null;
        }

        return saved;
    }

    protected override string Snapshot() =>
        string.Join('\u001f', _boxes.Select(box => box.Text)) + (_change is null ? "" : "\u001flogo");

    private void Choose()
    {
        Clear();

        if (ChooseFile() is not { } path)
        {
            return;
        }

        if (LogoShrinker.From(path) is not { } logo)
        {
            Refuse(SaveSchoolAction.LogoRefused);
            return;
        }

        _change = new LogoChange(logo);
        Show(logo.Content);
    }

    private void Show(byte[]? content)
    {
        BitmapImage? picture = null;

        if (content is not null)
        {
            try
            {
                picture = new BitmapImage();
                picture.BeginInit();
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.StreamSource = new MemoryStream(content);
                picture.EndInit();
            }
            catch (Exception error) when (error is IOException or NotSupportedException or FormatException
                or System.Runtime.InteropServices.COMException)
            {
                // A damaged picture is shown as none, and can be chosen again.
                picture = null;
            }
        }

        _logo.Source = picture;
        _logo.Visibility = picture is null ? Visibility.Collapsed : Visibility.Visible;
        _noLogo.Visibility = picture is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string? AskForFile()
    {
        var box = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg" };

        return box.ShowDialog() == true ? box.FileName : null;
    }
}
