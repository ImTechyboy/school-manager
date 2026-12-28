using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI36_Transport;

/// <summary>What the two tabs share: the messages, the small parts, and saving one row at a time.</summary>
public abstract class TransportView : UserControl
{
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _refused = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8), KeepsInView = true };
    private bool _loaded;

    protected TransportView(ITransportStore store, CurrentUser user, bool may, ITransportStudents? students = null)
    {
        Store = store;
        Students = students;
        User = user;
        May = may;
        Page.Children.Add(_done);
        Page.Children.Add(_refused);
        Content = Page;
        Loaded += async (_, _) =>
        {
            if (!_loaded)
            {
                _loaded = true;
                await ReadAsync();
            }
        };
    }

    public abstract bool HasUnsavedWork { get; }

    /// <summary>Reads the lists again when the tab is opened, so that what was changed on another tab shows. What is typed stays.</summary>
    public async Task RefreshAsync()
    {
        if (_loaded)
        {
            await ReadAsync();
        }
    }

    protected ITransportStore Store { get; }

    protected ITransportStudents? Students { get; }

    protected CurrentUser User { get; }

    /// <summary>Only the principal and an admin add and change. The others look.</summary>
    protected bool May { get; }

    protected StackPanel Page { get; } = new();

    public abstract void FocusStart();

    protected abstract Task ReadAsync();

    protected void Clear()
    {
        _done.Text = string.Empty;
        _refused.Text = string.Empty;
    }

    protected void Say(string text)
    {
        _refused.Text = string.Empty;
        _done.Text = text;
    }

    protected void Refuse(string text)
    {
        _done.Text = string.Empty;
        _refused.Text = text;
    }

    protected static TextBlock Words(string text, string style = "Body", double below = 8) => FormParts.Text(text, style, below);

    protected static FieldLabel Field(string label, FrameworkElement input, double width = 200, bool optional = false) =>
        new() { Label = label, Content = input, Width = width, IsOptional = optional, Margin = new Thickness(0, 0, 12, 8) };

    protected static Button Second(string text, string? name = null)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 12, 8) }.With("SecondButton");

        if (name is not null)
        {
            button.Name = name;
        }

        return button;
    }

    protected static WrapPanel Wrap(params UIElement[] parts)
    {
        var row = new WrapPanel();

        foreach (var part in parts)
        {
            row.Children.Add(part);
        }

        return row;
    }

    protected static TextBox Box(string name, int longest)
    {
        var box = FormParts.Box(longest: longest);
        box.Name = name;
        return box;
    }

    protected static string Rupees(Money fee) => fee == Money.Zero ? "no fee" : $"{IndianFormat.Rupees(fee)} a month";
}

/// <summary>The Vehicles tab: registration number, name, seats, and the driver.</summary>
public sealed class VehiclesView : TransportView
{
    private readonly TextBox _registration = Box("VehicleRegistration", 20);
    private readonly TextBox _name = Box("VehicleName", TransportRules.LongestName);
    private readonly TextBox _seats = Box("VehicleSeats", 3);
    private readonly TextBox _driver = Box("VehicleDriver", TransportRules.LongestName);
    private readonly TextBox _phone = Box("VehicleDriverPhone", 20);
    private readonly Button _add = Second("Add vehicle", "AddVehicle");
    private readonly Button _cancel = Second("Cancel", "CancelVehicle");
    private readonly WrapPanel _boxes;
    private readonly StackPanel _list = new() { Name = "Vehicles" };
    private Vehicle? _editing;

    public VehiclesView(ITransportStore store, CurrentUser user, bool may)
        : base(store, user, may)
    {
        Page.Children.Add(Words("The school's buses and vans, with the driver. A vehicle is never deleted: make it inactive when it is not used any more.", "Label"));
        _boxes = Wrap(
            Field("Registration number", _registration, 180), Field("Name", _name, 180, optional: true), Field("Seats", _seats, 90),
            Field("Driver", _driver, 180, optional: true), Field("Driver's phone", _phone, 160, optional: true), _add, _cancel);
        _add.VerticalAlignment = VerticalAlignment.Bottom;
        _cancel.VerticalAlignment = VerticalAlignment.Bottom;
        _cancel.Visibility = Visibility.Collapsed;
        _add.Click += async (_, _) => await SaveAsync();
        _cancel.Click += (_, _) =>
        {
            Clear();
            Edit(null);
            _registration.Focus();
        };

        if (may)
        {
            Page.Children.Add(_boxes);
        }

        Page.Children.Add(_list);
    }

