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
        new PropertyMetadata(string.Empty, TextChanged, (_, value) => value ?? string.Empty));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(MessageKind), typeof(MessageBar), new PropertyMetadata(MessageKind.Success));

    /// <summary>True for a bar on a page that can be longer than its window: a new message then scrolls into view.</summary>
    public bool KeepsInView { get; set; }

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

    private static void TextChanged(DependencyObject bar, DependencyPropertyChangedEventArgs change)
    {
        if (bar is MessageBar { KeepsInView: true } one && change.NewValue is string { Length: > 0 })
        {
            one.BringIntoView();
        }
    }
}

public static class MessageBarView
{
    /// <summary>Scrolls the bar into view each time it gets a message (BUG-276).</summary>
    public static MessageBar KeepInView(this MessageBar bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        bar.KeepsInView = true;
        return bar;
    }
}
