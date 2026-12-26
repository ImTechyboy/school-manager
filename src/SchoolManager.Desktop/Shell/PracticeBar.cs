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

        var row = new DockPanel();
        row.Children.Add(buttons);
        row.Children.Add(words);
        Child = row;
    }

    public Button Reset { get; }

    public Button Leave { get; }
}