    public override bool HasUnsavedWork =>
        _editing is not null || new[] { _registration, _name, _seats, _driver, _phone }.Any(box => box.Text.Length > 0);

    public override void FocusStart() => (May ? _registration : (FrameworkElement)this).Focus();

    protected override async Task ReadAsync() => await ListAsync();

    private async Task ListAsync()
    {
        var read = await new ReadVehiclesAction(Store).RunAsync(User);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        _list.Children.Clear();

        if (read.Value.Count == 0)
        {
            _list.Children.Add(Words("No vehicles yet."));
        }

        foreach (var vehicle in read.Value)
        {
            var driver = vehicle.DriverName is null ? string.Empty : $"  ·  driver {vehicle.DriverName}{(vehicle.DriverPhone is null ? string.Empty : " " + vehicle.DriverPhone)}";
            var routes = vehicle.Routes == 0 ? "no route" : vehicle.Routes == 1 ? "1 route" : $"{vehicle.Routes.ToString(CultureInfo.InvariantCulture)} routes";
            var line = Words(
                $"{vehicle.RegistrationNo}{(vehicle.Name is null ? string.Empty : $" ({vehicle.Name})")}  ·  {vehicle.Seats.ToString(CultureInfo.InvariantCulture)} seats{driver}  ·  {routes}{(vehicle.Active ? string.Empty : "  ·  not in use")}");
            line.Margin = new Thickness(0, 0, 12, 8);
            line.VerticalAlignment = VerticalAlignment.Center;
            var row = Wrap(line);

            if (May)
            {
                var edit = Second("Edit");
                edit.Click += (_, _) =>
                {
                    Clear();
                    Edit(vehicle);
                };
                var toggle = Second(vehicle.Active ? "Make inactive" : "Make active");
                toggle.Click += async (_, _) => await SetActiveAsync(vehicle);
                row.Children.Add(edit);
                row.Children.Add(toggle);
            }

            _list.Children.Add(row);
        }
    }

    private VehicleDetails Typed() => new(
        _registration.Text, _name.Text, int.TryParse(_seats.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seats) ? seats : 0, _driver.Text, _phone.Text);

    private async Task SaveAsync()
    {
        Clear();
        var had = KeyboardPlace.IsOn(_add);
        _boxes.IsEnabled = false;
        _list.IsEnabled = false;

        try
        {
            var editing = _editing;
            var saved = editing is null
                ? await new AddVehicleAction(Store).RunAsync(User, Typed())
                : await new ChangeVehicleAction(Store).RunAsync(User, editing.Id, editing.Version, Typed());

            if (!saved.IsSuccess)
            {
                Refuse(saved.Error!.Message);
                return;
            }

            Edit(null);
            await ListAsync();
            Say(editing is null ? "The vehicle was added." : "The vehicle was changed.");
        }
        finally
        {
            _boxes.IsEnabled = true;
            _list.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_add, _registration);
            }
        }
    }

    private void Edit(Vehicle? vehicle)
    {
        _editing = vehicle;
        _registration.Text = vehicle?.RegistrationNo ?? string.Empty;
        _name.Text = vehicle?.Name ?? string.Empty;
        _seats.Text = vehicle is null ? string.Empty : vehicle.Seats.ToString(CultureInfo.InvariantCulture);
        _driver.Text = vehicle?.DriverName ?? string.Empty;
        _phone.Text = vehicle?.DriverPhone ?? string.Empty;
        _add.Content = vehicle is null ? "Add vehicle" : "Save vehicle";
        _cancel.Visibility = vehicle is null ? Visibility.Collapsed : Visibility.Visible;

        if (vehicle is not null)
        {
            _registration.Focus();
        }
    }

    private async Task SetActiveAsync(Vehicle vehicle)
    {
        Clear();
        _list.IsEnabled = false;
        var done = await new SetVehicleActiveAction(Store).RunAsync(User, vehicle.Id, vehicle.Version, !vehicle.Active);
        await ListAsync();
        _list.IsEnabled = true;

        if (done.IsSuccess)
        {
            if (_editing?.Id == vehicle.Id)
            {
                Edit(null);
            }

            Say(vehicle.Active ? "The vehicle is not in use any more." : "The vehicle is in use again.");
        }
        else
        {
            Refuse(done.Error!.Message);
        }

        FocusStart();
    }
}

