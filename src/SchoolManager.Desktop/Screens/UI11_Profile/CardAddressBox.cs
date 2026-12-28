using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>
/// "Address for ID card" with a counter such as "23 of 28" (TASK-087). Until the user types in it, it follows the full
/// address, cut at the end of a word. After a hand edit it is never filled again.
/// </summary>
internal sealed class CardAddressBox : StackPanel
{
    private readonly TextBox _box = FormParts.Box(longest: IdCardAddress.Longest);
    private readonly TextBlock _count = FormParts.Text(string.Empty, "Label");
    private readonly TextBlock _note = FormParts.Text(string.Empty, "Label");
    private readonly CheckBox _right = new() { Name = "IdCardAddressRight", Content = "This address is right" };
    private string _full;
    private readonly bool _savedByHand;
    private readonly bool _savedCheck;
    private readonly string _savedAddress;
    private bool _setting;
    private bool _typed;

    /// <param name="saved">What is saved, or nothing for a new student.</param>
    public CardAddressBox(StudentDetails? saved, string fullAddress)
    {
        _box.Name = "IdCardAddress";
        _savedByHand = saved?.IdCardAddressByHand ?? false;
        _savedCheck = saved?.IdCardAddressCheck ?? false;
        _savedAddress = TextCleaner.Clean(saved?.Address);
        _full = fullAddress;
        System.Windows.Automation.AutomationProperties.SetName(_box, "Address for ID card");
        System.Windows.Automation.AutomationProperties.SetName(_right, "This ID card address is right");
        _right.Margin = new Thickness(0, 4, 0, 0);
        _right.Visibility = Visibility.Collapsed;
        _right.With("Tick");
        _right.Click += (_, _) =>
        {
            Show(_full);
            _right.Focus();
        };
        _count.Name = "IdCardAddressCount";
        _note.Name = "IdCardAddressNote";
        Set(saved is null ? IdCardAddress.Cut(fullAddress) : saved.IdCardAddress ?? string.Empty);
        _box.TextChanged += (_, _) =>
        {
            _typed |= !_setting;
            Show(_full);
        };
        Children.Add(_box);
        Children.Add(_count);
        Children.Add(_note);
        Children.Add(_right);
        Follow(fullAddress);
        _full = fullAddress;
    }

    /// <summary>True once the user has typed in the box in this session, or said that the address is right.</summary>
    public bool ByHand => _typed || _right.IsChecked == true;

    public string Text => _box.Text;

    public TextBox Box => _box;

    /// <summary>The full address changed: the copy follows it, unless a hand edit was ever made.</summary>
    public void Follow(string fullAddress)
    {
        // BUG-540: a full address that changed again is not covered by an earlier "This address is right".
        if (fullAddress != _full)
        {
            _right.IsChecked = false;
        }

        _full = fullAddress;

        if (!ByHand && !_savedByHand)
        {
            Set(IdCardAddress.Cut(fullAddress));
        }

        Show(fullAddress);
    }

    /// <summary>What is wrong with the box, or nothing.</summary>
    public string? Problem(string fullAddress) =>
        TextCleaner.Clean(_box.Text).Length == 0 && TextCleaner.Clean(fullAddress).Length > 0 ? IdCardAddress.Empty
        : IdCardAddress.Length(TextCleaner.Clean(_box.Text)) > IdCardAddress.Longest ? IdCardAddress.TooLong
        : !NameLetters.CanPrint(_box.Text) ? StudentMessages.WrongLetters
        : null;

    private void Set(string text)
    {
        _setting = true;
        _box.Text = text;
        _setting = false;
    }

    private void Show(string fullAddress)
    {
        _count.Text = $"{IdCardAddress.Length(_box.Text)} of {IdCardAddress.Longest}";
        // BUG-528: an address that is right can be said to be right, and then it is no longer to be checked.
        var changed = _savedByHand && TextCleaner.Clean(fullAddress) != _savedAddress;
        var toCheck = changed || _savedCheck;
        _note.Text = !toCheck || ByHand ? string.Empty
            : changed ? "Full address changed. Check the ID card address."
            : "Check the ID card address.";
        _note.Visibility = _note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _right.Visibility = toCheck && !_typed && TextCleaner.Clean(_box.Text).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>The House pick-list: no house, or one of the houses in use.</summary>
internal static class HousePick
{
    public static ComboBox Make(IReadOnlyList<HouseChoice> houses, long? saved)
    {
        var items = new List<Pick<long?>> { new(null, "No house") };
        items.AddRange(houses.Select(house => new Pick<long?>(house.Id, house.Active ? house.Name : $"{house.Name} (not in use)")));
        var box = FormParts.List(items.Cast<object>(), items.Find(item => item.Value == saved) ?? items[0]);
        box.Name = "HouseBox";
        return box;
    }

    public static long? Chosen(ComboBox box) => (box.SelectedItem as Pick<long?>)?.Value;
}
