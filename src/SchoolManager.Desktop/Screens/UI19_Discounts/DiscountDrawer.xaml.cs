using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI43_Users;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI19_Discounts;

/// <summary>
/// UI-19: the drawer that gives one student a discount. The Fees tab of the student (TASK-040) lays it
/// over its list and calls <see cref="OpenAsync"/>. The rules are in <see cref="AddDiscountAction"/>.
/// </summary>
public partial class DiscountDrawer : UserControl, IUnsavedWork
{
    public const string NothingToPay = "This student has no unpaid fees to give a discount on.";

    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(250);

    private readonly IDiscountStore _store;
    private readonly CurrentUser _user;
    private readonly IClock _clock;
    private readonly DispatcherTimer _pause = new() { Interval = TypingPause };
    private long _studentId;
    private string _asOpened = string.Empty;
    private Window? _window;
    private int _preview;
    private bool _filling;
    private bool _busy;

    public DiscountDrawer(IDiscountStore store, PrincipalApproval approval, CurrentUser user, IClock clock)
    {
        _store = store;
        _user = user;
        _clock = clock;
        AskPrincipal = () => ApprovalBox.Ask(Window.GetWindow(this), approval);
        InitializeComponent();
        Unit.Items.Add("Percentage");
        Unit.Items.Add("Rupees");
        Unit.SelectedIndex = 0;

        Save.Click += async (_, _) => await SaveAsync();
        TypeBox.SelectionChanged += (_, _) => ShowMonths();
        Unit.SelectionChanged += (_, _) => ShowUnit();
        FromBox.SelectionChanged += (_, _) => Typed();
        ToBox.SelectionChanged += (_, _) => Typed();
        PercentBox.TextChanged += (_, _) => Typed();
        AmountBox.TextChanged += (_, _) => Typed();
        Reason.TextChanged += (_, _) => Typed();
        PercentBox.LostKeyboardFocus += (_, _) => PercentField.Error =
            PercentBox.Text.Trim().Length == 0 || Percent() is not null ? string.Empty : AddDiscountAction.WrongPercent;
        _pause.Tick += async (_, _) => await PreviewAsync();
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);

