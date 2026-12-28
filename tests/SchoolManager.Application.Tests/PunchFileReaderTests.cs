using System.Diagnostics;
using System.Text;
using SchoolManager.Application.Attendance;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TEST-149 and TEST-151: reading the files of attendance machines (TASK-059).</summary>
public sealed class PunchFileReaderTests
{
    private static PunchTable Table(string name, string text) =>
        PunchFileReader.Read(name, Encoding.UTF8.GetBytes(text), null).Value;

    private static ColumnMap Map(DateOrder order = DateOrder.DayFirst) => new(true, "User ID", "Date", "Time", null, order);

    // TEST-149: the three ways of writing a date, 12-hour times, blank lines and IDs with leading zeros.
    [Fact]
    public void Dates_in_each_order_twelve_hour_times_blank_lines_and_leading_zeros_are_read()
    {
        var table = Table("march.csv", "User ID,Date,Time\r\n\r\n007,03/04/2026,8:05 AM\r\n\r\n\r\n007,03/04/2026,02:10 PM\r\n12,27/04/2026,08:00:30\r\n");

        var read = PunchFileReader.Punches(table, Map()).Value;

        Assert.Empty(read.Bad);
        Assert.Equal(
            [("007", new DateTime(2026, 4, 3, 8, 5, 0)), ("007", new DateTime(2026, 4, 3, 14, 10, 0)), ("12", new DateTime(2026, 4, 27, 8, 0, 30))],
            read.Punches.Select(punch => (punch.MachineUserId, punch.At)));
        Assert.Equal(DateOrder.DayFirst, PunchFileReader.GuessOrder(table.Rows.Select(row => row[1])));
        Assert.Equal(new DateTime(2026, 3, 4, 8, 5, 0), PunchFileReader.Punches(table, Map(DateOrder.MonthFirst)).Value.Punches[0].At);
        Assert.Equal(["3 April 2026, 8:05 AM", "27 April 2026, 8:00 AM"], PunchFileReader.Samples(read));
    }

    [Fact]
    public void The_order_is_guessed_from_a_day_that_cannot_be_a_month_and_a_year_first_date_is_never_swapped()
    {
        Assert.Equal(DateOrder.MonthFirst, PunchFileReader.GuessOrder(["03/04/2026", "04/25/2026"]));
        Assert.Equal(DateOrder.DayFirst, PunchFileReader.GuessOrder(["03/04/2026"]));

        // A time after the day does not hide it (BUG-369).
        Assert.Equal(DateOrder.MonthFirst, PunchFileReader.GuessOrder(["02/03/2027 08:05", "02/25/2027 08:05"]));
        var iso = Table("x.csv", "User ID,Date,Time\n1,2026-04-03,08:00\n");

        Assert.Equal(new DateTime(2026, 4, 3, 8, 0, 0), PunchFileReader.Punches(iso, Map(DateOrder.MonthFirst)).Value.Punches[0].At);
    }

    [Fact]
    public void A_day_and_time_in_one_cell_and_a_file_with_tabs_and_no_headings_are_read()
    {
        var one = Table("one.txt", "No;When\n5;27/12/2026 08:05:03 AM\n6;27/12/2026 4:30 PM\n");
        var map = new ColumnMap(true, "No", "When", null, null, DateOrder.DayFirst);

        Assert.Equal([new DateTime(2026, 12, 27, 8, 5, 3), new DateTime(2026, 12, 27, 16, 30, 0)], PunchFileReader.Punches(one, map).Value.Punches.Select(punch => punch.At));

        var dat = Table("att.dat", "9\t2026-12-27 08:05:03\t0\t1\n9\t2026-12-27 14:00:00\t1\t1\n");
        var plain = new ColumnMap(false, "Column 1", "Column 2", null, "Column 3", DateOrder.DayFirst);
        var read = PunchFileReader.Punches(dat, plain).Value;

        Assert.False(dat.HasHeadings);
        Assert.Equal(["IN", "OUT"], read.Punches.Select(punch => punch.Direction));

        // A day with no time is not a punch, whichever way the file is read (BUG-365).
        var noTime = Table("att.dat", "007\t2027-03-01\t0\t1\n007\t2027-03-01\t1\t1\n");
        var withoutTime = PunchFileReader.Punches(noTime, new ColumnMap(false, "Column 1", "Column 2", null, "Column 3", DateOrder.DayFirst)).Value;
        Assert.Empty(withoutTime.Punches);
        Assert.Equal(2, withoutTime.Bad.Count);
        Assert.Empty(PunchFileReader.Punches(Table("b.csv", "User ID,Date,Punch\n7,2027-03-01,IN\n"), new ColumnMap(true, "User ID", "Date", null, "Punch", DateOrder.DayFirst)).Value.Punches);

        // The time column is found by what it holds, and an ID with letters in a file with no headings keeps its first row (BUG-379).
        Assert.True(PunchFileReader.HoldsTimes(["08:25:03", "14:00:10"]));
        Assert.False(PunchFileReader.HoldsTimes(["2027-03-01", "14:00:10"]));
        var letters = Table("e.dat", "E001\t2027-03-01 08:25:03\t0\nE001\t2027-03-01 14:00:10\t1\n");
        Assert.False(letters.HasHeadings);
        Assert.Equal(2, letters.Rows.Count);
    }

