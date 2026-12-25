using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Calendar and holidays" on UI-42. Save is for the weekly days off. Holidays are added and removed
/// one by one. The principal and an admin may change both (DEC-49).
/// </summary>
public sealed class CalendarSection : SettingsSection
{
    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private static readonly (HolidayFor Who, string Text)[] Who =
        [(HolidayFor.Both, "Students and staff"), (HolidayFor.Students, "Students only"), (HolidayFor.Staff, "Staff only")];

    private readonly IUnitOfWorkFactory _work;
    private readonly IHolidayStore _store;
    private readonly CurrentUser _user;
    private readonly List<CheckBox> _off = [.. Days.Select(Tick)];
    private readonly TextBox _name = Box(60);
    private readonly DatePicker _from = Date();
    private readonly DatePicker _to = Date();
    private readonly ComboBox _who = new();
    private readonly Button _add = Second("Add holiday");
    private readonly Button _cancel = Second("Cancel");
    private readonly WrapPanel _boxes;
    private readonly StackPanel _list = new();

    // The holiday whose details are in the boxes for correcting, or null for a new one.
    private Holiday? _editing;

    public CalendarSection(IUnitOfWorkFactory work, IHolidayStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        _work = work;
        _store = store;
        _user = user;
        Fields.Children.Add(Text("Weekly days off", "SectionTitle"));
        Fields.Children.Add(Row([.. _off]));

        _name.Name = "HolidayName";
        _from.Name = "From";
        _to.Name = "To";
        _add.Name = "AddHoliday";
        _list.Name = "Holidays";
        _who.SetResourceReference(StyleProperty, "DropDown");

        foreach (var (_, text) in Who)
        {
            _who.Items.Add(text);
        }

        _who.SelectedIndex = 0;
        _add.VerticalAlignment = VerticalAlignment.Bottom;
        _add.Click += async (_, _) => await AddAsync();
        _cancel.Name = "CancelHoliday";
        _cancel.VerticalAlignment = VerticalAlignment.Bottom;
        _cancel.Visibility = Visibility.Collapsed;
        _cancel.Click += (_, _) =>
        {
            Clear();
            Edit(null);
        };
        Fields.Children.Add(Text("Holidays", "SectionTitle"));
        _boxes = Row(
            Field("Name", _name, 220), Field("First day", _from, 160), Field("Last day", _to, 160, optional: true),
            Field("For", _who, 200), _add, _cancel);
        Fields.Children.Add(_boxes);
        Fields.Children.Add(_list);
    }

    /// <summary>The questions before attendance is covered or a holiday removed. Screen checks answer here.</summary>
    public Func<string, bool>? Confirm { get; set; }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadWeeklyOffAction(_work).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        for (var i = 0; i < _off.Count; i++)
        {
            _off[i].IsChecked = read.Value.Contains(i + 1);
        }