            if (_window is not null)
            {
                _window.PreviewKeyDown += OnWindowKey;
            }
        };
        Unloaded += (_, _) =>
        {
            _pause.Stop();

            if (_window is not null)
            {
                _window.PreviewKeyDown -= OnWindowKey;
                _window = null;
            }
        };
    }

    /// <summary>A discount was saved, so the student's fees have to be read again.</summary>
    public event EventHandler? Given;

    public bool HasUnsavedWork => _busy || ((IUnsavedWork)Side).HasUnsavedWork;

    /// <summary>A save is running, so the drawer must not be closed or used for another student.</summary>
    public bool IsBusy => _busy;

    /// <summary>Shows the principal's approval box. Replaced only by checks.</summary>
    public Func<Approval?> AskPrincipal { get; set; }

    private bool InRupees => Unit.SelectedIndex == 1;

    /// <summary>Opens the drawer for a student. On a failure nothing opens, and the caller shows the message.</summary>
    public async Task<Result> OpenAsync(long studentId)
    {
        if (_busy || (Side.IsOpen && !Side.RequestClose()))
        {
            return Result.Success();
        }

        var read = await new ReadDiscountFormAction(_store).RunAsync(_user, studentId);

        if (!read.IsSuccess)
        {
            return read;
        }

        var form = read.Value;

        if (form.Types.Count == 0)
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, NothingToPay));
        }

        _filling = true;
        _studentId = studentId;
        ClearErrors();
        Student.Text = form.StudentName;
        TypeBox.ItemsSource = form.Types.Select(type => new Pick<DiscountFeeType>(type, type.Name)).ToList();
        TypeBox.SelectedIndex = 0;
        Unit.SelectedIndex = 0;
        PercentBox.Text = Reason.Text = string.Empty;
        AmountBox.Amount = null;
        ShowLimit(form.Limit);
        ShowNothing();
        _filling = false;
        _asOpened = Snapshot();
        Side.HasChanges = false;
        Side.IsOpen = true;
        return Result.Success();
    }

    /// <summary>Saves what is typed. Above the limit it asks the principal first, and saves only after a yes.</summary>
    public async Task SaveAsync()
    {
        if (_busy || !Side.IsOpen)
        {
            return;
        }

        ClearErrors();
        AmountBox.Check();
        var typed = Read();
        TypeField.Error = typed.FeeTypeId == 0 ? AddDiscountAction.NoFeeType : string.Empty;
        PercentField.Error = !InRupees && typed.BasisPoints is null ? AddDiscountAction.WrongPercent : string.Empty;
        AmountField.Error = InRupees && !(typed.Amount > Money.Zero) ? IndianFormat.WholeRupeesMessage : string.Empty;
        ToField.Error = typed.To < typed.From ? AddDiscountAction.WrongMonths : string.Empty;
        ReasonField.Error = string.IsNullOrWhiteSpace(typed.Reason) ? AddDiscountAction.NoReason : string.Empty;

        if (FocusFirstError())
        {
            return;
        }

        // The boxes are off while the app works (DEC-52), and the keyboard comes back afterwards (DEC-48).
        _busy = true;
        _pause.Stop();
        _preview++;
        var box = new Control[] { TypeBox, Unit, PercentBox, AmountBox, FromBox, ToBox, Reason }.FirstOrDefault(KeyboardPlace.IsOn);
        Fields.IsEnabled = false;
        var saved = false;

        try
        {
            var action = new AddDiscountAction(_store);
            var given = await action.RunAsync(_user, typed);

            if (given is { IsSuccess: true, Value.NeedsPrincipal: true })
            {
                Show(given.Value);

                if (AskPrincipal() is not { } approval)
                {
                    return;
                }

                given = await action.RunAsync(_user, typed, approval);
            }

            if (!given.IsSuccess)
            {
                Problem.Text = given.Error!.Message;
                return;
            }

            saved = given.Value.Saved;
        }
        finally
        {
            _busy = false;
            Fields.IsEnabled = true;

            if (!saved && box is not null)
            {
                KeyboardPlace.Return(box, box);
            }
        }

        if (saved)
        {
            Side.IsOpen = false;
            Given?.Invoke(this, EventArgs.Empty);
        }
    }

    // While the drawer is open Ctrl+S is its Save.
    private async void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && Side.IsOpen)
        {
            e.Handled = true;
            await SaveAsync();
        }
    }

    private void ShowUnit()
    {
        PercentField.Visibility = InRupees ? Visibility.Collapsed : Visibility.Visible;
        AmountField.Visibility = InRupees ? Visibility.Visible : Visibility.Collapsed;
        Typed();
    }

    // Only the months in which this fee type still has something to pay. Previous dues have no months.
    private void ShowMonths()
    {
        var type = (TypeBox.SelectedItem as Pick<DiscountFeeType>)?.Value;
        var months = (type?.Fees ?? []).Select(fee => fee.Month).Distinct()
            .Select(month => new Pick<DateOnly>(month, month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)))
            .ToList();
        var was = _filling;
        _filling = true;
        FromBox.ItemsSource = months;
        ToBox.ItemsSource = months;
        var today = _clock.Today;
        var now = months.FindIndex(month => month.Value >= new DateOnly(today.Year, today.Month, 1));
        FromBox.SelectedIndex = ToBox.SelectedIndex = now >= 0 ? now : months.Count - 1;
        Months.Visibility = type is { IsPreviousDues: true } ? Visibility.Collapsed : Visibility.Visible;
        _filling = was;
        Typed();
    }

    private void Typed()
    {
        if (_filling)
        {
            return;
        }

        Side.HasChanges = Snapshot() != _asOpened;
        ToField.Error = Read() is var typed && typed.To < typed.From ? AddDiscountAction.WrongMonths : string.Empty;

        // The amount is worked out after a short pause in the typing. An older answer is dropped.
        _preview++;
        ShowNothing();
        _pause.Stop();
        _pause.Start();
    }

    private async Task PreviewAsync()
    {
        _pause.Stop();
        var typed = Read();

        if (_busy || !Side.IsOpen || typed.To < typed.From || (typed.BasisPoints is null && !(typed.Amount > Money.Zero)))
        {
            return;
        }

        var asked = _preview;
        var worked = await new AddDiscountAction(_store).PreviewAsync(_user, typed);

        if (asked != _preview || !Side.IsOpen)
        {
            return;
        }

        if (worked.IsSuccess)
        {
            Show(worked.Value);
        }
        else
        {
            NewAmount.Text = worked.Error!.Message;
        }
    }

    private void Show(DiscountResult result)
    {
        var before = result.Fees.Aggregate(Money.Zero, (sum, fee) => sum + fee.Before);
        var after = result.Fees.Aggregate(Money.Zero, (sum, fee) => sum + fee.After);
        NewAmount.Text = result.Fees.Count == 1
            ? $"New amount: {IndianFormat.Rupees(after)}. It was {IndianFormat.Rupees(before)}."
            : $"New amount for {result.Fees.Count} fees together: {IndianFormat.Rupees(after)}. It was {IndianFormat.Rupees(before)}.";
        ShowLimit(result.Limit);
        Above.Text = result.NeedsPrincipal
            ? $"This discount of {IndianFormat.Rupees(result.Given)} goes above the limit. The principal has to approve it."
            : string.Empty;
    }

    private void ShowNothing() => NewAmount.Text = Above.Text = string.Empty;

    private void ShowLimit(LimitUse limit) =>
        LimitUsed.Text = $"{IndianFormat.Rupees(limit.Used)} of {IndianFormat.Rupees(limit.Limit)} limit used";

    private NewDiscount Read() => new(
        _studentId,
        (TypeBox.SelectedItem as Pick<DiscountFeeType>)?.Value.Id ?? 0,
        InRupees ? null : Percent(),
        InRupees ? AmountBox.Amount : null,
        (FromBox.SelectedItem as Pick<DateOnly>)?.Value ?? default,
        (ToBox.SelectedItem as Pick<DateOnly>)?.Value ?? default,
        Reason.Text);

    private int? Percent() => PercentText.TryRead(PercentBox.Text, out var basisPoints) && basisPoints > 0 ? basisPoints : null;

    private string Snapshot() => string.Join(
        '|', TypeBox.SelectedIndex, Unit.SelectedIndex, PercentBox.Text, AmountBox.Text, FromBox.SelectedIndex, ToBox.SelectedIndex, Reason.Text);

    private FieldLabel[] All() => [TypeField, PercentField, AmountField, FromField, ToField, ReasonField];

    private bool FocusFirstError()
    {
        var wrong = All().FirstOrDefault(field => field.IsVisible && field.ShownError.Length > 0);
        (wrong?.Content as UIElement)?.Focus();
        return wrong is not null;
    }

    private void ClearErrors()
    {
        Problem.Text = string.Empty;

        foreach (var field in All())
        {
            field.Error = string.Empty;
        }
    }
}
