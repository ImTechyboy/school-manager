using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A whole-rupee box (UI_GUIDE.md section 6). Only digits, commas and ₹ can be typed or pasted, and
/// the amount is written the Indian way when the user leaves the box. <see cref="IndianFormat"/>
/// does all the reading and writing.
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

    public MoneyBox()
    {
        // Text dropped with the mouse would get past the two checks below.
        AllowDrop = false;
        DataObject.AddPastingHandler(this, OnPasting);
    }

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
        SetCurrentValue(TextProperty, IndianFormat.Rupees(amount));
        return true;
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        e.Handled = !e.Text.All(IsAllowed);
        base.OnPreviewTextInput(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // The space bar types without raising a text input event first.
        if (e.Key == Key.Space)
        {
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Check();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        base.OnTextChanged(e);

        // Kept up to date while typing, so Ctrl+S reads what is on screen.
        _reading = true;
        SetCurrentValue(AmountProperty, IndianFormat.TryReadRupees(Text, out var amount) ? amount : Shown());
        _reading = false;

        if (string.IsNullOrEmpty(Text) || Amount is not null)
        {
            Report(string.Empty);
        }
    }

    private static bool IsAllowed(char c) => char.IsAsciiDigit(c) || c is ',' or '₹';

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

    // Spaces or a line end around a copied amount are dropped. Anything else refuses the whole paste.
    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        var copied = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        var trimmed = copied?.Trim() ?? string.Empty;

        if (trimmed.Length == 0 || !trimmed.All(IsAllowed))
        {
            e.CancelCommand();
        }
        else if (trimmed != copied)
        {
            e.DataObject = new DataObject(DataFormats.UnicodeText, trimmed);
        }
    }
}
