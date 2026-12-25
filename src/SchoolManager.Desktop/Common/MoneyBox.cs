using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A whole-rupee box (UI_GUIDE.md section 6). What is typed or pasted stays as it is: nothing is
/// silently removed, so "4000.50" is refused and never becomes ₹4,00,050. The amount is written the
/// Indian way when the user leaves the box. <see cref="IndianFormat"/> does all the reading and writing.
/// </summary>
public sealed class MoneyBox : TextBox
{
    public static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
        nameof(Amount), typeof(Money?), typeof(MoneyBox),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (sender, _) => ((MoneyBox)sender).ShowAmount()));

    private bool _reading;

    /// <summary>Raised when <see cref="InputError"/> changes.</summary>
    public event EventHandler? InputErrorChanged;

    /// <summary>What the box holds. Null while it is empty or cannot be read.</summary>
    public Money? Amount
    {
        get => (Money?)GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    /// <summary>The message to show under the box, or empty.</summary>
    public string InputError { get; private set; } = string.Empty;

    /// <summary>
    /// Writes the amount the Indian way, or sets <see cref="InputError"/>. It runs when the user
    /// leaves the box, and a screen calls it again on Save. An empty box is not an error here.
    /// </summary>
    public bool Check()
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            Report(string.Empty);
            return true;
        }

        // An amount given by the screen may have paise. It is already written correctly.
        if (Amount is { } shown && Text == IndianFormat.Rupees(shown))
        {
            Report(string.Empty);
            return true;
        }

        if (!IndianFormat.TryReadRupees(Text, out var amount))
        {
            Report(IndianFormat.WholeRupeesMessage);
            return false;
        }

        Report(string.Empty);

        // On Save the cursor may still be here, and the commas stay out while it is (BUG-047).
        if (!IsKeyboardFocused)
        {
            SetCurrentValue(TextProperty, IndianFormat.Rupees(amount));
        }

        return true;
    }

    // The commas come out while the cursor is in the box, so a digit can be added or removed
    // without leaving a comma in the wrong place. Text that cannot be read is left alone.
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);

        if (Text.Contains(',') && IndianFormat.TryReadRupees(Text, out _))
        {
            var caret = CaretIndex - Text.AsSpan(0, CaretIndex).Count(',');
            SetCurrentValue(TextProperty, Text.Replace(",", string.Empty, StringComparison.Ordinal));
            CaretIndex = caret;
        }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Check();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        // Kept up to date while typing, so Ctrl+S reads what is on screen.
        _reading = true;
        SetCurrentValue(AmountProperty, IndianFormat.TryReadRupees(Text, out var amount) ? amount : Shown());
        _reading = false;

        if (string.IsNullOrEmpty(Text) || Amount is not null)
        {
            Report(string.Empty);
        }

        // Last, so that whoever listens already reads the new amount.
        base.OnTextChanged(e);
    }

    // The current amount, if the text is still the way it was written.
    private Money? Shown() => Amount is { } amount && Text == IndianFormat.Rupees(amount) ? amount : null;

    private void ShowAmount()
    {
        if (_reading)
        {
            return;
        }

        SetCurrentValue(TextProperty, Amount is { } amount ? IndianFormat.Rupees(amount) : string.Empty);
    }

    private void Report(string error)
    {
        if (InputError != error)
        {
            InputError = error;
            InputErrorChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
