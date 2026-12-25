using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>"Finish setup" on the principal's Home, while steps of UI-03 are still skipped.</summary>
public sealed class FinishSetupCard : UserControl
{
    public FinishSetupCard(IReadOnlyList<SetupStep> skipped, Action finish)
    {
        var inside = new StackPanel();
        inside.Children.Add(FormParts.Text(
            "These steps were skipped: " + string.Join(", ", skipped.Select(SetupWindow.NameOf)) + ".", below: 12));
        var button = FormParts.Button("Finish setup", "MainButton", finish);
        button.Name = "FinishSetup";
        button.HorizontalAlignment = HorizontalAlignment.Left;
        inside.Children.Add(button);
        var card = FormParts.Card("Setup is not finished", inside);
        card.MaxWidth = 640;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.VerticalAlignment = VerticalAlignment.Top;
        card.Margin = new Thickness(0, 8, 0, 0);
        Content = card;
    }
}
