using System.Windows.Controls;

namespace SchoolManager.Desktop.Common;

/// <summary>A pick-one row of equal buttons, such as Paid by. It never wraps onto a second row.</summary>
public sealed class SegmentedChoice : ListBox
{
    // A list box lets Ctrl+click and Ctrl+Space clear the choice. One of these is always chosen.
    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);

        if (SelectedIndex < 0 && e.RemovedItems.Count > 0 && Items.Contains(e.RemovedItems[0]))
        {
            SetCurrentValue(SelectedItemProperty, e.RemovedItems[0]);
        }
    }
}
