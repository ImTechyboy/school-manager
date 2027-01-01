using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI39_Payroll;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>
/// The page "Staff &amp; Payroll" of the menu: the staff (UI-37), and for those who may see salaries also Payroll (UI-39), which is
/// chosen in the line of the title. The staff page keeps its own button and its own unsaved work.
/// </summary>
public sealed class StaffPayrollPage : UserControl, IPageFooter, IPageTitle, IUnsavedWork, IFitsNarrow
{
    private readonly StaffPage _staff;
    private readonly PayrollPage? _payroll;
    private readonly SegmentedChoice _choice = new() { Name = "StaffPayrollChoice", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left };

    public StaffPayrollPage(StaffPage staff, PayrollPage? payroll, Action<DateOnly>? openAttendance = null)
    {
        ArgumentNullException.ThrowIfNull(staff);
        _staff = staff;
        _payroll = payroll;
        Focusable = false;
        var all = new Grid();
        all.Children.Add(staff);

        if (payroll is not null)
        {
            payroll.Visibility = Visibility.Collapsed;
            all.Children.Add(payroll);
            _choice.Items.Add("Staff");
            _choice.Items.Add("Payroll");
            _choice.SelectedIndex = 0;
            _choice.SelectionChanged += (_, _) => Show();
            payroll.AttendanceRequested += (_, day) => openAttendance?.Invoke(day);
        }

        Content = all;
        staff.MainButtonChanged += (_, _) =>
        {
            if (!OnPayroll)
            {
                MainButtonChanged?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? MainButtonChanged;

    public StaffPage Staff => _staff;

    public PayrollPage? Payroll => _payroll;

    public SegmentedChoice Choice => _choice;

    public bool OnPayroll => _payroll is not null && _choice.SelectedIndex == 1;

    public Button? MainButton => OnPayroll ? null : _staff.MainButton;

    public Button? NewButton => OnPayroll ? null : _staff.NewButton;

    public FrameworkElement TitlePart => _choice;

    /// <summary>The staff page and Payroll fit a window down to 540 (Issue 253). The window asks again when the choice changes.</summary>
    public bool FitsNarrow => OnPayroll ? _payroll!.FitsNarrow : _staff.FitsNarrow;

    public bool HasUnsavedWork => _staff.HasUnsavedWork || _payroll is { HasUnsavedWork: true };

    private void Show()
    {
        _staff.Visibility = OnPayroll ? Visibility.Collapsed : Visibility.Visible;
        _payroll!.Visibility = OnPayroll ? Visibility.Visible : Visibility.Collapsed;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
