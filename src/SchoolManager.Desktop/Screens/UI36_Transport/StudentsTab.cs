using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI36_Transport;

/// <summary>
/// The Students tab of UI-36 (TASK-072): choose a route to see each stop's students and "32 of 40 seats", give a student a
/// stop from a day or change it, and stop the bus. More students than seats is a warning, and the stop is saved (RULE-38).
/// The bus fee of each month follows the stop. The principal and an admin may change, the others look.
/// </summary>
public sealed class StudentsView : TransportView
{
    private readonly ComboBox _route = FormParts.List([]);
    private readonly TextBlock _seats = Words(string.Empty, "SectionTitle");
    private readonly StackPanel _stops = new() { Name = "StopStudents" };
    private readonly TextBox _admissionNo = Box("BusAdmissionNo", 30);
    private readonly Button _find = Second("Find student", "FindBusStudent");
    private readonly TextBlock _found = Words(string.Empty, "Body");
    private readonly ComboBox _stop = FormParts.List([]);
    private readonly DatePicker _day = FormParts.Date(DateOnly.FromDateTime(DateTime.Today));
    private readonly Button _give = Second("Give stop", "GiveBusStop");
    private readonly Button _end = Second("Stop the bus", "StopTheBus");
    private readonly StackPanel _old = new() { Name = "OldBusFee" };
    private readonly WrapPanel _form;
    private IReadOnlyList<BusRoute> _routes = [];
    private IReadOnlyList<(long Id, string Text)> _choices = [];
    private BusStudent? _student;

    public StudentsView(ITransportStore store, ITransportStudents students, CurrentUser user, bool may, Func<DateOnly> today)
        : base(store, user, may, students)
    {
        _route.Name = "BusRoute";
        _stop.Name = "BusStopChoice";
        _day.Name = "BusDay";
        _day.SelectedDate = today().ToDateTime(TimeOnly.MinValue);
        Page.Children.Add(Words("Choose a route to see the students of each stop and how many seats are used. A stop is given from a day: the old stop ends the day before. A month is charged by the stop on its 1st (or the stop that starts later in that month), so a change counts from the next month. More students than seats is only a warning.", "Label"));
        Page.Children.Add(Wrap(Field("Route", _route, 320)));
        Page.Children.Add(_seats);
        Page.Children.Add(_stops);
        _route.SelectionChanged += async (_, _) => await ShowRouteAsync();
        _find.VerticalAlignment = VerticalAlignment.Bottom;
        _give.VerticalAlignment = VerticalAlignment.Bottom;
        _end.VerticalAlignment = VerticalAlignment.Bottom;
        _find.Click += async (_, _) => await FindAsync();
        _give.Click += async (_, _) => await GiveAsync();
        _end.Click += async (_, _) => await StopAsync();
        _give.IsEnabled = false;
        _end.IsEnabled = false;
        _form = Wrap(
            Field("Admission number", _admissionNo, 180), _find, Field("Stop", _stop, 320), Field("From the day", _day, 170), _give, _end);

        if (may)
        {
            Page.Children.Add(Words("Give a stop or stop the bus", "SectionTitle"));
            Page.Children.Add(_form);
            Page.Children.Add(_found);
        }

        Page.Children.Add(_old);
    }

    // A number not yet searched, or a found student with a stop chosen that was not given, is not saved (BUG-577).
    public override bool HasUnsavedWork => (_admissionNo.Text.Length > 0 && _student is null) || (_student is not null && _stop.SelectedIndex >= 0);

    public override void FocusStart() => (May ? _admissionNo : (FrameworkElement)_route).Focus();

    protected override async Task ReadAsync()
    {
        var read = await new ReadRoutesAction(Store).RunAsync(User);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        // What is chosen stays chosen when the tab is opened again.
        var keepRoute = _route.SelectedIndex >= 0 && _route.SelectedIndex < _routes.Count ? _routes[_route.SelectedIndex].Id : (long?)null;
        var keepStop = _stop.SelectedIndex >= 0 && _stop.SelectedIndex < _choices.Count ? _choices[_stop.SelectedIndex].Item1 : (long?)null;
        _routes = [.. read.Value.Where(route => route.Active)];
        _route.ItemsSource = _routes.Select(route => (object)route.Name).ToList();

        if (May)
        {
            var choices = new List<(long, string)>();

            foreach (var route in _routes)
            {
                var stops = await new ReadStopsAction(Store).RunAsync(User, route.Id);

                if (stops.IsSuccess)
                {
                    choices.AddRange(stops.Value.Where(stop => stop.Active).Select(stop => (stop.Id, $"{route.Name}, {stop.Name}  ({Rupees(stop.Fee)})")));
                }
            }

            _choices = choices;
            _stop.ItemsSource = choices.Select(choice => (object)choice.Item2).ToList();
            _stop.SelectedIndex = keepStop is null ? -1 : choices.FindIndex(choice => choice.Item1 == keepStop);
        }

        if (_routes.Count > 0)
        {
            _route.SelectedIndex = Math.Max(0, _routes.ToList().FindIndex(route => route.Id == keepRoute));
        }
        else
        {
            _seats.Text = "No routes yet. Add a route and its stops first.";
        }

        await ListOldAsync();
    }