/// <summary>The Routes and stops tab: the routes with their vehicle, and under the chosen route its stops with the monthly fee.</summary>
public sealed class RoutesView : TransportView
{
    private readonly TextBox _routeName = Box("RouteName", TransportRules.LongestName);
    private readonly ComboBox _vehicle = FormParts.List([]);
    private readonly Button _addRoute = Second("Add route", "AddRoute");
    private readonly Button _cancelRoute = Second("Cancel", "CancelRoute");
    private readonly WrapPanel _routeBoxes;
    private readonly StackPanel _routeList = new() { Name = "Routes" };
    private readonly TextBlock _stopsTitle = Words("Choose a route to see its stops.", "SectionTitle");
    private readonly TextBox _stopName = Box("StopName", TransportRules.LongestName);
    private readonly TextBox _order = Box("StopOrder", 3);
    private readonly TextBox _pickup = Box("StopPickup", 5);
    private readonly TextBox _drop = Box("StopDrop", 5);
    private readonly MoneyBox _fee = new MoneyBox { Name = "StopFee", MaxLength = 12 }.With("InputBox");
    private readonly Button _addStop = Second("Add stop", "AddStop");
    private readonly Button _cancelStop = Second("Cancel", "CancelStop");
    private readonly WrapPanel _stopBoxes;
    private readonly StackPanel _stopList = new() { Name = "Stops" };
    private IReadOnlyList<VehicleChoice> _choices = [];
    private BusRoute? _editingRoute;
    private BusRoute? _route;
    private BusStop? _editingStop;
    private int _stops;

    public RoutesView(ITransportStore store, CurrentUser user, bool may)
        : base(store, user, may)
    {
        _vehicle.Name = "RouteVehicle";
        Page.Children.Add(Words("Each route has a vehicle and stops. A stop has the monthly bus fee in whole rupees; 0 is allowed. A changed fee counts from the next month that is not billed yet.", "Label"));
        _routeBoxes = Wrap(Field("Route name", _routeName, 220), Field("Vehicle", _vehicle, 240, optional: true), _addRoute, _cancelRoute);
        _addRoute.VerticalAlignment = VerticalAlignment.Bottom;
        _cancelRoute.VerticalAlignment = VerticalAlignment.Bottom;
        _cancelRoute.Visibility = Visibility.Collapsed;
        _addRoute.Click += async (_, _) => await SaveRouteAsync();
        _cancelRoute.Click += (_, _) =>
        {
            Clear();
            EditRoute(null);
            _routeName.Focus();
        };
        _stopBoxes = Wrap(
            Field("Stop name", _stopName, 200), Field("Place on the route", _order, 110), Field("Pick-up time", _pickup, 110, optional: true),
            Field("Drop time", _drop, 110, optional: true), Field("Monthly fee (₹)", _fee, 130), _addStop, _cancelStop);
        _addStop.VerticalAlignment = VerticalAlignment.Bottom;
        _cancelStop.VerticalAlignment = VerticalAlignment.Bottom;
        _cancelStop.Visibility = Visibility.Collapsed;
        _addStop.Click += async (_, _) => await SaveStopAsync();
        _cancelStop.Click += (_, _) =>
        {
            Clear();
            EditStop(null);
            _stopName.Focus();
        };

        if (may)
        {
            Page.Children.Add(_routeBoxes);
        }

        Page.Children.Add(_routeList);
        Page.Children.Add(_stopsTitle);

        if (may)
        {
            _stopBoxes.Visibility = Visibility.Collapsed;
            Page.Children.Add(_stopBoxes);
        }

        Page.Children.Add(_stopList);
    }

    public override bool HasUnsavedWork =>
        _editingRoute is not null || _editingStop is not null
        || new[] { _routeName, _stopName, _order, _pickup, _drop, _fee }.Any(box => box.Text.Length > 0);

    public override void FocusStart() => (May ? _routeName : (FrameworkElement)this).Focus();

    protected override async Task ReadAsync()
    {
        await ListRoutesAsync();
    }

