using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SchoolManager.Desktop.Common;

/// <summary>A pick-one row of equal buttons, such as Paid by. It shrinks, and then wraps onto a second row, before a button would be cut off.</summary>
public sealed class SegmentedChoice : ListBox
{
    /// <summary>The least width of a button. A row that wraps by itself (WrapPanel) sets 100, a <see cref="SegmentPanel"/> shrinks its own.</summary>
    public static readonly DependencyProperty ItemMinWidthProperty =
        DependencyProperty.Register(nameof(ItemMinWidth), typeof(double), typeof(SegmentedChoice), new PropertyMetadata(0.0));

    public double ItemMinWidth
    {
        get => (double)GetValue(ItemMinWidthProperty);
        set => SetValue(ItemMinWidthProperty, value);
    }

    /// <summary>The buttons are the tabs of a page: 8 between two on a row (the other rows of buttons keep 4), Issue 258.</summary>
    public static readonly DependencyProperty IsTabStripProperty =
        DependencyProperty.Register(nameof(IsTabStrip), typeof(bool), typeof(SegmentedChoice), new PropertyMetadata(false));

    public bool IsTabStrip
    {
        get => (bool)GetValue(IsTabStripProperty);
        set => SetValue(IsTabStripProperty, value);
    }

    /// <summary>
    /// Tabs that are as wide as their words and go on to a second row when the room is short: 8 between tabs on a row and 6 between rows,
    /// the same on every page (Issue 258). The panel takes back the 6 under the last row and the extra 2 on the left.
    /// </summary>
    public void WrapAsTabs()
    {
        var panel = new FrameworkElementFactory(typeof(WrapPanel));
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(-2, 0, 0, -6));
        ItemsPanel = new ItemsPanelTemplate(panel);
        ItemMinWidth = 100;
        IsTabStrip = true;
        SetResourceReference(ItemContainerStyleProperty, "WrapTabSegment");
    }

    // A list box lets Ctrl+click and Ctrl+Space clear the choice. One of these is always chosen.
    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);

        if (SelectedIndex < 0 && e.RemovedItems.Count > 0 && Items.Contains(e.RemovedItems[0]))
        {
            SetCurrentValue(SelectedItemProperty, e.RemovedItems[0]);
        }
    }

    // Left and Right go through the buttons in order, round at the ends, also when the row is on two lines (BUG-678).
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None && Items.Count > 1)
        {
            var step = e.Key == Key.Right ? 1 : -1;

            for (var i = 1; i < Items.Count; i++)
            {
                var at = (((SelectedIndex + (step * i)) % Items.Count) + Items.Count) % Items.Count;

                if (ItemContainerGenerator.ContainerFromIndex(at) is ListBoxItem { IsEnabled: true } item)
                {
                    SelectedIndex = at;
                    item.Focus();
                    e.Handled = true;
                    return;
                }
            }
        }

        base.OnKeyDown(e);
    }
}
