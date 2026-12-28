using ClosedXML.Excel;
using SchoolManager.Application.Attendance;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TEST-149: the Excel files of attendance machines (TASK-059).</summary>
public sealed class PunchSheetsTests
{
    private static byte[] Book(Action<IXLWorksheet> fill)
    {
        using var book = new XLWorkbook();
        fill(book.AddWorksheet("Punches"));
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Days_times_and_IDs_are_read_the_same_way_whatever_Excel_made_of_them()
    {
        var content = Book(sheet =>
        {
            sheet.Cell(1, 1).Value = "User ID";
            sheet.Cell(1, 2).Value = "Date";
            sheet.Cell(1, 3).Value = "Time";
            sheet.Cell(1, 4).Value = "Both";
            sheet.Cell(2, 1).Value = 7;
            sheet.Cell(2, 2).Value = new DateTime(2027, 3, 4);
            sheet.Cell(2, 3).Value = new TimeSpan(8, 5, 3);
            sheet.Cell(2, 4).Value = new DateTime(2027, 3, 4, 14, 30, 0);
            sheet.Cell(4, 1).Value = "007";
            sheet.Cell(4, 2).Value = "04/03/2027";
            sheet.Cell(4, 3).Value = "2:30 PM";
        });

        var table = PunchFileReader.Read("march.xlsx", content, new PunchSheets()).Value;

        Assert.True(table.HasHeadings);
        Assert.Equal(["7", "2027-03-04", "08:05:03", "2027-03-04 14:30:00"], table.Rows[0]);
        Assert.Equal(["007", "04/03/2027", "2:30 PM", ""], table.Rows[1]);
        var read = PunchFileReader.Punches(table, new ColumnMap(true, "User ID", "Date", "Time", null, DateOrder.DayFirst)).Value;
        Assert.Equal([new DateTime(2027, 3, 4, 8, 5, 3), new DateTime(2027, 3, 4, 14, 30, 0)], read.Punches.Select(punch => punch.At));
    }

    [Fact]
    public void A_file_that_is_not_an_Excel_file_or_has_macros_is_refused_with_a_reason()
    {
        var text = PunchFileReader.Read("a.xlsx", "not excel"u8.ToArray(), new PunchSheets());

        Assert.False(text.IsSuccess);
        Assert.Equal(StudentTemplate.NotReadable, text.Error!.Message);
        Assert.False(PunchFileReader.Read("empty.xlsx", Book(_ => { }), new PunchSheets()).IsSuccess);
    }
}
