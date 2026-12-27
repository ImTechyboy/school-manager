using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Common;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The look of the app's tables (<see cref="ListTable"/>) for a short list inside a form or a drawer:
/// the same letters and headings, and no sorting by a heading.
/// </summary>
public static class SmallTable
{
    /// <summary>A table with these columns. Each is a heading, the name of a property of the rows, and a share of the width.</summary>
    public static ListTable Make(PagedRows<object> rows, double maxHeight, params (string Heading, string Property, double Share)[] columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var table = new ListTable { Source = rows, MaxHeight = maxHeight };

        foreach (var (heading, property, share) in columns)
        {
            table.Columns.Add(new DataGridTextColumn
            {
                Header = heading,
                Binding = new Binding(property) { Mode = BindingMode.OneWay },
                CanUserSort = false,
                ElementStyle = Look("CellText"),
                HeaderStyle = Look("ColumnHeading"),
                Width = new DataGridLength(share, DataGridLengthUnitType.Star),
            });
        }

        return table;
    }

    private static Style Look(string name) => (Style)System.Windows.Application.Current.FindResource(name);
}
