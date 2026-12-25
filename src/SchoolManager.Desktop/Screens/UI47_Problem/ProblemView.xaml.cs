using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI47_Problem;

/// <summary>UI-47. It never shows technical text: the log has that, under the same number.</summary>
public partial class ProblemView : UserControl
{
    public ProblemView(string number, Action tryAgain, Action goHome)
    {
        InitializeComponent();
        Message.Text = $"Something went wrong. Your saved records are safe. Error number {number}.";
        Again.Click += (_, _) => tryAgain();
        Home.Click += (_, _) => goHome();
    }
}