    private async Task ListRoutesAsync()
    {
        var read = await new ReadRoutesAction(Store).RunAsync(User);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        if (May)
        {
            // The vehicle that is chosen in the box stays chosen, though a new vehicle may have been added on the other tab.
            var keep = _vehicle.SelectedIndex < 0 ? _editingRoute?.VehicleId : ChosenVehicle();
            var choices = await new ReadVehicleChoicesAction(Store).RunAsync(User, keep);
            _choices = choices.IsSuccess ? choices.Value : [];
            FillVehicles(keep);
        }

        _routeList.Children.Clear();

        if (read.Value.Count == 0)
        {
            _routeList.Children.Add(Words("No routes yet."));
        }

        foreach (var route in read.Value)
        {
            var students = route.Students == 0 ? string.Empty : $"  ·  {TransportRules.Students(route.Students)}";
            var line = Words(
                $"{route.Name}  ·  {route.VehicleText ?? "no vehicle yet"}  ·  {(route.Stops == 1 ? "1 stop" : $"{route.Stops.ToString(CultureInfo.InvariantCulture)} stops")}{students}{(route.Active ? string.Empty : "  ·  not in use")}");
            line.Margin = new Thickness(0, 0, 12, 8);
            line.VerticalAlignment = VerticalAlignment.Center;
            var row = Wrap(line);
            var show = Second(_route?.Id == route.Id ? "Showing stops" : "Show stops");
            show.Click += async (_, _) => await ShowStopsAsync(route);
            row.Children.Add(show);

            if (May)
            {
                var edit = Second("Edit");
                edit.Click += (_, _) =>
                {
                    Clear();
                    EditRoute(route);
                };
                var toggle = Second(route.Active ? "Make inactive" : "Make active");
                toggle.Click += async (_, _) => await SetRouteActiveAsync(route);
                row.Children.Add(edit);
                row.Children.Add(toggle);
            }

            _routeList.Children.Add(row);

            if (_route?.Id == route.Id)
            {
                _route = route;
            }
        }
    }

    private void FillVehicles(long? alsoId)
    {
        var shown = new List<object> { "No vehicle yet" };
        shown.AddRange(_choices.Select(choice => (object)(choice.Active ? choice.Text : $"{choice.Text} (not in use)")));
        _vehicle.ItemsSource = shown;
        var at = alsoId is null ? -1 : _choices.ToList().FindIndex(choice => choice.Id == alsoId);
        _vehicle.SelectedIndex = at + 1;
    }

    private long? ChosenVehicle() => _vehicle.SelectedIndex > 0 ? _choices[_vehicle.SelectedIndex - 1].Id : null;

