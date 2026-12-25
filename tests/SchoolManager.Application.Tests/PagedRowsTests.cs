using SchoolManager.Application.Common;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Application.Tests;

public sealed class PagedRowsTests
{
    [Fact]
    public void Shows_50_on_a_page_and_stays_inside_the_pages()
    {
        var rows = Rows(120);

        Assert.Equal((3, 50, 1), (rows.PageCount, rows.Rows.Count, rows.Page));
        rows.Page = 9;
        Assert.Equal((3, 20), (rows.Page, rows.Rows.Count));
        rows.Page = 0;
        Assert.Equal(1, rows.Page);
    }

    [Fact]
    public void Sorts_the_whole_list_and_goes_back_to_page_1()
    {
        var rows = Rows(120);
        rows.Page = 2;

        rows.Sort("Fee", descending: true);

        Assert.Equal(1, rows.Page);
        Assert.Equal(120, ((Line)rows.Rows[0]).Number);
    }

    [Fact]
    public void Totals_cover_all_pages_and_follow_new_rows()
    {
        var rows = Rows(120);
        Assert.Equal(Money.FromRupees(7260), rows.Totals["Fee"]);

        rows.Sort("Fee", descending: true);
        rows.Replace([new Line(1), new Line(3), new Line(2)]);

        Assert.Equal(Money.FromRupees(6), rows.Totals["Fee"]);
        Assert.Equal(3, ((Line)rows.Rows[0]).Number);
    }

    // BUG-057
    [Fact]
    public void Other_rows_go_back_to_page_1()
    {
        var rows = Rows(120);
        rows.Page = 3;

        rows.Replace([new Line(1), new Line(2)]);

        Assert.Equal((1, 2), (rows.Page, rows.Rows.Count));
    }

    [Fact]
    public void An_empty_list_has_one_page() => Assert.Equal((1, 0), (Rows(0).PageCount, Rows(0).Rows.Count));

    private static PagedRows<Line> Rows(int count) =>
        new PagedRows<Line>(Enumerable.Range(1, count).Select(i => new Line(i)))
            .SortBy("Fee", line => line.Fee)
            .TotalOf("Fee", line => line.Fee);

    private sealed record Line(int Number)
    {
        public Money Fee => Money.FromRupees(Number);
    }
}
