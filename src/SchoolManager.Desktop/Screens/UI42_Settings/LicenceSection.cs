using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Licence" on UI-42, and step 1 of setup: the school's name and its licence key. A saved key is
/// never shown again (RULE-16).
/// </summary>
public sealed class LicenceSection : SettingsSection
{
    private const int LongestName = 120;
    private const int LongestKey = 1000;

    private readonly Func<Task<Result<LicenceState>>>? _read;
    private readonly Func<string, string, Task<Result>> _save;
    private readonly TextBlock _state = Text(string.Empty, "Body");
    private readonly TextBox _name = Box(LongestName);
    private readonly TextBox _key = Box(LongestKey);
    private LicenceState? _saved;

    /// <summary>A key entered for a school that is already here.</summary>
    public LicenceSection(ILicenceStore store, CurrentUser user, string publicKey)
        : this(
            () => new ReadLicenceAction(store, publicKey).RunAsync(user),
            (name, key) => new SaveLicenceAction(store, publicKey).RunAsync(user, name, key))
    {
    }

    /// <summary>A PC with no school yet. Saving makes the school's data.</summary>
    public LicenceSection(INewSchool pc, string publicKey)
        : this(null, new StartSchoolAction(pc, publicKey).RunAsync)
    {
    }

    private LicenceSection(Func<Task<Result<LicenceState>>>? read, Func<string, string, Task<Result>> save)
    {
        _read = read;
        _save = save;
        _name.Name = "LicenceName";
        _key.Name = "LicenceKey";
        _state.Name = "LicenceState";
        Fields.Children.Add(_state);
        Fields.Children.Add(Text("The key works only with the school's name it was made for."));
        Fields.Children.Add(Row(Field("School name", _name, 480)));
        Fields.Children.Add(Row(Field("Licence key", _key, 480)));
    }

    protected override async Task<Result> ReadAsync()
    {
        // Straight after the school's data is made, the form is not read from it but left as it is.
        if (_read is null)
        {
            _state.Text = "Enter the school's name and the licence key you were given.";
            return Result.Success();
        }

        var read = await _read();

        if (read.IsSuccess)
        {
            _saved = read.Value;
            _name.Text = _saved.SchoolName;
            _key.Clear();
            _state.Text = _saved.IsValid
                ? $"✓ The licence key for {_saved.SchoolName} is entered and works."
                : $"There is no working licence key for {_saved.SchoolName}.";
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        // Nothing to save. The key that is there is not asked for again.
        if (_saved is { IsValid: true } && _key.Text.Trim().Length == 0 && _name.Text == _saved.SchoolName)
        {
            return Result.Success();
        }

        var saved = await _save(_name.Text, _key.Text);

        if (!saved.IsSuccess)
        {
            Wrong = saved.Error!.Message == SaveLicenceAction.NoName ? _name : _key;
        }

        return saved;
    }

    /// <summary>A school name or a licence key is typed, so leaving this page would lose it (DEC-103).</summary>
    public bool HasTyped => _name.Text.Trim().Length > 0 || _key.Text.Trim().Length > 0;

    protected override string Snapshot() => $"{_name.Text}\u001f{_key.Text.Trim()}";
}
