using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Houses" on UI-42 (TASK-087, DEC-125): a name and one of six colours, added and changed one by one. A house is
/// never deleted: one with students can be made inactive, and then it is not offered to a student again.
/// The principal and an admin may change them. There is nothing for Save to save.
/// </summary>
public sealed class HousesSection : SettingsSection
{
    // The six main colours of the ID card design (docs/approved/task-088/design-spec.md).
    private static readonly Dictionary<HouseColour, string> Main = new()
    {
        [HouseColour.Red] = "#C81E22",
        [HouseColour.Green] = "#188C42",
        [HouseColour.Blue] = "#1E5CCD",
        [HouseColour.Yellow] = "#FAC818",
        [HouseColour.Orange] = "#F48018",
        [HouseColour.Purple] = "#7434AA",
    };

    private readonly IHouseStore _store;
    private readonly CurrentUser _user;
    private readonly TextBox _name = Box(HouseRules.LongestName);
    private readonly ComboBox _colour = new();
    private readonly Button _add = Second("Add house");
    private readonly Button _cancel = Second("Cancel");
    private readonly WrapPanel _boxes;
    private readonly StackPanel _list = new() { Name = "Houses" };

    // The house whose details are in the boxes for correcting, or null for a new one.
    private House? _editing;

    public HousesSection(IHouseStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        _store = store;
        _user = user;
        _name.Name = "HouseName";
        _colour.Name = "HouseColour";
        _colour.SetResourceReference(StyleProperty, "DropDown");
        _add.Name = "AddHouse";
        _add.VerticalAlignment = VerticalAlignment.Bottom;
        _add.Click += async (_, _) => await AddAsync();
        _cancel.Name = "CancelHouse";
        _cancel.VerticalAlignment = VerticalAlignment.Bottom;
        _cancel.Visibility = Visibility.Collapsed;
        _cancel.Click += (_, _) =>
        {
            Clear();
            Edit(null);
        };

        foreach (var colour in Enum.GetValues<HouseColour>())
        {
            _colour.Items.Add(colour);
        }

        _colour.SelectedIndex = 0;
        Fields.Children.Add(Text(
            "Each house has a name and a colour. The ID card prints the house name in words as well as in its colour. A house is never deleted: make it inactive when it is not used any more.",
            "Body"));
        _boxes = Row(Field("Name", _name, 220), Field("Colour", _colour, 160), _add, _cancel);
        Fields.Children.Add(_boxes);
        Fields.Children.Add(_list);
    }

    // Nothing here is saved by the footer's Save: each house is saved on its own.
    protected override bool MaySave => false;

    protected override async Task<Result> ReadAsync() => await ListAsync();

    protected override Task<Result?> WriteAsync() => Task.FromResult<Result?>(null);

    // A house typed and not yet added counts as unsaved.
    protected override string Snapshot() => $"{_name.Text}|{_colour.SelectedItem}|{_editing?.Id}";

    private async Task<Result> ListAsync()
    {
        var read = await new ReadHousesAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        _list.Children.Clear();

        if (read.Value.Count == 0)
        {
            _list.Children.Add(Text("No houses yet. A school without houses uses one school colour on its cards."));
        }

        foreach (var house in read.Value)
        {
            var swatch = new Border
            {
                Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 8),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Main[house.Colour])),
            };
            var students = house.Students == 1 ? "1 student" : $"{house.Students.ToString(CultureInfo.InvariantCulture)} students";
            var words = Text($"{house.Name}  ·  {house.Colour}  ·  {students}{(house.Active ? string.Empty : "  ·  not in use")}", "Body");
            words.VerticalAlignment = VerticalAlignment.Center;
            words.Margin = new Thickness(0, 0, 12, 8);
            var edit = Second("Edit");
            edit.Click += (_, _) =>
            {
                Clear();
                Edit(house);
            };
            var toggle = Second(house.Active ? "Make inactive" : "Make active");
            toggle.Click += async (_, _) => await SetActiveAsync(house);
            _list.Children.Add(Row(swatch, words, edit, toggle));
        }

        return read;
    }

    private async Task AddAsync()
    {
        Clear();
        var colour = (HouseColour)_colour.SelectedItem;
        var had = KeyboardPlace.IsOn(_add);

        // The boxes are emptied after saving, so anything typed or chosen meanwhile would be lost (DEC-52).
        _boxes.IsEnabled = false;
        _list.IsEnabled = false;

        try
        {
            var editing = _editing;
            var saved = editing is null
                ? await new AddHouseAction(_store).RunAsync(_user, _name.Text, colour)
                : await new ChangeHouseAction(_store).RunAsync(_user, editing.Id, editing.Version, _name.Text, colour);

            if (!saved.IsSuccess)
            {
                Refuse(saved.Error!.Message);
                return;
            }

            Edit(null);
            await ListAsync();
            Say(editing is null ? "The house was added." : "The house was changed.");
        }
        finally
        {
            _boxes.IsEnabled = true;
            _list.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_add, _name);
            }
        }
    }

    // Puts a house into the boxes to be corrected, or empties them.
    private void Edit(House? house)
    {
        _editing = house;
        _name.Text = house?.Name ?? string.Empty;
        _colour.SelectedItem = house?.Colour ?? HouseColour.Red;
        _add.Content = house is null ? "Add house" : "Save house";
        _cancel.Visibility = house is null ? Visibility.Collapsed : Visibility.Visible;

        if (house is not null)
        {
            _name.Focus();
        }
    }

    private async Task SetActiveAsync(House house)
    {
        Clear();
        var done = await new SetHouseActiveAction(_store).RunAsync(_user, house.Id, house.Version, !house.Active);
        await ListAsync();

        if (done.IsSuccess)
        {
            Say(house.Active ? "The house is not in use any more." : "The house is in use again.");
        }
        else
        {
            Refuse(done.Error!.Message);
        }

        // The button that was pressed is gone with its line.
        _name.Focus();
    }
}
