using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI36_Transport;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-071: UI-36 Transport, its two tabs, who may change, and the refusal for a stop that students use.</summary>
internal static class TransportCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Changes(themes));
        problems.AddRange(HalfWidth(themes));
        problems.AddRange(StudentsFlow(themes));
        problems.AddRange(ViewOnly(themes));
        problems.AddRange(Wheel(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"transport-{theme}";
        var (window, page, _) = Open(themes, new Store(), Role.Principal, theme == AppTheme.Dark);
        var tabs = Named<SegmentedChoice>(page, "TransportTabs");
        var words = SettingsCheck.Words(page);

        if (!tabs.Items.Cast<object>().SequenceEqual(["Routes and stops", "Vehicles", "Students"]))
        {
            yield return $"{name}: the tabs are not Routes and stops, Vehicles and Students";
        }

        if (!words.Any(one => one.StartsWith("North  ·  RJ14 PA 1234 (Big bus)", StringComparison.Ordinal)))
        {
            yield return $"{name}: the route is not listed with its vehicle";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        tabs.SelectedItem = "Vehicles";
        Settle(window);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.Contains("RJ14 PA 1234", StringComparison.Ordinal)));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name} (Vehicles): {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-vehicles.png"));
        window.Close();
    }

    // A route and a stop are added with one press each, and a stop that students use is refused with their number.
    private static IEnumerable<string> Changes(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);

        Named<TextBox>(page, "RouteName").Text = "East";
        ShellCheck.Click(Named<Button>(page, "AddRoute"));
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("East  ·  no vehicle yet", StringComparison.Ordinal)));
        Settle(window);

        if (store.Routes().Value.Count(one => one.Name == "East") != 1 || Named<TextBox>(page, "RouteName").Text.Length != 0)
        {
            yield return "Transport: a route was not added once, or its box was not emptied";
        }

        // The first route has a stop with students: show it, and try to switch it off.
        var show = GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Show stops"));
        ShellCheck.Click(show);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("Stops of ", StringComparison.Ordinal)));
        Settle(window);
        var stops = Named<StackPanel>(page, "Stops");
        var toggle = GalleryCheck.Elements(stops).OfType<Button>().First(one => Equals(one.Content, "Make inactive"));
        ShellCheck.Click(toggle);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.Contains("2 students use this stop", StringComparison.Ordinal)));

        if (!store.Stops(1).Value[0].Active)
        {
            yield return "Transport: a stop that students use was switched off";
        }

        // A new stop with a fee of whole rupees.
        Named<TextBox>(page, "StopName").Text = "Mansarovar";
        Named<TextBox>(page, "StopOrder").Text = "2";
        Named<TextBox>(page, "StopPickup").Text = "7:40";
        Named<MoneyBox>(page, "StopFee").Text = "1,200";
        ShellCheck.Click(Named<Button>(page, "AddStop"));
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.Contains("Mansarovar", StringComparison.Ordinal)));
        Settle(window);

        if (store.Stops(1).Value.FirstOrDefault(one => one.Name == "Mansarovar") is not { Fee.Paise: 120000, Pickup: "07:40" })
        {
            yield return "Transport: the new stop was not saved with its fee and time";
        }

        // Half a rupee is refused and nothing is added.
        Named<TextBox>(page, "StopName").Text = "Half";
        Named<MoneyBox>(page, "StopFee").Text = "10.50";
        ShellCheck.Click(Named<Button>(page, "AddStop"));
        Settle(window);

        if (store.Stops(1).Value.Any(one => one.Name == "Half"))
        {
            yield return "Transport: a fee with paise was saved";
        }

        // A fee left empty is asked for, not saved as "no fee" (BUG-577).
        Named<TextBox>(page, "StopName").Text = "NoFee";
        Named<MoneyBox>(page, "StopFee").Text = "";
        ShellCheck.Click(Named<Button>(page, "AddStop"));
        Settle(window);

        if (store.Stops(1).Value.Any(one => one.Name == "NoFee") || !SettingsCheck.Words(page).Any(one => one.StartsWith("Enter the monthly fee", StringComparison.Ordinal)))
        {
            yield return "Transport: a stop with an empty fee was saved, or the fee was not asked for";
        }

        // Typed work would make the window ask "Leave without saving?" when it closes.
        Named<TextBox>(page, "StopName").Text = "";
        Named<MoneyBox>(page, "StopFee").Text = "";

        // A vehicle added on the Vehicles tab can be chosen on the Routes tab at once (BUG-575).
        var tabs = Named<SegmentedChoice>(page, "TransportTabs");
        tabs.SelectedItem = "Vehicles";
        Settle(window);
        Named<TextBox>(page, "VehicleRegistration").Text = "GJ01 AB 0001";
        Named<TextBox>(page, "VehicleSeats").Text = "30";
        ShellCheck.Click(Named<Button>(page, "AddVehicle"));
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("GJ01 AB 0001", StringComparison.Ordinal)));
        tabs.SelectedItem = "Routes and stops";
        SettingsCheck.Until(
            () => GalleryCheck.Elements(page).OfType<ComboBox>().FirstOrDefault(one => one.Name == "RouteVehicle") is { } box
                && box.Items.Cast<object>().Any(one => one.ToString()!.StartsWith("GJ01 AB 0001", StringComparison.Ordinal)));
        Settle(window);

        if (!Named<ComboBox>(page, "RouteVehicle").Items.Cast<object>().Any(one => one.ToString()!.StartsWith("GJ01 AB 0001", StringComparison.Ordinal)))
        {
            yield return "Transport: a vehicle added on the Vehicles tab is not in the Vehicle list of the Routes tab";
        }

        window.Close();
    }

    // The accountant and the receptionist see the lists and no boxes or buttons to change them.
    private static IEnumerable<string> ViewOnly(ThemeService themes)
    {
        foreach (var role in new[] { Role.Accountant, Role.Receptionist })
        {
            var (window, page, _) = Open(themes, new Store(), role, false);

            if (GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name is "AddRoute" or "AddStop" or "AddVehicle" || Equals(one.Content, "Make inactive")))
            {
                yield return $"{role}: the transport page offers to change something";
            }

            if (!SettingsCheck.Words(page).Any(one => one.StartsWith("North", StringComparison.Ordinal)))
            {
                yield return $"{role}: the routes are not shown";
            }

            Named<SegmentedChoice>(page, "TransportTabs").SelectedItem = "Students";
            Settle(window);
            SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("2 of 40 seats", StringComparison.Ordinal)));

            if (GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name is "GiveBusStop" or "StopTheBus" or "FindBusStudent"))
            {
                yield return $"{role}: the Students tab offers to give a stop";
            }

            window.Close();
        }
    }

    // The Students tab: seats, the students of a stop, a stop given with the warning when the vehicle is full, the old bus fee.
    private static IEnumerable<string> StudentsFlow(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        Named<SegmentedChoice>(page, "TransportTabs").SelectedItem = "Students";
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("2 of 40 seats", StringComparison.Ordinal)));
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (!words.Any(one => one.StartsWith("Asha Rao  ·  1001", StringComparison.Ordinal)) || !words.Contains("Charged twice?"))
        {
            yield return "Transport students: a student of the stop, or the students who pay an old bus fee, are not shown";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"Transport students: {problem}";
        }

        Named<TextBox>(page, "BusAdmissionNo").Text = "1001";
        ShellCheck.Click(Named<Button>(page, "FindBusStudent"));
        SettingsCheck.Until(() => Named<Button>(page, "GiveBusStop").IsEnabled);
        Named<ComboBox>(page, "BusStopChoice").SelectedIndex = 0;

        // A found student with a stop chosen that is not given yet is unsaved work (BUG-577).
        if (!UnsavedWork.In(page))
        {
            yield return "Transport students: a chosen stop that was not given is not counted as unsaved";
        }

        store.Over = true;
        ShellCheck.Click(Named<Button>(page, "GiveBusStop"));
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.Contains("41 students on a vehicle with 40 seats", StringComparison.Ordinal)));

        if (store.Given != (1, 1))
        {
            yield return $"Transport students: the stop was given {store.Given} (student, stop), not once";
        }

        if (UnsavedWork.In(page))
        {
            yield return "Transport students: nothing is unsaved after the stop was given";
        }

        // BUG-633: a stop given from a later day is shown, and the bus can be stopped for it.
        Named<TextBox>(page, "BusAdmissionNo").Text = "1003";
        ShellCheck.Click(Named<Button>(page, "FindBusStudent"));
        SettingsCheck.Until(() => Named<Button>(page, "GiveBusStop").IsEnabled);

        if (!Named<Button>(page, "StopTheBus").IsEnabled || !SettingsCheck.Words(page).Any(one => one.Contains("stop to come", StringComparison.Ordinal)))
        {
            yield return "Transport students: a stop that starts on a later day is not shown, or the bus cannot be stopped for it";
        }

        window.Close();
    }

    // TEST-247: the wheel or the touchpad scrolls the page on every tab, whatever is under the pointer, in a small window.
    private static IEnumerable<string> Wheel(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store(), Role.Principal, false, 1080, 560);
        var tabs = Named<SegmentedChoice>(page, "TransportTabs");

        foreach (var problem in GalleryCheck.OpenListWheelProblems("Open list"))
        {
            yield return problem;
        }

        foreach (var tab in new[] { "Routes and stops", "Vehicles", "Students" })
        {
            tabs.SelectedItem = tab;
            Settle(window);

            foreach (var problem in GalleryCheck.WheelProblems(page, $"Transport {tab}"))
            {
                yield return problem;
            }

            foreach (var problem in GalleryCheck.WheelSpeedProblems(page, $"Transport {tab}"))
            {
                yield return problem;
            }
        }

        window.Close();
    }

    // Issue 253 (DEC-155): every tab at half a screen and in the smallest window.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var (window, page, _) = Open(themes, new Store(), Role.Principal, false, width, height);

            for (var at = 0; at < page.Tabs.Items.Count; at++)
            {
                page.Tabs.SelectedIndex = at;
                Settle(window);

                foreach (var problem in HalfWidthProbe.Problems((ShellWindow)window, page, $"Transport, {page.Tabs.Items[at]}, at {width} wide"))
                {
                    yield return problem;
                }
            }

            window.Close();
        }
    }

    private static (Window Window, TransportPage Page, Store Store) Open(ThemeService themes, Store store, Role role, bool dark, int width = 1366, int height = 720)
    {
        var page = new TransportPage(store, store, new CurrentUser(1, "Test user", role), () => new DateOnly(2026, 12, 5));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Home ? page : null);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Any(one => one.StartsWith("North", StringComparison.Ordinal)));
        Settle(window);
        return (window, page, store);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    /// <summary>One vehicle, one route with a stop that 2 students use.</summary>
    private sealed class Store : ITransportStore, ITransportStudents
    {
        public bool Over { get; set; }

        public (long Student, long Stop) Given { get; private set; }

        private readonly List<Vehicle> _vehicles = [new(1, "RJ14 PA 1234", "Big bus", 40, "Ramesh", "9876500001", true, 1, 1)];
        private readonly List<BusRoute> _routes = [new(1, "North", 1, "RJ14 PA 1234 (Big bus)", true, 1, 2, 1)];
        private readonly List<BusStop> _stops = [new(1, 1, "Gandhi Nagar", 1, "07:15", "14:30", Money.FromRupees(800), true, 2, 1)];

        public Result<IReadOnlyList<Vehicle>> Vehicles() => Result.Success<IReadOnlyList<Vehicle>>([.. _vehicles]);

        public Result<IReadOnlyList<VehicleChoice>> VehicleChoices(long? alsoId) =>
            Result.Success<IReadOnlyList<VehicleChoice>>(
                [.. _vehicles.Select(one => new VehicleChoice(one.Id, one.Name is null ? one.RegistrationNo : $"{one.RegistrationNo} ({one.Name})", one.Active))]);

        public Result<IReadOnlyList<BusRoute>> Routes() => Result.Success<IReadOnlyList<BusRoute>>([.. _routes]);

        public Result<IReadOnlyList<BusStop>> Stops(long routeId) =>
            Result.Success<IReadOnlyList<BusStop>>([.. _stops.Where(one => one.RouteId == routeId).OrderBy(one => one.Order)]);

        public Result<RouteSeats> Students(long routeId)
        {
            var stops = _stops.Where(one => one.RouteId == routeId)
                .Select(stop => new StopWithStudents(stop, [new(1, "Asha Rao", "1001", "Class 1 A", new DateOnly(2026, 4, 1)), new(2, "Ravi Rao", "1002", "Class 2 B", new DateOnly(2026, 4, 1))]))
                .ToList();

            return Result.Success(new RouteSeats(_routes.Single(one => one.Id == routeId), 40, 2, stops));
        }

        public Result<BusAssigned> Assign(long studentId, long stopId, DateOnly from, CurrentUser user)
        {
            Given = (studentId, stopId);
            return Result.Success(new BusAssigned(Over, Over ? 41 : 2, 40));
        }

        public Result StopBus(long studentId, DateOnly lastDay, CurrentUser user) => Result.Success();

        public Result<BusStudent> FindStudent(string admissionNo) =>
            Result.Success(new BusStudent(1, "Asha Rao", admissionNo, "Class 1 A", null, admissionNo == "1003" ? "North, Gandhi Nagar from 2027-01-01" : null));

        public Result<IReadOnlyList<OldBusFeeStudent>> OldBusFee() =>
            Result.Success<IReadOnlyList<OldBusFeeStudent>>([new(1, "Asha Rao", "Class 1 A", "Bus fee")]);

        public Result AddVehicle(VehicleDetails details, CurrentUser user)
        {
            _vehicles.Add(new(_vehicles.Count + 1, details.RegistrationNo, details.Name, details.Seats, details.DriverName, details.DriverPhone, true, 0, 1));
            return Result.Success();
        }

        public Result ChangeVehicle(long id, long version, VehicleDetails details, CurrentUser user) => Result.Success();

        public Result SetVehicleActive(long id, long version, bool active, CurrentUser user) => Result.Success();

        public Result AddRoute(string name, long? vehicleId, CurrentUser user)
        {
            _routes.Add(new(_routes.Count + 1, name, null, null, true, 0, 0, 1));
            return Result.Success();
        }

        public Result ChangeRoute(long id, long version, string name, long? vehicleId, CurrentUser user) => Result.Success();

        public Result SetRouteActive(long id, long version, bool active, CurrentUser user) => Result.Success();

        public Result AddStop(long routeId, StopDetails details, CurrentUser user)
        {
            _stops.Add(new(_stops.Count + 1, routeId, details.Name, details.Order, details.Pickup, details.Drop, details.Fee, true, 0, 1));
            return Result.Success();
        }

        public Result ChangeStop(long id, long version, StopDetails details, CurrentUser user) => Result.Success();

        public Result SetStopActive(long id, long version, bool active, CurrentUser user)
        {
            var stop = _stops.Single(one => one.Id == id);

            if (!active && stop.Students > 0)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, TransportRules.StopHasStudents(stop.Students)));
            }

            _stops[_stops.IndexOf(stop)] = stop with { Active = active };
            return Result.Success();
        }
    }
}
