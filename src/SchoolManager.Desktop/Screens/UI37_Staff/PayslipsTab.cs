using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>
/// The Payslips tab of UI-37 (TASK-076): the payslips of one staff member, the newest month first. A run that is not final shows
/// its pay without a number. Nothing is changed here; runs are made and made final in Payroll.
/// </summary>
public sealed class PayslipsTab : UserControl
{
    public const string NoPayslips = "There is no payslip for this person yet.";

    private readonly IPayrollStore _store;
    private readonly CurrentUser _user;
    private readonly PagedRows<object> _rows = new([]);
    private readonly ListTable _table;
    private readonly TextBlock _empty = FormParts.Text(NoPayslips, "Label", 8);
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };

    public PayslipsTab(IPayrollStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        _store = store;
        _user = user;
        Focusable = false;
        _table = SmallTable.Make(
            _rows, 260, ("Month", nameof(PayslipLineRow.Month), 2.2), ("Payslip no.", nameof(PayslipLineRow.Number), 2.4),
            ("Net pay", nameof(PayslipLineRow.Net), 1.8), ("Paid", nameof(PayslipLineRow.Paid), 2.2));
        _table.Name = "PayslipsTable";
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(FormParts.Text("Payslips", "SectionTitle", 8));
        panel.Children.Add(_problem);
        panel.Children.Add(_table);
        panel.Children.Add(_empty);
        Content = panel;
        MayView = RolePermissions.For(user.Role, ReadStaffPayslipsAction.Permission) != Grant.No;
    }

    /// <summary>False for a role that may not see salaries. The tab is then never shown.</summary>
    public bool MayView { get; }

    public ListTable Table => _table;

    public MessageBar Problem => _problem;

    public TextBlock Empty => _empty;

    public async Task ShowAsync(long staffId)
    {
        _problem.Text = string.Empty;
        var read = await new ReadStaffPayslipsAction(_store).RunAsync(_user, staffId);

        if (!read.IsSuccess)
        {
            _rows.Replace([]);
            _problem.Text = read.Error!.Message;
            _empty.Visibility = Visibility.Collapsed;
            return;
        }

        _rows.Replace(read.Value!.Select(row => new PayslipLineRow(row)));
        _empty.Visibility = read.Value.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _table.Visibility = read.Value.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private sealed class PayslipLineRow(StaffPayslipRow row)
    {
        public string Month => PayrollRules.MonthName(row.Year, row.Month);

        public string Number => row.IsFinal ? row.Number : "Not final";

        public string Net => IndianFormat.Rupees(row.Net);

        public string Paid => row.PaidOn is { } on ? $"{IndianFormat.Date(on)}, {PayrollText.Mode(row.PaidMode)}" : row.IsFinal ? "Not yet" : string.Empty;
    }
}

/// <summary>The words of the ways a salary is paid.</summary>
public static class PayrollText
{
    public static string Mode(PaymentMode? mode) => mode switch
    {
        PaymentMode.Cash => "cash",
        PaymentMode.Upi => "UPI",
        PaymentMode.Cheque => "cheque",
        PaymentMode.Bank => "bank",
        _ => string.Empty,
    };
}
