using System.Windows;
using System.Windows.Controls;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Shell;

/// <summary>What the PRACTICE bar can do. Both are asked by the app.</summary>
public sealed record PracticeActions(Action Reset, Action Leave);

/// <summary>The bold bar that is on every screen in Practice mode (RULE-43).</summary>
public sealed class PracticeBar : Border
{
    public PracticeBar(PracticeActions actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        Padding = new Thickness(16, 6, 16, 6);
        BorderThickness = new Thickness(0, 3, 0, 0);
        SetResourceReference(BackgroundProperty, "WarningSoft");
        SetResourceReference(BorderBrushProperty, "Warning");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        Reset = FormParts.Button("Reset practice data", "SecondButton", actions.Reset);
        Reset.Name = "ResetPractice";
        Reset.Margin = new Thickness(0, 0, 8, 0);
        Leave = FormParts.Button("Leave Practice mode", "SecondButton", actions.Leave);
        Leave.Name = "LeavePractice";
        buttons.Children.Add(Reset);
        buttons.Children.Add(Leave);
        DockPanel.SetDock(buttons, Dock.Right);

        var words = FormParts.Text("PRACTICE. Made-up data, nothing here is real.", "SectionTitle");
        words.VerticalAlignment = VerticalAlignment.Center;

        words.TextWrapping = TextWrapping.Wrap;
        _buttons = buttons;
        _row = new DockPanel();
        _row.Children.Add(buttons);
        _row.Children.Add(words);
        Child = _row;
    }

    private readonly StackPanel _buttons;
    private readonly DockPanel _row;

    /// <summary>
    /// In a window of half a screen the two buttons go under the words, so that neither is cut off (Issue 236). The buttons wrap
    /// again to the right when there is room.
    /// </summary>
    public void Compact(bool compact)
    {
        DockPanel.SetDock(_buttons, compact ? Dock.Bottom : Dock.Right);
        _buttons.Margin = compact ? new Thickness(0, 6, 0, 0) : default;
        _buttons.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        _row.InvalidateMeasure();
    }

    public Button Reset { get; }

    public Button Leave { get; }
}