    private async Task ShowRouteAsync()
    {
        if (_route.SelectedIndex < 0 || Students is null)
        {
            return;
        }

        var read = await new ReadRouteStudentsAction(Students).RunAsync(User, _routes[_route.SelectedIndex].Id);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        var route = read.Value;
        _seats.Text = route.Seats == 0
            ? $"{route.Used.ToString(CultureInfo.InvariantCulture)} students. This route has no vehicle yet, so there is no count of seats."
            : $"{route.Used.ToString(CultureInfo.InvariantCulture)} of {route.Seats.ToString(CultureInfo.InvariantCulture)} seats{(route.OverSeats ? ". More students than seats: the stops are kept, but check the vehicle." : string.Empty)}";
        _stops.Children.Clear();

        foreach (var stop in route.Stops)
        {
            _stops.Children.Add(Words(
                $"{stop.Stop.Name}  ·  {Rupees(stop.Stop.Fee)}  ·  {TransportRules.Students(stop.Students.Count)}{(stop.Stop.Active ? string.Empty : "  ·  not in use")}", "SectionTitle", 4));

            foreach (var student in stop.Students)
            {
                _stops.Children.Add(Words($"{student.Name}  ·  {student.AdmissionNo}  ·  {student.ClassText}  ·  from {student.From:d MMM yyyy}", "Body", 2));
            }
        }
    }

    private async Task ListOldAsync()
    {
        if (Students is null)
        {
            return;
        }

        var read = await new ReadOldBusFeeAction(Students).RunAsync(User);
        _old.Children.Clear();

        if (!read.IsSuccess || read.Value.Count == 0)
        {
            return;
        }

        _old.Children.Add(Words("Charged twice?", "SectionTitle", 4));
        _old.Children.Add(Words(
            "These students have a bus stop and also pay a fee type of the school that is named like a bus fee. The bus fee now comes from the stop, so stop the old fee for them (opt them out of it on their fees) to avoid charging twice.", "Label", 4));

        foreach (var student in read.Value)
        {
            _old.Children.Add(Words($"{student.Name}  ·  {student.ClassText}  ·  {student.FeeType}", "Body", 2));
        }
    }

    private async Task FindAsync()
    {
        Clear();
        _student = null;
        _give.IsEnabled = false;
        _end.IsEnabled = false;
        _found.Text = string.Empty;

        if (Students is null)
        {
            return;
        }

        var read = await new FindBusStudentAction(Students).RunAsync(User, _admissionNo.Text);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        _student = read.Value;
        _give.IsEnabled = true;
        _end.IsEnabled = read.Value.StopText is not null || read.Value.ComingText is not null;
        _found.Text = $"{read.Value.Name}  ·  {read.Value.ClassText}  ·  {(read.Value.StopText is null ? "no stop now" : "stop now: " + read.Value.StopText)}{(read.Value.ComingText is null ? string.Empty : "  ·  stop to come: " + read.Value.ComingText)}";
        _stop.Focus();
    }

    private DateOnly Day() => _day.SelectedDate is { } date ? DateOnly.FromDateTime(date) : DateOnly.FromDateTime(DateTime.Today);

    private async Task GiveAsync()
    {
        Clear();

        if (_student is not { } student || Students is null)
        {
            return;
        }

        if (_stop.SelectedIndex < 0)
        {
            Refuse("Choose the stop.");
            return;
        }

        var had = KeyboardPlace.IsOn(_give);
        _form.IsEnabled = false;

        try
        {
            var done = await new AssignStopAction(Students).RunAsync(User, student.StudentId, _choices[_stop.SelectedIndex].Id, Day());

            if (!done.IsSuccess)
            {
                Refuse(done.Error!.Message);
                return;
            }

            Say(done.Value.OverSeats
                ? $"The stop was given. {StopRules.SeatsWarning(done.Value.Used, done.Value.Seats)}"
                : "The stop was given. The bus fee follows it. A changed stop counts from next month.");
            Reset();
            await ShowRouteAsync();
            await ListOldAsync();
        }
        finally
        {
            _form.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_give, _admissionNo);
            }
        }
    }

    private async Task StopAsync()
    {
        Clear();

        if (_student is not { } student || Students is null)
        {
            return;
        }

        var had = KeyboardPlace.IsOn(_end);
        _form.IsEnabled = false;

        try
        {
            // The bus ends the day before the day chosen (RULE-38).
            var done = await new StopBusAction(Students).RunAsync(User, student.StudentId, Day().AddDays(-1));

            if (!done.IsSuccess)
            {
                Refuse(done.Error!.Message);
                return;
            }

            Say("The bus was stopped. Months that are billed stay, and the months after them that are not billed are cancelled.");
            Reset();
            await ShowRouteAsync();
        }
        finally
        {
            _form.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_end, _admissionNo);
            }
        }
    }

    private void Reset()
    {
        _student = null;
        _stop.SelectedIndex = -1;
        _admissionNo.Text = string.Empty;
        _found.Text = string.Empty;
        _give.IsEnabled = false;
        _end.IsEnabled = false;
    }
}
