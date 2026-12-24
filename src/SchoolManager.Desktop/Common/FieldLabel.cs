using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// One box of a form: the label above, the box as the content, and the error under it.
/// While an error shows, the box inside gets a Danger border through <see cref="HasErrorProperty"/>.
/// </summary>
public sealed class FieldLabel : ContentControl
{
    private const string WrongDate = "Enter a date like 24/12/2026.";

    public static readonly DependencyProperty LabelProperty = Register(nameof(Label));

    public static readonly DependencyProperty ErrorProperty = Register(nameof(Error));

    public static readonly DependencyProperty IsOptionalProperty = DependencyProperty.Register(
        nameof(IsOptional), typeof(bool), typeof(FieldLabel),
        new PropertyMetadata(false, (sender, _) => ((FieldLabel)sender).Refresh()));

    public static readonly DependencyProperty HasErrorProperty = DependencyProperty.RegisterAttached(
        "HasError", typeof(bool), typeof(FieldLabel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    private static readonly DependencyPropertyKey LabelTextKey = DependencyProperty.RegisterReadOnly(
        nameof(LabelText), typeof(string), typeof(FieldLabel), new PropertyMetadata(string.Empty));

    private static readonly DependencyPropertyKey ShownErrorKey = DependencyProperty.RegisterReadOnly(
        nameof(ShownError), typeof(string), typeof(FieldLabel), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty LabelTextProperty = LabelTextKey.DependencyProperty;

    public static readonly DependencyProperty ShownErrorProperty = ShownErrorKey.DependencyProperty;

    // Set when the box itself cannot read what was typed. Kept apart from Error, so a binding stays.
    private string _inputError = string.Empty;

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The message from the screen. Empty or null means no error.</summary>
    public string Error
    {
        get => (string)GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    public bool IsOptional
    {
        get => (bool)GetValue(IsOptionalProperty);
        set => SetValue(IsOptionalProperty, value);
    }

    public string LabelText => (string)GetValue(LabelTextProperty);

    public string ShownError => (string)GetValue(ShownErrorProperty);

    public static bool GetHasError(DependencyObject element) => (bool)element.GetValue(HasErrorProperty);

    public static void SetHasError(DependencyObject element, bool value) => element.SetValue(HasErrorProperty, value);

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);

        if (oldContent is DatePicker before)
        {
            before.DateValidationError -= OnWrongDate;
            before.SelectedDateChanged -= OnDateChosen;
            before.IsKeyboardFocusWithinChanged -= OnDateEntered;
        }

        if (oldContent is MoneyBox old)
        {
            old.InputErrorChanged -= OnMoneyChecked;
        }

        if (newContent is MoneyBox money)
        {
            money.InputErrorChanged += OnMoneyChecked;
        }

        if (newContent is DatePicker date)
        {
            date.DateValidationError += OnWrongDate;
            date.SelectedDateChanged += OnDateChosen;
            date.IsKeyboardFocusWithinChanged += OnDateEntered;
        }

        _inputError = (newContent as MoneyBox)?.InputError ?? string.Empty;
        Refresh();
    }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(string), typeof(FieldLabel),
        new PropertyMetadata(string.Empty, (sender, _) => ((FieldLabel)sender).Refresh()));

    private void OnWrongDate(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        _inputError = WrongDate;
        Refresh();
    }

    private void OnDateChosen(object? sender, SelectionChangedEventArgs e)
    {
        _inputError = string.Empty;
        Refresh();
    }

    // After a wrong date WPF puts the old one back, so the date may never "change" again.
    // The message goes when the user comes back, and leaving with a wrong date sets it again.
    private void OnDateEntered(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue && _inputError.Length > 0)
        {
            _inputError = string.Empty;
            Refresh();
        }
    }

    private void OnMoneyChecked(object? sender, EventArgs e)
    {
        _inputError = ((MoneyBox)sender!).InputError;
        Refresh();
    }

    private void Refresh()
    {
        var label = IsOptional ? $"{Label} (optional)" : Label ?? string.Empty;
        var error = string.IsNullOrEmpty(Error) ? _inputError : Error;

        SetValue(LabelTextKey, label);
        SetValue(ShownErrorKey, error);
        SetHasError(this, error.Length > 0);

        // A screen reader says the label and the error when the box gets the cursor.
        if (Content is DependencyObject box)
        {
            AutomationProperties.SetName(box, label);
            AutomationProperties.SetHelpText(box, error);
        }
    }
}
