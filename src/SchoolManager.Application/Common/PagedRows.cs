using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Common;

/// <summary>A list cut into pages, as a table and its pager see it.</summary>
public interface IPagedRows
{
    /// <summary>Raised when the rows on show change.</summary>
    event EventHandler? Changed;

    /// <summary>The rows of the current page.</summary>
    IReadOnlyList<object> Rows { get; }

    /// <summary>The current page, starting at 1.</summary>
    int Page { get; set; }

    int PageCount { get; }

    int PageSize { get; }

    /// <summary>How many rows there are on all pages.</summary>
    int Count { get; }

    /// <summary>Money totals of all pages, by column name.</summary>
    IReadOnlyDictionary<string, Money> Totals { get; }

    /// <summary>Sorts the whole list, not only the page, and goes back to page 1.</summary>
    void Sort(string column, bool descending);
}

/// <summary>
/// The rows of a table (UI_GUIDE.md section 6): 50 on a page, sorting by a heading, and totals of money.
/// A column is named after the table column's sort name.
/// </summary>
public sealed class PagedRows<T> : IPagedRows
    where T : class
{
    public const int StandardPageSize = 50;

    private readonly Dictionary<string, Func<IEnumerable<T>, bool, IEnumerable<T>>> _sorts = [];
    private readonly Dictionary<string, Func<T, Money>> _money = [];
    private readonly Dictionary<string, Money> _totals = [];
    private IReadOnlyList<T> _all;
    private int _page = 1;
    private (string Column, bool Descending)? _sorted;

    public PagedRows(IEnumerable<T> rows, int pageSize = StandardPageSize)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        PageSize = pageSize;
        _all = rows.ToList();
        Rows = Slice();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<object> Rows { get; private set; }

    public int PageSize { get; }

    /// <summary>The rows of all pages, in the order they are shown.</summary>
    public IReadOnlyList<T> All => _all;

    public int Count => _all.Count;

    public int PageCount => Math.Max(1, (Count + PageSize - 1) / PageSize);

    public IReadOnlyDictionary<string, Money> Totals => _totals;

    public int Page
    {
        get => _page;
        set
        {
            var page = Math.Clamp(value, 1, PageCount);

            if (page != _page)
            {
                _page = page;
                Show();
            }
        }
    }

    public PagedRows<T> SortBy<TKey>(string column, Func<T, TKey> key)
    {
        _sorts[column] = (rows, descending) => descending ? rows.OrderByDescending(key) : rows.OrderBy(key);
        return this;
    }

    public PagedRows<T> TotalOf(string column, Func<T, Money> amount)
    {
        _money[column] = amount;
        AddUp(column);
        return this;
    }

    public void Sort(string column, bool descending)
    {
        if (!_sorts.TryGetValue(column, out var sort))
        {
            throw new ArgumentException($"The column '{column}' has no sort key.", nameof(column));
        }

        _sorted = (column, descending);
        _all = sort(_all, descending).ToList();
        _page = 1;
        Show();
    }

    /// <summary>Puts other rows in, for example after a filter. The sort stays.</summary>
    public void Replace(IEnumerable<T> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var list = rows.ToList();
        _all = _sorted is var (column, descending) ? _sorts[column](list, descending).ToList() : list;
        _page = 1;

        foreach (var name in _money.Keys)
        {
            AddUp(name);
        }

        Show();
    }

    private void AddUp(string column) =>
        _totals[column] = _all.Aggregate(Money.Zero, (sum, row) => sum + _money[column](row));

    private IReadOnlyList<object> Slice() => _all.Skip((_page - 1) * PageSize).Take(PageSize).ToArray<object>();

    private void Show()
    {
        Rows = Slice();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