        return await ListAsync();
    }

    protected override async Task<Result?> WriteAsync()
    {
        // Save is only for the weekly days off, so "Saved." must not be shown over a holiday that is not.
        if (_name.Text.Length > 0 || _from.SelectedDate is not null || _to.SelectedDate is not null)
        {
            return Result.Failure(new AppError(
                AppErrorKind.Input,
                _editing is null
                    ? "Press Add holiday first, or empty its boxes. Then press Save."
                    : "Press Save holiday or Cancel first. Then press Save."));
        }

        var days = Enumerable.Range(1, 7).Where(day => _off[day - 1].IsChecked == true).ToList();

        return await new SaveWeeklyOffAction(_work).RunAsync(_user, days);
    }

    // A holiday typed and not yet added counts as unsaved. The ticks alone are what Save saves.
    protected override string Snapshot() =>
        string.Concat(_off.Select(day => day.IsChecked == true ? '1' : '0'))
        + $"|{_name.Text}|{_from.SelectedDate}|{_to.SelectedDate}";

    private async Task<Result> ListAsync()
    {
        var read = await new ReadHolidaysAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        _list.Children.Clear();

        if (read.Value.Count == 0)
        {
            _list.Children.Add(Text("No holidays yet."));
        }

        foreach (var holiday in read.Value)
        {
            var dates = holiday.From == holiday.To ? Shown(holiday.From) : $"{Shown(holiday.From)} to {Shown(holiday.To)}";
            var words = Text($"{holiday.Name}  ·  {dates}  ·  {Who.Single(w => w.Who == holiday.AppliesTo).Text}", "Body");
            words.VerticalAlignment = VerticalAlignment.Center;
            words.Margin = new Thickness(0, 0, 12, 8);
            var edit = Second("Edit");
            edit.Click += (_, _) =>
            {
                Clear();
                Edit(holiday);
            };
            var remove = Second("Remove");
            remove.Click += async (_, _) => await RemoveAsync(holiday);
            _list.Children.Add(Row(words, edit, remove));
        }

        return read;
    }

    private async Task AddAsync()
    {
        Clear();

        if (_from.SelectedDate is not { } from)
        {
            Refuse("Enter the holiday's first day.");
            return;
        }

        var holiday = new NewHoliday(
            _name.Text,
            DateOnly.FromDateTime(from),
            DateOnly.FromDateTime(_to.SelectedDate ?? from),
            Who[_who.SelectedIndex].Who);
        var had = KeyboardPlace.IsOn(_add);
        var box = !had && Window.GetWindow(this) is { } window
            && FocusManager.GetFocusedElement(window) is FrameworkElement focused && _boxes.IsAncestorOf(focused)
                ? focused
                : null;

        // The boxes are emptied after saving, so anything typed or chosen meanwhile would be lost (DEC-52).
        _boxes.IsEnabled = false;
        _list.IsEnabled = false;

        try
        {
            var editing = _editing;
            Task<Result> Save(bool confirmed) => editing is null
                ? new AddHolidayAction(_store).RunAsync(_user, holiday, confirmed)
                : new ChangeHolidayAction(_store).RunAsync(_user, editing.Id, editing.Version, holiday, confirmed);
            var added = await Save(false);

            if (added.Error?.Message == AddHolidayAction.MarksThere)
            {
                var message = $"{AddHolidayAction.MarksThere} Save the holiday?";

                if (!(Confirm?.Invoke(message) ?? Ask("Save this holiday?", message, "Save holiday", "Cancel")))
                {
                    return;
                }

                added = await Save(true);
            }

            if (!added.IsSuccess)
            {
                Refuse(added.Error!.Message);
                return;
            }

            Edit(null);
            await ListAsync();
            Say(editing is null ? "The holiday was added." : "The holiday was changed.");
        }
        finally
        {
            _boxes.IsEnabled = true;
            _list.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_add, _name);
            }
            else if (box is not null)
            {
                KeyboardPlace.Return(box, box);
            }
        }
    }

    // Puts a holiday into the boxes to be corrected, or empties them.
    private void Edit(Holiday? holiday)
    {
        _editing = holiday;
        _name.Text = holiday?.Name ?? string.Empty;
        _from.SelectedDate = holiday?.From.ToDateTime(TimeOnly.MinValue);
        _to.SelectedDate = holiday?.To.ToDateTime(TimeOnly.MinValue);
        _who.SelectedIndex = holiday is null ? 0 : Array.FindIndex(Who, w => w.Who == holiday.AppliesTo);
        _add.Content = holiday is null ? "Add holiday" : "Save holiday";
        _cancel.Visibility = holiday is null ? Visibility.Collapsed : Visibility.Visible;

        if (holiday is not null)
        {
            _name.Focus();
        }
    }

    private async Task RemoveAsync(Holiday holiday)
    {
        Clear();
        var question = $"Remove the holiday {holiday.Name}?";

        if (!(Confirm?.Invoke(question) ?? Ask(question, string.Empty, "Remove holiday", "Keep it")))
        {
            return;
        }

        var removed = await new RemoveHolidayAction(_store).RunAsync(_user, holiday.Id, holiday.Version);

        if (_editing?.Id == holiday.Id)
        {
            Edit(null);
        }

        await ListAsync();

        if (removed.IsSuccess)
        {
            Say("The holiday was removed.");
        }
        else
        {
            Refuse(removed.Error!.Message);
        }

        // The button that was pressed is gone with its line.
        _name.Focus();
    }

    private static string Shown(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static DatePicker Date()
    {
        var date = new DatePicker();
        date.SetResourceReference(StyleProperty, "DateBox");
        return date;
    }
}
