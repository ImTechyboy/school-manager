using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>A tinted pill with an icon and a word. The word is the content, the kind picks colour and icon.</summary>
public sealed class StatusPill : ContentControl
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(StatusKind), typeof(StatusPill),
        new PropertyMetadata(StatusKind.Neutral, (sender, _) => ((StatusPill)sender).UseStyle()));

    public StatusPill() => UseStyle();

    public StatusKind Kind
    {
        get => (StatusKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    // The looks are the pill styles in Theme/Controls/StatusPill.xaml.
    private void UseStyle() => SetResourceReference(StyleProperty, Kind switch
    {
        StatusKind.Success => "PillPaid",
        StatusKind.Warning => "PillPartPaid",
        StatusKind.Danger => "PillOverdue",
        StatusKind.Info => "PillNotDue",
        _ => "PillCancelled",
    });
}
