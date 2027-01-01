using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI36_Transport;

/// <summary>
/// UI-36 Transport (TASK-071, stage 3): the Routes and stops tab, the Vehicles tab and (TASK-072) the Students tab. The principal and an admin add and
/// change them, the accountant and the receptionist only look.
/// Nothing is deleted: a stop, a route or a vehicle that is not used any more is made inactive, and one that students use is refused.
/// </summary>
public sealed class TransportPage : UserControl, IUnsavedWork, IFitsNarrow
{
    private const string RoutesTab = "Routes and stops";
    private const string VehiclesTab = "Vehicles";
    private const string StudentsTab = "Students";

    private readonly SegmentedChoice _tabs = new() { Name = "TransportTabs" };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly RoutesView _routes;
    private readonly VehiclesView _vehicles;
    private readonly StudentsView? _students;

    public TransportPage(ITransportStore store, ITransportStudents students, CurrentUser user, Func<DateOnly> today)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(students);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(today);
        Focusable = false;
        var may = RolePermissions.For(user.Role, TransportRules.Add) != Grant.No;
        _routes = new RoutesView(store, user, may);
        _vehicles = new VehiclesView(store, user, may);
        _students = new StudentsView(store, students, user, may, today);
        var page = new DockPanel();
        DockPanel.SetDock(_tabs, Dock.Top);
        page.Children.Add(_tabs);
        page.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = page;
        _tabs.WrapAsTabs();
        _tabs.ItemsSource = new[] { RoutesTab, VehiclesTab, StudentsTab };
        _tabs.SelectionChanged += (_, _) => Show();
        _tabs.SelectedItem = RoutesTab;
        Loaded += (_, _) => FocusStart();
    }

    /// <summary>The text of the tab that is open, for the checks.</summary>
    public string Tab => (string)_tabs.SelectedItem;

    /// <summary>The tabs fit a window down to 540 (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => true;

    /// <summary>The tabs, for a check.</summary>
    public SegmentedChoice Tabs => _tabs;

    bool IUnsavedWork.HasUnsavedWork => _routes.HasUnsavedWork || _vehicles.HasUnsavedWork || _students?.HasUnsavedWork == true;

    /// <summary>The keyboard goes to the first box of the open tab (DEC-48).</summary>
    public void FocusStart()
    {
        if (Tab == RoutesTab)
        {
            _routes.FocusStart();
        }
        else if (Tab == VehiclesTab)
        {
            _vehicles.FocusStart();
        }
        else
        {
            _students?.FocusStart();
        }
    }

    private void Show()
    {
        TransportView? shown = Tab == RoutesTab ? _routes : Tab == VehiclesTab ? _vehicles : _students;
        _body.Content = shown;
        _ = shown?.RefreshAsync();
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, FocusStart);
    }
}
