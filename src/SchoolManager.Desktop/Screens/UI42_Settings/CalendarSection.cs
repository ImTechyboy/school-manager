using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Calendar and holidays" on UI-42. Save is for the weekly days off. Holidays are added and removed
/// one by one, and only the principal sees them.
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
    private readonly StackPanel _list = new();
    private readonly bool _holidays;

    public CalendarSection(IUnitOfWorkFactory work, IHolidayStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        _work = work;
        _store = store;
        _user = user;
        _holidays = RolePermissions.For(user.Role, SaveClassesAction.Permission) == Grant.Yes;
        Fields.Children.Add(Text("Weekly days off", "SectionTitle"));
        Fields.Children.Add(Row([.. _off]));

        if (!_holidays)
        {
            return;
        }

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
        Fields.Children.Add(Text("Holidays", "SectionTitle"));
        Fields.Children.Add(Row(
            Field("Name", _name, 220), Field("First day", _from, 160), Field("Last day", _to, 160, optional: true),
            Field("For", _who, 200), _add));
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

        return _holidays ? await ListAsync() : read;
    }

    protected override async Task<Result?> WriteAsync()
    {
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
            var remove = Second("Remove");
            remove.Click += async (_, _) => await RemoveAsync(holiday);
            _list.Children.Add(Row(words, remove));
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
        _add.IsEnabled = false;

        try
        {
            var add = new AddHolidayAction(_store);
            var added = await add.RunAsync(_user, holiday, marksConfirmed: false);

            if (added.Error?.Message == AddHolidayAction.MarksThere)
            {
                var message = $"{AddHolidayAction.MarksThere} Add the holiday?";

                if (!(Confirm?.Invoke(message) ?? Ask("Add this holiday?", message, "Add holiday", "Cancel")))
                {
                    return;
                }

                added = await add.RunAsync(_user, holiday, marksConfirmed: true);
            }

            if (!added.IsSuccess)
            {
                Refuse(added.Error!.Message);
                return;
            }

            _name.Text = string.Empty;
            _from.SelectedDate = null;
            _to.SelectedDate = null;
            await ListAsync();
            Say("The holiday was added.");
        }
        finally
        {
            _add.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_add, _name);
            }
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
