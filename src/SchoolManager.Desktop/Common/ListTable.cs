using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The table of a list (UI_GUIDE.md section 6). Only the rows in view are drawn. A heading sorts the
/// whole list, and a total row under the table shows the money totals of all pages. A column may hold
/// buttons: Tab goes through those of the row in use, and Enter presses the one with the cursor.
/// The headings are one Tab stop before the rows: Left and Right move between them, and Enter or
/// Space sorts (DEC-38).
/// </summary>
public sealed class ListTable : DataGrid
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(IPagedRows), typeof(ListTable),
        new PropertyMetadata(null, (sender, e) => ((ListTable)sender).UseSource((IPagedRows?)e.OldValue)));

    private Panel? _totals;
    private DataGridColumnHeader? _heading;
    private double _fittedWidth = -1;
    private readonly Dictionary<DataGridColumn, double> _shares = new();

    /// <summary>
    /// Columns the list can do without, the first to go first. When the table is too narrow for all its columns
    /// (a side panel lies over its right part), they are hidden one by one until the rest fit whole: a heading
    /// or an amount is never cut (Issue 235).
    /// </summary>
    public IList<DataGridColumn> Spare { get; } = new List<DataGridColumn>();

    /// <summary>
    /// When true (for a table with spare columns), a column is never narrower than its <see cref="DataGridColumn.MinWidth"/> and the rest share what is left, so the columns
    /// always add up to the table (the grid alone can leave them a few pixels wider than the table when several columns stand at their
    /// least width). Without a minimum, or with room for all, the columns have the shares they were made with (Issue 253).
    /// </summary>
    public bool KeepMinimums { get; set; }

    /// <summary>The user clicked a row, or pressed Enter on it.</summary>
    public event EventHandler<object>? RowOpened;

    public IPagedRows? Source
    {
        get => (IPagedRows?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _totals = GetTemplateChild("PART_Totals") as Panel;
        ShowTotals();
    }

    protected override void OnSorting(DataGridSortingEventArgs eventArgs)
    {
        if (Source is null)
        {
            base.OnSorting(eventArgs);
            return;
        }

        // The grid would sort only the page in front of it.
        eventArgs.Handled = true;
        var column = eventArgs.Column;
        var direction = column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending
            : ListSortDirection.Ascending;

        Source.Sort(column.SortMemberPath, direction == ListSortDirection.Descending);

        foreach (var other in Columns)
        {
            other.SortDirection = other == column ? direction : null;
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);

        if (e.NewFocus is DataGridColumnHeader heading)
        {
            _heading = heading;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.OriginalSource is DataGridColumnHeader heading)
        {
            OnHeadingKey(heading, e);
            return;
        }

        // Enter on a button in a row is the button's, not the row's.
        if (e.Key == Key.Enter && e.OriginalSource is ButtonBase)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        if (e.Key == Key.Enter && SelectedItem is { } row)
        {
            e.Handled = true;
            RowOpened?.Invoke(this, row);
            return;
        }

        // Up on the first row stays there. Only Tab leads to the headings (BUG-068).
        if (e.Key == Key.Up && ContainerFromElement(this, (DependencyObject)e.OriginalSource) is DataGridRow first
            && first.GetIndex() == 0)
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Tab)
        {
            e.Handled = true;
            var backwards = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

            if (!MoveAmongButtons(e.OriginalSource as DependencyObject, backwards)
                && !(backwards && FocusHeadings()))
            {
                Leave(backwards);
            }

            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);

        for (var at = e.OriginalSource as DependencyObject; at is Visual; at = VisualTreeHelper.GetParent(at))
        {
            if (at is DataGridRow row)
            {
                RowOpened?.Invoke(this, row.Item);
                return;
            }
        }
    }

    private void OnHeadingKey(DataGridColumnHeader heading, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter or Key.Space when heading.Column is { } column:
                OnSorting(new DataGridSortingEventArgs(column));
                break;

            case Key.Left or Key.Right:
                var headings = Headings();
                var next = headings.IndexOf(heading) + (e.Key == Key.Right ? 1 : -1);

                if (next >= 0 && next < headings.Count)
                {
                    headings[next].Focus();
                }

                break;

            case Key.Up or Key.Down:
                break;

            case Key.Tab:
                var backwards = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

                if (backwards || !FocusRows())
                {
                    Leave(backwards);
                }

                break;

            default:
                return;
        }

        e.Handled = true;
    }

    // The sortable headings, from left to right.
    private List<DataGridColumnHeader> Headings() =>
        Below<DataGridColumnHeader>(this)
            .Where(heading => heading is { Column: not null, Focusable: true, IsVisible: true })
            .OrderBy(heading => heading.Column.DisplayIndex)
            .ToList();

    private bool FocusHeadings()
    {
        var headings = Headings();

        return headings.Count > 0
            && (_heading is not null && headings.Contains(_heading) ? _heading : headings[0]).Focus();
    }

    /// <summary>The keyboard goes to the chosen row, or the first, on a column that is never hidden (BUG-719).</summary>
    public bool FocusRow() => FocusRows();

    // To the chosen row, or the first. False when there are no rows.
    private bool FocusRows()
    {
        if (Items.Count == 0)
        {
            return false;
        }

        SelectedItem ??= Items[0];
        ScrollIntoView(SelectedItem);
        UpdateLayout();

        return ItemContainerGenerator.ContainerFromItem(SelectedItem) is DataGridRow row
            && row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    // From a cell, Tab goes to the row's first button, then on to the next. Shift+Tab goes back, and
    // from the first button returns to the row. False when there is nowhere left to go inside the row.
    private bool MoveAmongButtons(DependencyObject? from, bool backwards)
    {
        var at = from;

        while (at is Visual and not DataGridRow)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        if (at is not DataGridRow row)
        {
            return false;
        }

        var buttons = Buttons(row).ToList();
        var current = from is ButtonBase button ? buttons.IndexOf(button) : -1;

        if (current < 0)
        {
            return !backwards && buttons.Count > 0 && buttons[0].Focus();
        }

        var next = current + (backwards ? -1 : 1);

        if (next >= 0 && next < buttons.Count)
        {
            return buttons[next].Focus();
        }

        // Back from the first button to the row's first cell.
        return next < 0 && row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private static IEnumerable<ButtonBase> Buttons(DependencyObject parent) =>
        Below<ButtonBase>(parent).Where(button => button is { IsEnabled: true, IsVisible: true, Focusable: true });

    // Everything of one kind inside a part of the screen. What is found is not looked into.
    private static IEnumerable<T> Below<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);

            if (child is T found)
            {
                yield return found;
                continue;
            }

            foreach (var below in Below<T>(child))
            {
                yield return below;
            }
        }
    }

    // Tab goes to the control before or after the table, never from cell to cell. Up and Down move
    // inside it. The cells and headings are closed to the keyboard for the one step that leaves.
    private void Leave(bool backwards)
    {
        var inside = KeyboardNavigation.GetTabNavigation(this);
        Focus();
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        MoveFocus(new TraversalRequest(backwards ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
        KeyboardNavigation.SetTabNavigation(this, inside);
    }

    private void UseSource(IPagedRows? old)
    {
        if (old is not null)
        {
            old.Changed -= OnRowsChanged;
        }

        if (Source is not null)
        {
            Source.Changed += OnRowsChanged;
        }

        ItemsSource = Source?.Rows;
        ShowTotals();
    }

    private void OnRowsChanged(object? sender, EventArgs e)
    {
        // The grid forgets the sort arrows when it gets other rows (BUG-053).
        var directions = Columns.Select(column => column.SortDirection).ToList();
        ItemsSource = Source!.Rows;

        for (var i = 0; i < directions.Count; i++)
        {
            Columns[i].SortDirection = directions[i];
        }

        if (Items.Count > 0)
        {
            ScrollIntoView(Items[0]);
        }

        ShowTotals();
    }

    private void ShowTotals()
    {
        if (_totals is null)
        {
            return;
        }

        _totals.Children.Clear();
        var totals = Source?.Totals;
        _totals.Visibility = totals is { Count: > 0 } && Source!.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_totals.Visibility != Visibility.Visible)
        {
            return;
        }

        // Columns cannot be moved, so they are shown in the order they were added. Nothing stands after the
        // last total: every width is rounded, and many of them together could be wider than the table.
        var last = Columns.LastOrDefault(column => totals!.ContainsKey(column.SortMemberPath ?? string.Empty));

        var money = new List<(TextBlock Cell, DataGridColumn Column)>();

        foreach (var column in Columns.TakeWhile(column => last is not null && column.DisplayIndex <= last.DisplayIndex))
        {
            var isMoney = totals!.TryGetValue(column.SortMemberPath ?? string.Empty, out var amount);
            var cell = new TextBlock
            {
                Text = isMoney ? IndianFormat.Rupees(amount) : column == Columns[0] ? "Total" : string.Empty,
                Padding = new Thickness(8, 0, 8, 0),
            };
            cell.Tag = isMoney;
            cell.SetResourceReference(StyleProperty, isMoney ? "CellNumber" : "CellText");
            cell.FontWeight = FontWeights.SemiBold;
            cell.SetBinding(WidthProperty, new Binding(nameof(DataGridColumn.ActualWidth)) { Source = column });
            _totals.Children.Add(cell);

            if (isMoney)
            {
                money.Add((cell, column));
            }
        }

        // Measured when the table is on show, so the cell has the font it will be drawn in.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FitTotals(money));
    }

    /// <summary>
    /// When the table gets wider or narrower (a side panel opens or closes), the spare columns are fitted again. It is done in the layout
    /// pass itself, before the grid measures its columns, so that one layout is enough. (The grid used to be drawn with all its columns and was not drawn
    /// again when some were hidden afterwards, so the last columns stood past the edge of the table and stayed there.)
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var own = double.IsNaN(Width) ? availableSize.Width : Math.Min(Width, availableSize.Width);

        // Only when the table gets narrower: a page that scrolls measures its content twice, with and without room for its bar, and a fit to each
        // of the two widths in turn would never end (BUG-842). A table that gets wider is fitted once it is on show, below.
        if (Spare.Count > 0 && own > 0 && !double.IsInfinity(own) && (_fittedWidth < 0 || own < _fittedWidth - 0.5))
        {
            FitColumns(own);
        }

        return base.MeasureOverride(availableSize);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);

        // Once more when the table is on show (its size is then its own), in case the room given to it was not its size.
        if (sizeInfo.WidthChanged && Spare.Count > 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FitColumns(ActualWidth));
        }
    }

    private void FitColumns(double width)
    {
        // The width the columns were fitted to is kept only when they were fitted. A table that is not on show (width 0) leaves the columns as they
        // were, so it must not be taken for one that was fitted to 0: it would then never be fitted again when made narrower, and all columns stayed.
        if (Spare.Count == 0 || width <= 0)
        {
            _fittedWidth = -1;
            return;
        }

        _fittedWidth = width;

        // Room for the frame and the scroll bar of the rows.
        var room = width - 30;
        var spare = Spare.ToList();

        foreach (var column in spare)
        {
            column.Visibility = Visibility.Visible;
        }

        double Need() => Columns
            .Where(column => column.Visibility == Visibility.Visible)
            .Sum(column => column.Width.IsStar ? column.MinWidth : Math.Max(column.MinWidth, column.Width.Value));

        // A table that keeps its least widths shares its room with 4 less, so a column goes 4 earlier.
        foreach (var column in spare.TakeWhile(_ => Need() > (KeepMinimums ? room - 4 : room)))
        {
            column.Visibility = Visibility.Collapsed;
        }

        if (KeepMinimums)
        {
            ShareRoom(room);
        }

        // The total row has one cell for each column.
        if (_totals is not null)
        {
            var wordShown = false;

            for (var i = 0; i < _totals.Children.Count && i < Columns.Count; i++)
            {
                _totals.Children[i].Visibility = Columns[i].Visibility;

                // The word "Total" stands in the first column that is shown and holds no amount, even when the first column is hidden (BUG-756).
                if (_totals.Children[i] is TextBlock { Tag: false } word)
                {
                    word.Text = !wordShown && Columns[i].Visibility == Visibility.Visible ? "Total" : string.Empty;
                    wordShown |= Columns[i].Visibility == Visibility.Visible;
                }
            }
        }
    }

    /// <summary>
    /// The star columns that are shown get their shares of the room, but none less than its least width: a column that would be narrower
    /// than that stands at its least width, and the others share the rest by their own shares.
    /// </summary>
    private void ShareRoom(double room)
    {
        var stars = Columns.Where(column => column.Visibility == Visibility.Visible && (column.Width.IsStar || _shares.ContainsKey(column))).ToList();

        foreach (var column in stars)
        {
            _shares.TryAdd(column, column.Width.Value);
        }

        // A little less than the room, so that a column at its least width is never a little under it.
        var left = room - 4;
        var held = new HashSet<DataGridColumn>();
        double unit;

        while (true)
        {
            var free = stars.Where(column => !held.Contains(column)).ToList();
            var share = free.Sum(column => _shares[column]);
            unit = share > 0 ? (left - held.Sum(column => column.MinWidth)) / share : 0;
            var narrow = free.Where(column => _shares[column] * unit < column.MinWidth).ToList();

            if (narrow.Count == 0 || unit <= 0)
            {
                break;
            }

            held.UnionWith(narrow);
        }

        foreach (var column in stars)
        {
            var value = held.Contains(column) && unit > 0 ? column.MinWidth / unit : _shares[column];

            // Only when it changes: a width that is set again to the same share would make the grid measure its columns again for nothing.
            if (!column.Width.IsStar || Math.Abs(column.Width.Value - value) > 0.01)
            {
                column.Width = new DataGridLength(value, DataGridLengthUnitType.Star);
            }
        }
    }

    /// <summary>
    /// A total is never cut with dots, even beside an open side panel at the smallest window (Issue 235): its column
    /// is never narrower than the whole amount. The total is the longest amount of the column.
    /// </summary>
    private void FitTotals(List<(TextBlock Cell, DataGridColumn Column)> money)
    {
        foreach (var (cell, column) in money.Where(one => _totals is not null && _totals.Children.Contains(one.Cell)))
        {
            // The cell itself is as wide as its column, so a copy without a width tells how wide the amount is.
            var probe = new TextBlock { Text = cell.Text, Padding = cell.Padding, FontWeight = cell.FontWeight };
            probe.SetResourceReference(StyleProperty, "CellNumber");
            _totals!.Children.Add(probe);
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var needed = Math.Ceiling(probe.DesiredSize.Width) + 2;
            _totals.Children.Remove(probe);

            column.MinWidth = Math.Max(column.MinWidth, needed);

            if (column.Width.UnitType == DataGridLengthUnitType.Pixel && column.Width.Value < needed)
            {
                column.Width = new DataGridLength(needed);
            }
        }

        FitColumns(ActualWidth);
    }
}
