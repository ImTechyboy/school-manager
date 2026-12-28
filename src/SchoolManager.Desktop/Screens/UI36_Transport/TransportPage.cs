using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI36_Transport;

/// <summary>
/// UI-36 Transport (TASK-071, stage 3): the Routes and stops tab and the Vehicles tab. The principal and an admin add and
/// change them, the accountant and the receptionist only look. The Students tab comes with TASK-072.
/// Nothing is deleted: a stop, a route or a vehicle that is not used any more is made inactive, and one that students use is refused.
/// </summary>
public sealed class TransportPage : UserControl, IUnsavedWork
{
    private const string RoutesTab = "Routes and stops";
    private const string VehiclesTab = "Vehicles";

    private readonly SegmentedChoice _tabs = new() { Name = "TransportTabs" };
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly RoutesView _routes;
    private readonly VehiclesView _vehicles;

    public TransportPage(ITransportStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        Focusable = false;
        var may = RolePermissions.For(user.Role, TransportRules.Add) != Grant.No;
        _routes = new RoutesView(store, user, may);
        _vehicles = new VehiclesView(store, user, may);
        var page = new DockPanel();
        DockPanel.SetDock(_tabs, Dock.Top);
        page.Children.Add(_tabs);
        page.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = page;
        _tabs.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _tabs.ItemsSource = new[] { RoutesTab, VehiclesTab };
        _tabs.SelectionChanged += (_, _) => Show();
        _tabs.SelectedItem = RoutesTab;
        Loaded += (_, _) => FocusStart();
    }

    /// <summary>The text of the tab that is open, for the checks.</summary>
    public string Tab => (string)_tabs.SelectedItem;

    bool IUnsavedWork.HasUnsavedWork => _routes.HasUnsavedWork || _vehicles.HasUnsavedWork;

    /// <summary>The keyboard goes to the first box of the open tab (DEC-48).</summary>
    public void FocusStart()
    {
        if (Tab == RoutesTab)
        {
            _routes.FocusStart();
        }
        else
        {
            _vehicles.FocusStart();
        }
    }

    private void Show()
    {
        TransportView shown = Tab == RoutesTab ? _routes : _vehicles;
        _body.Content = shown;
        _ = shown.RefreshAsync();
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, FocusStart);
    }
}
