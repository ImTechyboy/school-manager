using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI21_AutoFill;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>The five tabs of UI-20 and UI-21, each a form with its own Save. It is the Fees section of UI-42.</summary>
public sealed class FeeSetupView : UserControl, IPageFooter, IUnsavedWork
{
    private readonly SegmentedChoice _tabs = new() { Name = "FeeTabs", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ContentControl _body = new() { IsTabStop = false, Margin = new Thickness(0, 12, 0, 0) };
    private readonly Func<FeeForm>[] _forms;
    private int _shown = -1;

    public FeeSetupView(IFeeSetupStore store, IUnitOfWorkFactory work, IFeePercents percents, CurrentUser user)
    {
        _forms =
        [
            () => new FeeTypesForm(store, user),
            () => new ClassAmountsForm(store, user),
            () => new SiblingForm(store, user),
            () => new LateFineForm(work, user),
            () => new OtherRulesForm(work, user),
            () => new AutoFillForm(work, percents, user),
        ];

        foreach (var name in new[] { "Fee types", "Class amounts", "Sibling discount", "Late fine", "Other rules", "Auto-fill" })
        {
            _tabs.Items.Add(name);
        }

        _tabs.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        _tabs.ItemMinWidth = 100;
        _tabs.SelectionChanged += (_, _) => Choose(_tabs.SelectedIndex);
        var page = new StackPanel();
        page.Children.Add(_tabs);
        page.Children.Add(_body);
        Content = page;
        _tabs.SelectedIndex = 0;
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>None for the accountant, who only looks.</summary>
    public Button? MainButton => _body.Content is FeeForm { CanEdit: true } form ? form.SaveButton : null;

    public bool HasUnsavedWork => _body.Content is FeeForm { HasUnsavedWork: true };

    /// <summary>Asks before one form is left with changes not saved. False if the user stays.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private void Choose(int tab)
    {
        if (tab == _shown || tab < 0)
        {
            return;
        }

        if (HasUnsavedWork && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _tabs.SelectedIndex = _shown;
            return;
        }

        _shown = tab;
        _body.Content = _forms[tab]();
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
