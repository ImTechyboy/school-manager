using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>One friendly line, with buttons under it as the content.</summary>
public sealed class EmptyState : ContentControl
{
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(EmptyState), new PropertyMetadata(string.Empty));

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}