    private async Task SaveRouteAsync()
    {
        Clear();
        var had = KeyboardPlace.IsOn(_addRoute);
        _routeBoxes.IsEnabled = false;
        _routeList.IsEnabled = false;

        try
        {
            var editing = _editingRoute;
            var saved = editing is null
                ? await new AddRouteAction(Store).RunAsync(User, _routeName.Text, ChosenVehicle())
                : await new ChangeRouteAction(Store).RunAsync(User, editing.Id, editing.Version, _routeName.Text, ChosenVehicle());

            if (!saved.IsSuccess)
            {
                Refuse(saved.Error!.Message);
                return;
            }

            EditRoute(null);
            await ListRoutesAsync();
            Say(editing is null ? "The route was added." : "The route was changed.");
        }
        finally
        {
            _routeBoxes.IsEnabled = true;
            _routeList.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_addRoute, _routeName);
            }
        }
    }

    private void EditRoute(BusRoute? route)
    {
        _editingRoute = route;
        _routeName.Text = route?.Name ?? string.Empty;
        FillVehicles(route?.VehicleId);
        _addRoute.Content = route is null ? "Add route" : "Save route";
        _cancelRoute.Visibility = route is null ? Visibility.Collapsed : Visibility.Visible;

        if (route is not null)
        {
            _routeName.Focus();
        }
    }

    private async Task SetRouteActiveAsync(BusRoute route)
    {
        Clear();
        _routeList.IsEnabled = false;
        var done = await new SetRouteActiveAction(Store).RunAsync(User, route.Id, route.Version, !route.Active);
        await ListRoutesAsync();
        _routeList.IsEnabled = true;

        if (done.IsSuccess)
        {
            if (_editingRoute?.Id == route.Id)
            {
                EditRoute(null);
            }

            Say(route.Active ? "The route is not in use any more." : "The route is in use again.");
        }
        else
        {
            Refuse(done.Error!.Message);
        }

        _routeName.Focus();
    }

    private async Task ShowStopsAsync(BusRoute route)
    {
        Clear();
        _route = route;
        EditStop(null);
        await ListStopsAsync();
        await ListRoutesAsync();

        if (May)
        {
            _stopName.Focus();
        }
    }

    private async Task ListStopsAsync()
    {
        if (_route is not { } route)
        {
            return;
        }

        var read = await new ReadStopsAction(Store).RunAsync(User, route.Id);

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        _stopsTitle.Text = $"Stops of {route.Name}";
        _stopBoxes.Visibility = May ? Visibility.Visible : Visibility.Collapsed;
        _stops = read.Value.Count;
        _stopList.Children.Clear();

        if (read.Value.Count == 0)
        {
            _stopList.Children.Add(Words("This route has no stops yet."));
        }

        foreach (var stop in read.Value)
        {
            var times = stop.Pickup is null && stop.Drop is null
                ? string.Empty
                : $"  ·  {(stop.Pickup is null ? string.Empty : "pick-up " + stop.Pickup)}{(stop.Pickup is not null && stop.Drop is not null ? ", " : string.Empty)}{(stop.Drop is null ? string.Empty : "drop " + stop.Drop)}";
            var students = stop.Students == 0 ? string.Empty : $"  ·  {TransportRules.Students(stop.Students)}";
            var line = Words(
                $"{stop.Order.ToString(CultureInfo.InvariantCulture)}. {stop.Name}{times}  ·  {Rupees(stop.Fee)}{students}{(stop.Active ? string.Empty : "  ·  not in use")}");
            line.Margin = new Thickness(0, 0, 12, 8);
            line.VerticalAlignment = VerticalAlignment.Center;
            var row = Wrap(line);

            if (May)
            {
                var edit = Second("Edit");
                edit.Click += (_, _) =>
                {
                    Clear();
                    EditStop(stop);
                };
                var toggle = Second(stop.Active ? "Make inactive" : "Make active");
                toggle.Click += async (_, _) => await SetStopActiveAsync(stop);
                row.Children.Add(edit);
                row.Children.Add(toggle);
            }

            _stopList.Children.Add(row);
        }
    }

    private StopDetails TypedStop()
    {
        var order = int.TryParse(_order.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : _order.Text.Trim().Length == 0 ? _stops + 1 : 0;

        return new(_stopName.Text, order, _pickup.Text, _drop.Text, _fee.Amount ?? Money.Zero);
    }

    private async Task SaveStopAsync()
    {
        Clear();

        if (_route is not { } route)
        {
            Refuse(TransportRules.NoRoute);
            return;
        }

        if (_fee.Text.Trim().Length == 0)
        {
            Refuse(TransportRules.NoFee);
            return;
        }

        if (!_fee.Check())
        {
            Refuse(_fee.InputError);
            return;
        }

        var had = KeyboardPlace.IsOn(_addStop);
        _stopBoxes.IsEnabled = false;
        _stopList.IsEnabled = false;

        try
        {
            var editing = _editingStop;
            var saved = editing is null
                ? await new AddStopAction(Store).RunAsync(User, route.Id, TypedStop())
                : await new ChangeStopAction(Store).RunAsync(User, editing.Id, editing.Version, TypedStop());

            if (!saved.IsSuccess)
            {
                Refuse(saved.Error!.Message);
                return;
            }

            EditStop(null);
            await ListStopsAsync();
            await ListRoutesAsync();
            Say(editing is null ? "The stop was added." : "The stop was changed. The new fee counts from the next month that is not billed yet.");
        }
        finally
        {
            _stopBoxes.IsEnabled = true;
            _stopList.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_addStop, _stopName);
            }
        }
    }

    private void EditStop(BusStop? stop)
    {
        _editingStop = stop;
        _stopName.Text = stop?.Name ?? string.Empty;
        _order.Text = stop is null ? string.Empty : stop.Order.ToString(CultureInfo.InvariantCulture);
        _pickup.Text = stop?.Pickup ?? string.Empty;
        _drop.Text = stop?.Drop ?? string.Empty;
        _fee.Amount = stop is null ? null : stop.Fee;
        _fee.Text = stop is null ? string.Empty : stop.Fee == Money.Zero ? "0" : IndianFormat.Rupees(stop.Fee);
        _addStop.Content = stop is null ? "Add stop" : "Save stop";
        _cancelStop.Visibility = stop is null ? Visibility.Collapsed : Visibility.Visible;

        if (stop is not null)
        {
            _stopName.Focus();
        }
    }

    private async Task SetStopActiveAsync(BusStop stop)
    {
        Clear();
        _stopList.IsEnabled = false;
        var done = await new SetStopActiveAction(Store).RunAsync(User, stop.Id, stop.Version, !stop.Active);
        await ListStopsAsync();
        await ListRoutesAsync();
        _stopList.IsEnabled = true;

        if (done.IsSuccess)
        {
            if (_editingStop?.Id == stop.Id)
            {
                EditStop(null);
            }

            Say(stop.Active ? "The stop is not in use any more." : "The stop is in use again.");
        }
        else
        {
            // The students are named by number: move them first (RULE-38).
            Refuse(done.Error!.Message);
        }

        _stopName.Focus();
    }
}
