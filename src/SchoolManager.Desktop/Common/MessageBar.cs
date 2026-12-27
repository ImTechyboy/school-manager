using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

public enum MessageKind
{
    Success,
    Problem,
}

/// <summary>
/// The bar at the top of a page. It has no timer: it stays until the screen clears or changes
/// <see cref="Text"/>, and takes no room while the text is empty.
/// </summary>
public sealed class MessageBar : Control
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MessageBar),
        new PropertyMetadata(string.Empty, null, (_, value) => value ?? string.Empty));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(MessageKind), typeof(MessageBar), new PropertyMetadata(MessageKind.Success));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public MessageKind Kind
    {
        get => (MessageKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }
}

/// <summary>Keeps a bar in view when it gets a message: a page can be longer than its window (BUG-276).</summary>
public static class MessageBarView
{
    /// <summary>Scrolls the bar into view each time its text becomes a message.</summary>
    public static MessageBar KeepInView(this MessageBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(MessageBar.TextProperty, typeof(MessageBar))
            .AddValueChanged(bar, (_, _) =>
            {
                if (bar.Text.Length > 0)
                {
                    bar.BringIntoView();
                }
            });
        return bar;
    }
}
