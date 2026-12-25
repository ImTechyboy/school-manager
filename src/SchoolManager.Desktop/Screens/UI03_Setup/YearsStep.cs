using System.Globalization;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Time;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>Step 3: the school year, and the month fees start from (RULE-26).</summary>
public sealed class YearsStep : SettingsSection
{
    private readonly ISetupStore _store;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly ComboBox _start;
    private readonly ComboBox _from = FormParts.List([]);
    private readonly TextBlock _year = Text(string.Empty, "Body");

    public YearsStep(ISetupStore store, IClock clock, CurrentUser user)
    {
        _store = store;
        _clock = clock;
        _user = user;
        _start = FormParts.List(Enumerable.Range(1, 12)
            .Select(month => new Pick<int>(month, CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month))));
        _start.Name = "StartMonth";
        _from.Name = "FeesFrom";
        _year.Name = "CurrentYear";
        _start.SelectionChanged += (_, _) => ShowYear();
        Fields.Children.Add(Row(Field("The school year starts in", _start)));
        Fields.Children.Add(_year);
        Fields.Children.Add(Row(Field("Fees start from", _from)));
        Fields.Children.Add(Text("Enter anything unpaid from before this month as previous dues."));
    }

    private int StartMonth => ((Pick<int>)_start.SelectedItem).Value;

    private DateOnly? From => (_from.SelectedItem as Pick<DateOnly>)?.Value;

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadYearsAction(_store).RunAsync(_user);

        if (read.IsSuccess)
        {
            _start.SelectedIndex = read.Value.StartMonth - 1;
            Offer(read.Value.FeesFrom);
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync() =>
        await new SaveYearsAction(_store, _clock).RunAsync(_user, new SchoolYears(StartMonth, From));

    protected override string Snapshot() => $"{_start.SelectedIndex}|{From}";

    private void ShowYear()
    {
        var year = AcademicYear.For(_clock.Today, StartMonth);
        _year.Text = $"The school year now is {year.Label}, from {IndianFormat.Date(year.Start)} to {IndianFormat.Date(year.End)}.";
        Offer(From);
    }

    // This month, unless another month of this school year was chosen.
    private void Offer(DateOnly? chosen)
    {
        var months = SaveYearsAction.FeeMonths(_clock.Today, StartMonth)
            .Select(month => new Pick<DateOnly>(month, month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)))
            .ToList();
        _from.ItemsSource = months;
        _from.SelectedItem = months.Find(month => month.Value == chosen) ?? months[^1];
    }
}