    [Fact]
    public void A_row_that_cannot_be_read_is_listed_with_its_line_and_the_others_are_read()
    {
        var table = Table("x.csv", "User ID,Date,Time\n1,27/12/2026,08:00\n,27/12/2026,09:00\n2,someday,10:00\n3,27/12/2026,11:00\n");

        var read = PunchFileReader.Punches(table, Map()).Value;

        Assert.Equal(["1", "3"], read.Punches.Select(punch => punch.MachineUserId));
        Assert.Equal([3, 4], read.Bad.Select(row => row.Line));

        // Blank lines above do not move the line number (BUG-375).
        var blanks = PunchFileReader.Punches(Table("y.csv", "User ID,Date,Time\n\n\n1,27/12/2026,08:00\n2,someday,10:00\n"), Map()).Value;
        Assert.Equal([5], blanks.Bad.Select(row => row.Line));
        Assert.False(PunchFileReader.Punches(table, Map() with { IdColumn = "Staff" }).IsSuccess);
    }

    // TEST-151: a heading that suggests a fingerprint or a face is never read.
    [Fact]
    public void Columns_of_fingerprint_or_face_data_are_not_read()
    {
        var table = Table("x.csv", "User ID,Date,Time,Fingerprint Template,Face_Data\n1,27/12/2026,08:00,AAAA,BBBB\n");

        Assert.Equal(["Fingerprint Template", "Face_Data"], table.NotRead);
        Assert.All(table.Rows, row => Assert.Equal(["", ""], row[3..]));
        Assert.False(PunchFileReader.Punches(table, Map() with { TimeColumn = "Fingerprint Template" }).IsSuccess);
        Assert.True(PunchFileReader.IsBodyData("Thumb Impression") && PunchFileReader.IsBodyData("FPData") && PunchFileReader.IsBodyData("Facial"));
        Assert.True(PunchFileReader.IsBodyData("FP template") && PunchFileReader.IsBodyData("Palm") && !PunchFileReader.IsBodyData("Department"));
    }

    [Fact]
    public void An_empty_file_a_wrong_type_and_an_excel_file_without_a_reader_are_refused_with_a_reason()
    {
        Assert.Equal(PunchFileReader.Empty, PunchFileReader.Read("a.csv", [], null).Error!.Message);
        Assert.Equal(PunchFileReader.NotSupported, PunchFileReader.Read("a.pdf", [1], null).Error!.Message);
        Assert.Equal(PunchFileReader.NotReadable, PunchFileReader.Read("a.xlsx", [1], null).Error!.Message);
        Assert.Equal(PunchFileReader.NoRows, PunchFileReader.Read("a.csv", Encoding.UTF8.GetBytes("\n \n"), null).Error!.Message);
    }

    // TEST-151: 100,000 rows.
    [Fact]
    public void A_hundred_thousand_rows_are_read_in_a_few_seconds()
    {
        var text = new StringBuilder("User ID,Date,Time\n");

        for (var row = 0; row < 100_000; row++)
        {
            text.Append(row % 50).Append(',').Append("27/12/2026,").Append(CultureHour(row)).Append('\n');
        }

        var timer = Stopwatch.StartNew();
        var table = PunchFileReader.Read("big.csv", Encoding.UTF8.GetBytes(text.ToString()), null).Value;
        var read = PunchFileReader.Punches(table, Map()).Value;

        Assert.Equal(100_000, read.Punches.Count);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), timer.Elapsed.ToString());
        return;

        static string CultureHour(int row) => $"{row / 60 % 24:00}:{row % 60:00}:{row % 7:00}";
    }
}
