using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens;

/// <summary>One tab of the Fees page.</summary>
/// <param name="Make">Makes its screen, new each time the tab is chosen, so it never shows old data.</param>
public sealed record FeesTab(string Name, Func<UserControl> Make);

/// <summary>
/// The Fees page: one screen at a time, chosen with the tabs in the line of the title (DEC-79). To add
/// a tab, give it a <see cref="FeesTab"/> in App.xaml.cs. Its screen uses the footer with
/// <see cref="IPageFooter"/> and holds unsaved work with <see cref="IUnsavedWork"/>, like any page.
/// </summary>
public sealed class FeesPage : UserControl, IPageFooter, IPageTitle, IFitsNarrow
{
    private readonly IReadOnlyList<FeesTab> _tabs;
    private readonly SegmentedChoice _choice = new() { Name = "FeesTabs", IsTabStrip = true, HorizontalAlignment = HorizontalAlignment.Left };
    private int _shown = -1;
    private bool _goingBack;

    /// <param name="tabs">The first one is shown first.</param>
    public FeesPage(IReadOnlyList<FeesTab> tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        _tabs = tabs;
        Focusable = false;
        AskToLeave = () => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this));
        AutomationProperties.SetName(_choice, "Fees");

        foreach (var tab in tabs)
        {
            _choice.Items.Add(tab.Name);
        }

        _choice.SelectionChanged += (_, _) => OnChosen();
        _choice.SelectedIndex = 0;
    }

    public event EventHandler? MainButtonChanged;

    public FrameworkElement TitlePart => _choice;

    /// <summary>The screen of the chosen tab.</summary>
    public UserControl Screen => (UserControl)Content;

    /// <summary>Issue 253 (DEC-155): the tabs that fit a narrow window say so; the others keep the sideways scroll.</summary>
    public bool FitsNarrow => (Content as IFitsNarrow)?.FitsNarrow == true;

    public Button? MainButton => (Content as IPageFooter)?.MainButton;

    public Button? SecondButton => (Content as IPageFooter)?.SecondButton;

    public Button? NewButton => (Content as IPageFooter)?.NewButton;

    public Button? PrintButton => (Content as IPageFooter)?.PrintButton;

    public string Status => (Content as IPageFooter)?.Status ?? string.Empty;

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<bool> AskToLeave { get; set; }

    /// <summary>As if the user pressed the tab.</summary>
    public void Open(string name) => _choice.SelectedIndex = _tabs.Select(tab => tab.Name).ToList().IndexOf(name);

    private void OnChosen()
    {
        if (_goingBack || _choice.SelectedIndex < 0 || _choice.SelectedIndex == _shown)
        {
            return;
        }

        if (Content is DependencyObject screen && UnsavedWork.In(screen) && !AskToLeave())
        {
            _goingBack = true;
            _choice.SelectedIndex = _shown;
            _goingBack = false;
            return;
        }

        if (Content is IPageFooter old)
        {
            old.MainButtonChanged -= OnFooterChanged;
        }

        _shown = _choice.SelectedIndex;
        Content = _tabs[_shown].Make();

        if (Content is IPageFooter now)
        {
            now.MainButtonChanged += OnFooterChanged;
        }

        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnFooterChanged(object? sender, EventArgs e) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
}
