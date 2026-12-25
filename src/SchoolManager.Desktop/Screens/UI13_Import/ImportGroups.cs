using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI13_Import;

/// <summary>One line of the table of students with the same parent phone.</summary>
public sealed class GroupLine(PhoneGroup group, string students, bool isLinked) : INotifyPropertyChanged
{
    private bool _isLinked = isLinked;

    public event PropertyChangedEventHandler? PropertyChanged;

    public PhoneGroup Group => group;

    public string Phone => group.Phone;

    public string Count => IndianFormat.Count(group.Count);

    public string Students => students;

    /// <summary>What a screen reader says for the tick box.</summary>
    public string Label => $"Brothers and sisters, phone {group.Phone}: {students.Replace("\n", "; ", StringComparison.Ordinal)}";

    public bool IsLinked
    {
        get => _isLinked;
        set
        {
            if (_isLinked != value)
            {
                _isLinked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLinked)));
            }
        }
    }
}

/// <summary>
/// The students with the same parent phone, each group with a tick box (DEC-75). Nothing is ticked at first,
/// because the phone may also be that of a hostel or a neighbour.
/// </summary>
public sealed class ImportGroups
{
    private const string Explain =
        "Same parent phone. Tick the groups that are brothers and sisters, so that they get the sibling discount.";

    private static readonly string LeftOut =
        $"Groups of more than {PhoneGroup.MostForTickAll} students are not ticked. Check their phone number first.";

    // More names than this would fill the page with one group.
    private const int MostNames = 8;

    private readonly HashSet<string> _linked;
    private readonly List<GroupLine> _lines;
    private readonly CheckBox _all = FormParts.Tick("Tick all");
    private readonly TextBlock _words = FormParts.Text(Explain, below: 8);
    private bool _asked;

    /// <param name="linked">The phones of the ticked groups. Changed here when a box is ticked.</param>
    public ImportGroups(ImportCheck check, bool withPossible, HashSet<string> linked)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(linked);
        _linked = linked;
        var groups = check.Groups(withPossible);
        var rows = check.File.Rows.ToDictionary(row => row.Number);
        _linked.IntersectWith(groups.Select(group => group.Phone));
        _lines = groups.Select(group => new GroupLine(group, Names(group, rows), _linked.Contains(group.Phone))).ToList();

        foreach (var line in _lines)
        {
            line.PropertyChanged += (_, _) =>
            {
                if (line.IsLinked)
                {
                    _linked.Add(line.Phone);
                }
                else
                {
                    _linked.Remove(line.Phone);
                }

                ShowAll();
            };
        }

        _all.Name = "TickAll";
        _all.Click += (_, _) =>
        {
            _asked = _all.IsChecked == true;

            foreach (var line in _lines.Where(line => !_asked || !line.Group.IsLarge))
            {
                line.IsLinked = _asked;
            }

            ShowAll();
        };
        _words.Name = "GroupWords";
        AutomationProperties.SetLiveSetting(_words, AutomationLiveSetting.Polite);
        ShowAll();
        Rows = new PagedRows<GroupLine>(_lines);
        var head = new DockPanel();
        DockPanel.SetDock(_all, Dock.Right);
        _all.Margin = new Thickness(16, 0, 0, 8);
        head.Children.Add(_all);
        head.Children.Add(_words);
        Head = head;
        Table = MakeTable();
    }

    public int Count => _lines.Count;

    public PagedRows<GroupLine> Rows { get; }

    public UIElement Head { get; }

    public ListTable Table { get; }

    // "Tick all" is ticked when nothing is left that it would tick.
    private void ShowAll()
    {
        var onlyLarge = _lines.TrueForAll(line => line.Group.IsLarge);
        _all.IsChecked = _lines.TrueForAll(line => line.IsLinked || (line.Group.IsLarge && !onlyLarge));
        var leftOut = (_asked || _all.IsChecked == true) && _lines.Exists(line => !line.IsLinked);
        _words.Text = leftOut ? LeftOut : Explain;
        _words.SetResourceReference(TextBlock.ForegroundProperty, leftOut ? "Warning" : "Text");
    }

    private static string Names(PhoneGroup group, Dictionary<int, SheetRow> rows)
    {
        var names = group.InSchool
            .Select(one => $"{one.Name}, already in the school, no. {one.AdmissionNo}")
            .Concat(group.InFile.Select(one =>
            {
                var cells = rows[one.Row].Cells;
                var place = $"{cells.GetValueOrDefault(StudentColumn.Class).Text} {cells.GetValueOrDefault(StudentColumn.Section).Text}".Trim();
                return $"{one.Admission.Student.FullName}, {place}, row {IndianFormat.Count(one.Row)}";
            }))
            .ToList();

        return names.Count <= MostNames
            ? string.Join("\n", names)
            : $"{string.Join("\n", names.Take(MostNames - 1))}\nand {IndianFormat.Count(names.Count - MostNames + 1)} more";
    }

    private ListTable MakeTable()
    {
        var table = new ListTable { Name = "Groups", RowStyle = ImportView.WholeRow() };

        // A group can be higher than the table on a small screen, so it scrolls by less than a row.
        VirtualizingPanel.SetScrollUnit(table, ScrollUnit.Pixel);
        var box = new FrameworkElementFactory(typeof(CheckBox));
        box.SetValue(FrameworkElement.StyleProperty, System.Windows.Application.Current.FindResource("Tick"));
        box.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        box.SetBinding(
            System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding(nameof(GroupLine.IsLinked)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        box.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(GroupLine.Label)) { Mode = BindingMode.OneWay });
        table.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Link",
            CanUserSort = false,
            HeaderStyle = (Style)System.Windows.Application.Current.FindResource("ColumnHeading"),
            CellTemplate = new DataTemplate { VisualTree = box },
            Width = new DataGridLength(70),
        });
        table.Columns.Add(FormParts.Column("Parent phone", nameof(GroupLine.Phone), 140, isShare: false));
        table.Columns.Add(FormParts.Column("Number", nameof(GroupLine.Count), 90, isShare: false, isNumber: true));
        var students = FormParts.Column("Students", nameof(GroupLine.Students), 5, canSort: false);
        students.ElementStyle = ImportView.WholeText();
        table.Columns.Add(students);
        Rows.SortBy(nameof(GroupLine.Phone), line => line.Phone).SortBy(nameof(GroupLine.Count), line => line.Group.Count);
        table.Source = Rows;

        // A click anywhere on the row ticks it, and so does Enter.
        table.RowOpened += (_, row) =>
        {
            var line = (GroupLine)row;
            line.IsLinked = !line.IsLinked;
        };
        return table;
    }
}
