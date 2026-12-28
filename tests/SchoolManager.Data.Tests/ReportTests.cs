using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-045 part 1: what the Fees and Students reports read and add up (UI-40).</summary>
public sealed class ReportTests : FeeTests
{
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;
    private readonly ReportRepository _store;
    private readonly ReportMaker _reports;

    public ReportTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);
        _store = new ReportRepository(_pc.Database, _clock);
        _reports = new ReportMaker(
            _store, new FeeReportsAction(_store, _receipts, _students, _receipts), new DiscountReportAction(_store),
            new StudentReportsAction(_store, _students),
            new MoneyReportsAction(_store, new DailyBookRepository(_pc.Database, _clock)),
            new AttendanceReportsAction(_store, new AttendanceStore(_pc.Database, _clock)),
            payroll: new PayrollReportsAction(_store, new PayrollRepository(_pc.Database, _clock)));

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // The page offers a list to each role, and nothing to a teacher.
    [Fact]
    public async Task The_page_starts_with_the_years_and_the_classes()
    {
        var start = (await _reports.StartAsync(Accountant)).Value;

        Assert.NotNull(start.Years.CurrentSchool);
        Assert.Contains(start.Sections, section => section is { ClassName: "Nursery", Name: "Q" });
        var teacher = new CurrentUser(73, "Tara", Role.Teacher);
        Assert.Empty(ReportList.For(teacher.Role));
        Assert.Equal(AppErrorKind.Permission, (await _reports.StartAsync(teacher)).Error!.Kind);
    }

    // RULE-16 (BUG-178, BUG-180, BUG-182): what is saved can be seen without a key.
    [Fact]
    public async Task What_is_saved_can_be_seen_without_a_key()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var receipt = await Collect(student, 300);
        var bad = new List<string>();

        foreach (var user in new[] { Head, Accountant })
        {
            var without = user with { Licence = new LicenceGate(() => false) };

            foreach (var kind in Enum.GetValues<ReportKind>())
            {
                var request = new ReportRequest(kind, Day("2026-04-10"));

                if ((await _reports.MakeAsync(user, request)).IsSuccess != (await _reports.MakeAsync(without, request)).IsSuccess)
                {
                    bad.Add($"{user.Role}: report {kind}");
                }
            }

            if (!(await new ReadDiscountsAction(new DiscountRepository(_pc.Database, _clock)).RunAsync(without, student)).IsSuccess)
            {
                bad.Add($"{user.Role}: the discounts of a student");
            }

            var read = (await new ReadReceiptAction(_receipts).RunAsync(without, receipt.Id)).Value;

            if (user.Role == Role.Principal && read.RefundRefusal != RolePermissions.NeedsLicence)
            {
                bad.Add($"{user.Role}: the words beside Refund");
            }
        }

        Assert.Empty(bad);
    }

    // RULE-04: a pending cheque stands apart from the money received.
    [Fact]
    public async Task One_day_shows_its_receipts_and_the_money_by_way_of_paying()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        var cash = await Collect(student, 300);
        await Collect(student, 200, PaymentMode.Upi);
        var waiting = await Collect(student, 250, PaymentMode.Cheque);
        var cleared = await Collect(student, 150, PaymentMode.Cheque);
        Assert.True(_receipts.Clear(cleared.Id, Accountant).IsSuccess);
        var wrong = await Collect(student, 100);
        Assert.True(_receipts.Cancel(wrong.Id, "Mistake", Accountant).IsSuccess);
        On("2026-04-11");
        await Collect(student, 50);

        var table = await Make(ReportKind.DailyCollection, Day("2026-04-10"));

        Assert.Equal(4, table.Rows.Count);
        Assert.Equal([cash.Number, "Asha Rao", "Class 1 Q", "Cash", "Ravi", Rupees(300), null], WithoutClassName(table.Rows[0].Cells));
        Assert.Equal((null, Rupees(250)), (table.Rows[2].Cells[5], (Money?)table.Rows[2].Cells[6]));
        Assert.Equal(waiting.Number, table.Rows[2].Cells[0]);
        Assert.Equal(["Total", null, null, null, null, Rupees(650), Rupees(250)], table.Totals);
        Assert.Equal(
            [("Cash", 300), ("UPI", 200), ("Cheques cleared", 150), ("Received", 650), ("Cheques pending", 250)],
            table.Sums.Select(sum => (sum.Label, sum.Amount.Paise / Money.PaisePerRupee)));
        Assert.Equal([FeeReportsAction.PendingNote, "1 cancelled or bounced receipt is not in this report."], table.Notes);
        Assert.Equal(("Sunrise School", "10 Apr 2026"), (table.Head.School, table.About));
    }

    // The same money must stand in each report of one period, also across 31 March.
    [Fact]
    public async Task Days_and_fee_types_of_a_period_add_up_to_the_same_money()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        var first = await Collect(student, 1500);
        On("2026-05-12");
        await Collect(student, 800);
        await Collect(student, 300, PaymentMode.Cheque);
        On("2026-05-13");
        await Collect(student, 400, PaymentMode.Bank);
        Refund(first.Id, 100);
        On("2027-03-31");
        await Collect(student, 700);
        On("2027-04-01");
        await Collect(student, 800);

        var days = await Make(ReportKind.DailyCollection, Period("2026-04-01", "2026-05-31"));
        var types = await Make(ReportKind.FeeTypes, Period("2026-04-01", "2026-05-31"));

        Assert.Equal([Date("2026-04-10"), Date("2026-05-12"), Date("2026-05-13")], days.Rows.Select(row => row.Cells[0]));
        Assert.Equal([Date("2026-05-12"), 2, Rupees(800), Money.Zero, Money.Zero, Money.Zero, Money.Zero, Rupees(800), Rupees(300)], days.Rows[1].Cells);
        Assert.Equal(["Total", 4L, Rupees(2300), Money.Zero, Money.Zero, Rupees(400), Money.Zero, Rupees(2700), Rupees(300)], days.Totals);
        Assert.Equal((days.Totals[7], days.Totals[8]), (types.Totals[1], types.Totals[3]));
        Assert.Equal(["Tuition", "Exam"], types.Rows.Select(row => row.Cells[0]).Order().Reverse());
        Assert.All(new[] { days, types }, table => Assert.Equal([new ReportSum("Paid back later (refunds)", Rupees(100))], table.Sums));

        var both = await Make(ReportKind.DailyCollection, Period("2027-03-31", "2027-04-01"));
        Assert.Equal((2, Rupees(1500)), (both.Rows.Count, both.Totals[7]));
    }

    [Fact]
    public async Task The_gst_inside_the_money_is_shown()
    {
        await Rate(1800, 0);
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        await Collect(student, 1180);

        var row = Assert.Single((await Make(ReportKind.FeeTypes, Day("2026-04-10"))).Rows);

        Assert.Equal(["Tuition", Rupees(1180), Rupees(180), Money.Zero], row.Cells);
    }

    [Fact]
    public async Task Unpaid_fees_are_those_of_the_unpaid_list()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 700));
        await Admit("2026-04-01");
        await Admit("2026-04-01", section: 12);
        On("2026-05-20");

        var all = await Make(ReportKind.UnpaidFees, Day("2026-05-20"));
        var one = await _reports.MakeAsync(Accountant, new ReportRequest(ReportKind.UnpaidFees, Day("2026-05-20"), ClassId: 2));

        Assert.Equal(_students.ReadUnpaid().Value.Rows.Aggregate(Money.Zero, (sum, row) => sum + row.Total), all.Totals[8]);
        Assert.Equal(Rupees(1400), Assert.Single(one.Value.Rows).Cells[8]);

        // DEC-93: nobody here has left.
        Assert.Equal("Left on", all.Columns[3].Heading);
        Assert.All(all.Rows, row => Assert.Null(row.Cells[3]));
        Assert.EndsWith(", on 20 May 2026", one.Value.About, StringComparison.Ordinal);
        Assert.StartsWith("All classes", all.About, StringComparison.Ordinal);

        var gone = _students.ReadUnpaid().Value.Rows[0].Id;
        var left = await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(gone, _students.Read(gone).Value.RowVersion, Date("2026-05-10"), "Moved to Pune"));
        Assert.True(left.IsSuccess, left.Error?.Message);
        var after = await Make(ReportKind.UnpaidFees, Day("2026-05-20"));
        Assert.Equal(Date("2026-05-10"), Assert.Single(after.Rows, row => row.Cells[3] is not null).Cells[3]);
    }

    // RULE-03: by who approved, on the day it was given, without what was taken back.
    [Fact]
    public async Task Discounts_and_removed_fines_are_added_up_for_each_staff_member()
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute("UPDATE app_setting SET value = CASE key WHEN 'fees.fine_type' THEN 'FIXED' WHEN 'fees.fine_amount_paise' THEN '5000' ELSE '0' END WHERE key LIKE 'fees.fine_%';");
        _pc.Execute("UPDATE app_setting SET value = '100000' WHERE key = 'fees.accountant_limit_paise';");
        On("2026-05-20");
        var discounts = new DiscountRepository(_pc.Database, _clock);
        await Discount(Accountant, discounts, 10, "2026-04-01", "2026-05-31");
        await Discount(Head, discounts, 20, "2026-06-01", "2026-06-30");
        var fine = await new RemoveFineAction(new LateFineRepository(_pc.Database, _clock)).RunAsync(
            Accountant, student, Date("2026-04-10"), Rupees(30), "Ill");
        Assert.True(fine.IsSuccess, fine.Error?.Message);
        On("2026-05-21");
        await Discount(Accountant, discounts, 5, "2026-07-01", "2026-07-31");

        var day = await _reports.MakeAsync(Head, new ReportRequest(ReportKind.Discounts, Day("2026-05-20")));
        // Without a licence key too, as it only shows what is saved (RULE-16).
        var noKey = Head with { Licence = new LicenceGate(() => false) };
        var shown = await _reports.MakeAsync(noKey, new ReportRequest(ReportKind.Discounts, Day("2026-05-20")));
        Assert.True(shown.IsSuccess, shown.Error?.Message);
        var both = await _reports.MakeAsync(Head, new ReportRequest(ReportKind.Discounts, Period("2026-05-20", "2026-05-21")));

        Assert.Equal(
            [["Head", Rupees(200), Money.Zero, Rupees(200)], ["Ravi", Rupees(200), Rupees(30), Rupees(230)]],
            day.Value.Rows.Select(row => row.Cells));
        Assert.Equal(["Total", Rupees(450), Rupees(30), Rupees(480)], both.Value.Totals);

        _pc.Execute("UPDATE charge_adjustment SET reversed_at = '2026-05-21T09:00:00Z', reversed_by = 72 WHERE kind = 'FINE_REMOVED';");
        Assert.Equal(Money.Zero, (await _reports.MakeAsync(Head, new ReportRequest(ReportKind.Discounts, Day("2026-05-20")))).Value.Totals[2]);

        // A changed fee makes the discount again. It still belongs to the day on which it was given.
        On("2026-05-25");
        var asked = await TrySave(null, Plan(1, "Tuition", 2000));
        Assert.True((await TrySave(asked.Value.Unbilled, Plan(1, "Tuition", 2000))).Value.Saved);
        Assert.Equal(1, Number("SELECT min(1, count(*)) FROM charge_adjustment WHERE created_at LIKE '2026-05-25%';"));
        Assert.Empty((await _reports.MakeAsync(Head, new ReportRequest(ReportKind.Discounts, Day("2026-05-25")))).Value.Rows);

        async Task Discount(CurrentUser user, DiscountRepository store, int percent, string from, string to)
        {
            var given = await new AddDiscountAction(store).RunAsync(
                user, new NewDiscount(student, Type("Tuition"), percent * 100, null, Date(from), Date(to), "Help"));
            Assert.True(given.IsSuccess, given.Error?.Message);
        }
    }

    [Fact]
    public async Task Cancelled_receipts_stand_on_the_day_of_the_cancelling()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var saved = await Collect(student, 300);
        await Collect(student, 100);
        On("2026-04-12");
        Assert.True(_receipts.Cancel(saved.Id, "Wrong student", Head).IsSuccess);

        var table = await Make(ReportKind.CancelledReceipts, Day("2026-04-12"));

        Assert.Equal(
            [Date("2026-04-12"), saved.Number, Date("2026-04-10"), "Asha Rao", Rupees(300), "Head", "Wrong student"],
            Assert.Single(table.Rows).Cells.Where((_, at) => at != 4));
        Assert.Equal(Rupees(300), table.Totals[5]);
        Assert.Empty((await Make(ReportKind.CancelledReceipts, Day("2026-04-10"))).Rows);
    }

    [Fact]
    public async Task Cheques_follow_the_period_and_the_status_and_are_added_up_by_status()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var first = await Collect(student, 100, PaymentMode.Cheque);
        await Collect(student, 200, PaymentMode.Cheque);
        await Collect(student, 40);
        Assert.True(_receipts.Bounce(first.Id, "", Accountant).IsSuccess);
        On("2026-04-15");
        await Collect(student, 300, PaymentMode.Cheque);

        var all = await Make(ReportKind.Cheques, Period("2026-04-01", "2026-04-30"));
        var early = await _reports.MakeAsync(
            Accountant, new ReportRequest(ReportKind.Cheques, Day("2026-04-10"), Cheque: ChequeStatus.Pending));

        Assert.Equal(3, all.Rows.Count);
        Assert.Empty(all.Totals);
        Assert.Equal([new("Pending", Rupees(500)), new("Bounced", Rupees(100))], all.Sums);
        Assert.Equal(("Pending cheques", 5, Rupees(200)), (early.Value.Title, early.Value.Rows.Single().Cells[5], (Money)early.Value.Rows[0].Cells[6]!));
    }

    [Fact]
    public async Task Students_who_joined_left_or_have_a_birthday()
    {
        var early = await Admit("2026-04-01", born: "2016-05-31");
        var late = await Admit("2026-06-15", born: "2015-05-02");
        await Admit("2026-06-15", born: "2016-02-29");
        _pc.Execute($"UPDATE student SET name_hindi = 'आशा राव', full_name = 'Asha Early' WHERE id = {early};");
        On("2026-06-20");
        var left = await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(late, _students.Read(late).Value.RowVersion, Date("2026-06-18"), "Moved to Pune"));
        Assert.True(left.IsSuccess, left.Error?.Message);

        Assert.Equal(2, (await Make(ReportKind.Admissions, Day("2026-06-15"))).Rows.Count);
        var gone = Assert.Single((await Make(ReportKind.Left, Period("2026-06-01", "2026-06-30"))).Rows).Cells;
        Assert.Equal((Date("2026-06-18"), "Moved to Pune"), ((DateOnly)gone[0]!, gone[7]));

        // Who left has no birthday here. May has passed, so the age is that of next May.
        var may = (await _reports.MakeAsync(Accountant, new ReportRequest(ReportKind.Birthdays, Day("2026-06-20"), Month: 5))).Value;
        var one = may.Rows.Single(row => (string)row.Cells[1]! == "Asha Early").Cells;
        Assert.Equal(("31 May", "आशा राव", 11, "May 2027"), (one[0], one[2], one[4], may.About));
        Assert.DoesNotContain(may.Rows, row => row.Cells[0] is "2 May");
        var february = (await _reports.MakeAsync(Accountant, new ReportRequest(ReportKind.Birthdays, Day("2026-06-20"), Month: 2))).Value;
        Assert.Contains(february.Rows, row => row.Cells[0] is "29 Feb");
    }

    // TEST-245
    [Fact]
    public async Task The_students_list_is_exported_with_its_filter_and_without_fees()
    {
        await Save(Plan(1, "Tuition", 1000));
        var first = await Admit("2026-04-01");
        var second = await Admit("2026-04-01");
        await Admit("2026-04-01", section: 12);
        var filter = new StudentFilter(ClassId: 1, SectionId: 11);
        var action = new StudentReportsAction(_store, _students);

        foreach (var role in new[] { Role.Principal, Role.AdmissionClerk })
        {
            var table = (await action.ListAsync(new CurrentUser(1, "Test", role), filter, [second, first])).Value;

            Assert.Equal(
                new[] { second, first }.Select(id => _students.Read(id).Value.AdmissionNo), table.Rows.Select(row => row.Cells[2]));
            Assert.EndsWith(" Q", table.About, StringComparison.Ordinal);
            Assert.DoesNotContain(table.Rows.SelectMany(row => row.Cells), cell => cell is Money);
            Assert.Equal(["Class", "Roll no.", "Admission no.", "Student", "Name in Hindi", "Parent", "Phone"], table.Columns.Select(column => column.Heading));
        }

        foreach (var role in new[] { Role.Receptionist, Role.Teacher })
        {
            var refused = await action.ListAsync(new CurrentUser(1, "Test", role), filter, []);
            Assert.Equal(AppErrorKind.Permission, refused.Error?.Kind);
        }

        var all = (await action.ListAsync(Head, new StudentFilter(Status: null, Text: " asha "), [])).Value;
        Assert.Equal(("All classes, Active and left, \"asha\"", 8), (all.About, all.Columns.Count));
    }

    [Fact]
    public async Task The_receipts_list_is_exported_with_its_filter_and_its_total()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var first = await Collect(student, 300);
        var second = await Collect(student, 200, PaymentMode.Upi);
        var wrong = await Collect(student, 100);
        Assert.True(_receipts.Cancel(wrong.Id, "Mistake", Accountant).IsSuccess);

        var all = (await _reports.Fees.ReceiptsAsync(Accountant, new ReceiptFilter(null, null), [second.Id, wrong.Id, first.Id])).Value;
        var upi = (await _reports.Fees.ReceiptsAsync(
            Accountant, new ReceiptFilter(Date("2026-04-10"), Date("2026-04-10"), PaymentMode.Upi), [])).Value;

        Assert.Equal([second.Number, wrong.Number, first.Number], all.Rows.Take(3).Select(row => row.Cells[0]));
        Assert.Equal([FeeReportsAction.NotCounted], all.Notes);
        Assert.Equal((Rupees(200), "10 Apr 2026, Paid by UPI"), ((Money)upi.Totals[7]!, upi.About));

        var day = (await _reports.Fees.ReceiptsAsync(Accountant, new ReceiptFilter(Date("2026-04-10"), null), [])).Value;
        Assert.Equal(_receipts.List(new ReceiptFilter(Date("2026-04-10"), null)).Value.Rows
            .Where(row => row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending)
            .Aggregate(Money.Zero, (sum, row) => sum + row.Total), day.Totals[7]);
    }

    [Theory]
    [InlineData(Role.Principal, 19)]
    [InlineData(Role.Accountant, 14)]
    [InlineData(Role.Admin, 8)]
    [InlineData(Role.AdmissionClerk, 4)]
    [InlineData(Role.Receptionist, 0)]
    [InlineData(Role.Teacher, 0)]
    public async Task Each_role_makes_exactly_the_reports_it_sees(Role role, int count)
    {
        var user = new CurrentUser(1, "Test", role);
        var seen = ReportList.For(role).Select(report => report.Kind).ToList();
        Assert.Equal(count, seen.Count);

        // The exam reports need a section and an exam, so ExamReportsTests makes them.
        foreach (var kind in Enum.GetValues<ReportKind>().Where(kind => kind is not (ReportKind.ClassResults or ReportKind.SubjectAverages)))
        {
            var made = await _reports.MakeAsync(user, new ReportRequest(kind, Day("2026-04-01")));
            Assert.True(seen.Contains(kind) == made.IsSuccess, $"{role}: {kind}");
        }
    }

    [Fact]
    public async Task The_years_are_offered_by_name_and_wrong_dates_are_refused()
    {
        var years = _store.Years().Value;

        Assert.Contains("Financial year 2026-27 (1 Apr 2026 to 31 Mar 2027)", years.Financial.Select(year => year.Words));
        Assert.Equal((Date("2026-04-01"), Date("2027-03-31")), (years.CurrentSchool!.From, years.CurrentSchool.To));
        Assert.StartsWith("School year ", years.CurrentSchool.Name, StringComparison.Ordinal);
        Assert.Equal(new ReportPeriod(Date("2028-02-01"), Date("2028-02-29")), ReportPeriod.Month(Date("2028-02-10")));

        var made = await _reports.MakeAsync(Head, new ReportRequest(ReportKind.DailyCollection, Period("2026-04-02", "2026-04-01")));
        Assert.Equal(ReadReceiptsAction.WrongDates, made.Error?.Message);
    }

    // TEST-119: a number on Home is the number of the list it opens. A pending cheque is not received.
    [Fact]
    public async Task Home_adds_up_to_the_lists_it_opens()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        await Collect(student, 100);
        On("2026-04-11");
        await Collect(student, 300);
        await Collect(student, 250, PaymentMode.Cheque);
        var wrong = await Collect(student, 100);
        Assert.True(_receipts.Cancel(wrong.Id, "Typed twice", Head).IsSuccess);
        var home = new ReadMoneyHomeAction(_receipts, _receipts, _students, Book(), _clock);

        var seen = (await home.RunAsync(Accountant)).Value;

        Assert.Equal((Rupees(300), Rupees(400)), (seen.Collected, seen.Month));
        Assert.Equal((14, Rupees(100), Rupees(300)), (seen.Days.Count, seen.Days[^2].Received, seen.Days[^1].Received));
        var today = await Make(ReportKind.DailyCollection, Day("2026-04-11"));
        Assert.Equal(seen.Collected, Assert.Single(today.Sums, sum => sum.Label == "Received").Amount);
        var waiting = _receipts.List(new ChequeFilter(ChequeStatus.Pending)).Value.Rows;
        Assert.Equal(
            (waiting.Count, waiting.Aggregate(Money.Zero, (sum, row) => sum + row.Amount)), (seen.ChequesWaiting, seen.ChequesValue));
        Assert.Contains(waiting, row => row.Amount == Rupees(250));
        Assert.Equal(_students.ReadUnpaid().Value.Rows.Aggregate(Money.Zero, (sum, row) => sum + row.Total), seen.Unpaid);
        Assert.Equal(3, seen.Receipts.Count);
        // UI-05 shows the time of day of each receipt.
        Assert.All(seen.Receipts, row => Assert.Equal(_clock.UtcNow, row.MadeAt));
        var teacher = new CurrentUser(73, "Tara", Role.Teacher);
        Assert.Equal(AppErrorKind.Permission, (await home.RunAsync(teacher)).Error!.Kind);
    }

    // UI-05 and UI-06: the cash in hand, the days that were not counted and the counts with a gap.
    [Fact]
    public async Task Home_shows_the_cash_in_hand_and_the_days_to_look_at()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        await Collect(student, 100);
        On("2026-04-11");
        await Collect(student, 50, PaymentMode.Upi);
        On("2026-04-12");
        await Collect(student, 200);
        On("2026-04-13");
        await Collect(student, 300);
        var home = new ReadMoneyHomeAction(_receipts, _receipts, _students, Book(), _clock);

        var seen = (await home.RunAsync(Accountant)).Value;

        // A day with no cash is not one to count, and today is not over.
        Assert.Equal(Rupees(600), seen.CashInHand);
        Assert.Equal([new CashDayFlag(Date("2026-04-12"), null), new CashDayFlag(Date("2026-04-10"), null)], seen.CashDays);

        // A later count has checked the earlier days. A count with a gap is shown.
        Assert.True(Book().CloseDay(new NewCount(Date("2026-04-12"), Rupees(290), "Short"), Accountant).IsSuccess);
        seen = (await home.RunAsync(Head)).Value;
        Assert.Equal([new CashDayFlag(Date("2026-04-12"), Money.Zero - Rupees(10))], seen.CashDays);
        Assert.Equal((Rupees(590), Book().Read(Date("2026-04-13"), Head).Value.Expected), (seen.CashInHand, seen.CashInHand));

        // Once today is counted, what was counted is in hand.
        Assert.True(Book().CloseDay(new NewCount(Date("2026-04-13"), Rupees(580), "Short"), Accountant).IsSuccess);
        Assert.Equal(Rupees(580), (await home.RunAsync(Head)).Value.CashInHand);

        // A reopened count is no count.
        Assert.True(Book().ReopenDay(Date("2026-04-13"), "Counted again", Head).IsSuccess);
        Assert.True(Book().ReopenDay(Date("2026-04-12"), "Counted again", Head).IsSuccess);
        Assert.Equal(2, (await home.RunAsync(Head)).Value.CashDays.Count);

        // Cancelling moves the cash again, on the day of the cancelling.
        On("2026-04-14");
        var late = await Collect(student, 40);
        On("2026-04-15");
        Assert.True(_receipts.Cancel(late.Id, "Typed twice", Head).IsSuccess);
        On("2026-04-16");
        Assert.Equal(
            ["2026-04-15", "2026-04-14", "2026-04-13", "2026-04-12", "2026-04-10"],
            (await home.RunAsync(Head)).Value.CashDays.Select(flag => flag.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    // BUG-204: it reads inside the lock that a save waits for, so it must stay short in a school that never counts.
    [Fact]
    public async Task The_days_to_count_are_found_quickly_among_many_receipts()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var receipt = await Collect(student, 100);
        _pc.Execute($"""
            WITH RECURSIVE n(at) AS (SELECT 1 UNION ALL SELECT at + 1 FROM n WHERE at < 60000)
            INSERT INTO receipt (receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, print_snapshot_json, request_id, created_at, created_by)
            SELECT 'BULK-' || at, financial_year_id, academic_year_id, student_id, date('2026-04-23', '-' || (at % 365) || ' days'),
                total_paise, balance_after_paise, mode, split_mode, print_snapshot_json, 'bulk-' || at, created_at, created_by
            FROM receipt, n WHERE id = {receipt.Id};
            """);
        On("2026-04-23");
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var days = Book().CashDays(Date("2026-04-10"), Head).Value;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"It took {watch.Elapsed.TotalSeconds:0.0} seconds.");
        Assert.Equal(13, days.Count);
    }

    // UI-08: the last admissions, the newest first.
    [Fact]
    public async Task The_clerk_sees_the_last_ten_admissions()
    {
        await Save(Plan(1, "Tuition", 1000));

        for (var day = 1; day <= 11; day++)
        {
            await Admit($"2026-04-{day:00}");
        }

        On("2026-04-20");
        var home = new ReadAdmissionsHomeAction(_store);

        var seen = (await home.RunAsync(new CurrentUser(74, "Cara", Role.AdmissionClerk))).Value;

        Assert.Equal((10, Date("2026-04-11"), Date("2026-04-02")), (seen.Count, seen[0].On, seen[^1].On));
        Assert.Equal(AppErrorKind.Permission, (await home.RunAsync(Accountant)).Error!.Kind);

        // BUG-196: saved data can be viewed without a licence key (RULE-16).
        var noKey = new CurrentUser(74, "Cara", Role.AdmissionClerk) { Licence = new LicenceGate(() => false) };
        Assert.Equal(10, (await home.RunAsync(noKey)).Value.Count);
    }

    // BUG-192: on a busy day the last ones entered are shown, not the last names of the alphabet.
    [Fact]
    public async Task The_clerk_sees_the_students_admitted_last_on_one_day()
    {
        await Save(Plan(1, "Tuition", 1000));

        for (var at = 0; at < 15; at++)
        {
            var student = await Admit("2026-04-01");
            _pc.Execute($"UPDATE student SET full_name = '{(char)('Z' - at)} Child' WHERE id = {student};");
        }

        On("2026-04-20");

        var seen = (await new ReadAdmissionsHomeAction(_store).RunAsync(Head)).Value;

        Assert.Equal(Enumerable.Range(0, 10).Select(back => $"{(char)('L' + back)} Child"), seen.Select(row => row.Name));
    }

    private DailyBookRepository Book() => new(_pc.Database, _clock);

    private async Task<ReportTable> Make(ReportKind kind, ReportPeriod period)
    {
        var made = await _reports.MakeAsync(Accountant, new ReportRequest(kind, period));
        Assert.True(made.IsSuccess, made.Error?.Message);
        return made.Value;
    }

    // The test school names its classes itself.
    private static IEnumerable<object?> WithoutClassName(IReadOnlyList<object?> cells) =>
        cells.Select((cell, at) => at == 2 ? "Class 1 Q" : cell);

    // TEST-121, with the three lines of DEC-94.
    [Fact]
    public async Task The_daily_collection_agrees_with_the_daily_book()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        var cash = await Collect(student, 4000);
        await Collect(student, 2000, PaymentMode.Upi);
        await Collect(student, 1500, PaymentMode.Card);
        await Collect(student, 1000, PaymentMode.Bank);
        var wrong = await Collect(student, 700, PaymentMode.Upi);
        Assert.True(_receipts.Cancel(wrong.Id, "Mistake", Accountant).IsSuccess);
        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, cash.Id)).Value.Lines.Single().ReceiptLineId;
        Assert.True((await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), cash.Id, [new(line, Rupees(500))], PaymentMode.Bank, "Left the bus"))).IsSuccess);
        await Spend(Rupees(300), PaymentMode.Upi);

        var collection = await Make(ReportKind.DailyCollection, Day("2026-04-10"));
        var book = await Make(ReportKind.DailyBook, Day("2026-04-10"));

        Assert.Equal(Sum(collection, "Cash"), Sum(book, "Cash in"));
        Assert.Equal(Sum(collection, "UPI"), Sum(book, "UPI received"));
        Assert.Equal(Sum(collection, "Card"), Sum(book, "Card received"));
        Assert.Equal(Sum(collection, "Bank"), Sum(book, "Bank received"));
        Assert.Equal((Rupees(300), Rupees(1700)), (Sum(book, "UPI paid out"), Sum(book, "UPI net")));
        Assert.Equal((Rupees(500), Rupees(500)), (Sum(book, "Bank paid out"), Sum(book, "Bank net")));
    }

    [Fact]
    public async Task The_daily_book_of_a_period_has_one_row_for_each_busy_day()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        await Collect(student, 1000);
        On("2026-04-13");
        await Spend(Rupees(300), PaymentMode.Cash);
        Assert.True((await new CloseDayAction(new DailyBookRepository(_pc.Database, _clock), _clock)
            .RunAsync(Accountant, new NewCount(Date("2026-04-13"), Rupees(650), "Short"))).IsSuccess);
        On("2026-04-20");

        var table = await Make(ReportKind.DailyBook, Period("2026-04-01", "2026-04-20"));

        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(
            [Date("2026-04-10"), Money.Zero, Rupees(1000), Money.Zero, Rupees(1000), null, null, Money.Zero, Money.Zero, Money.Zero],
            table.Rows[0].Cells);
        Assert.Equal(
            [Date("2026-04-13"), Rupees(1000), Money.Zero, Rupees(300), Rupees(700), Rupees(650), Rupees(-50), Money.Zero, Money.Zero, Money.Zero],
            table.Rows[1].Cells);
        Assert.Empty((await Make(ReportKind.DailyBook, Period("2026-05-01", "2026-05-31"))).Rows);

        // One day is shown also when nothing happened on it.
        var quiet = await Make(ReportKind.DailyBook, Day("2026-04-15"));
        Assert.Empty(quiet.Rows);
        Assert.Contains(new ReportSum("Opening cash", Rupees(650)), quiet.Sums);
    }

    // DEC-100: a cash receipt cancelled the same day is left out of the collection, and is in and out of the book.
    [Fact]
    public async Task Cash_cancelled_the_same_day_is_in_and_out_of_the_daily_book_only()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        await Collect(student, 4000);
        var wrong = await Collect(student, 700);
        Assert.True(_receipts.Cancel(wrong.Id, "Mistake", Head).IsSuccess);

        var collection = await Make(ReportKind.DailyCollection, Day("2026-04-10"));
        var book = await Make(ReportKind.DailyBook, Day("2026-04-10"));

        Assert.Equal((Rupees(4700), Rupees(700)), (Sum(book, "Cash in"), Sum(book, "Cash out")));
        Assert.Equal(Sum(book, "Cash in") - Rupees(700), Sum(collection, "Cash"));
    }

    // DEC-100: a cheque is on the date of its receipt in the collection, and on the day it cleared in the book.
    [Fact]
    public async Task A_cheque_is_on_different_days_in_the_two_reports()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-12");
        await Collect(student, 100);
        var cheque = await Collect(student, 250, PaymentMode.Cheque);
        On("2026-04-15");
        Assert.True((await new ClearChequeAction(_receipts).RunAsync(Accountant, cheque.Id)).IsSuccess);

        var collection = await Make(ReportKind.DailyCollection, Day("2026-04-12"));
        var book = await Make(ReportKind.DailyBook, Day("2026-04-12"));

        Assert.Equal((Rupees(350), Rupees(250)), (Sum(collection, "Received"), Sum(collection, "Cheques cleared")));
        Assert.Equal(
            (Rupees(100), Money.Zero, Rupees(250)),
            (Sum(book, "Cash in"), Sum(book, "Cheques cleared"), Sum(book, "Cheques pending (not received yet)")));
        Assert.Empty((await Make(ReportKind.DailyCollection, Day("2026-04-15"))).Rows);
        Assert.Equal(Rupees(250), Sum(await Make(ReportKind.DailyBook, Day("2026-04-15")), "Cheques cleared"));
    }

    // DEC-100: the daily book never changes a day that has passed, so a later cancelling leaves them apart (RULE-28).
    [Fact]
    public async Task A_receipt_cancelled_later_stays_in_the_daily_book_of_its_day()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        await Collect(student, 4000);
        var later = await Collect(student, 90, PaymentMode.Upi);
        On("2026-04-11");
        Assert.True(_receipts.Cancel(later.Id, "Mistake", Head).IsSuccess);

        var collection = await Make(ReportKind.DailyCollection, Day("2026-04-10"));
        var book = await Make(ReportKind.DailyBook, Day("2026-04-10"));

        Assert.DoesNotContain(collection.Sums, sum => sum.Label == "UPI" && sum.Amount != Money.Zero);
        Assert.Equal(Rupees(90), Sum(book, "UPI received"));
    }

    // BUG-215: a period shows every day that the one-day report has something for, with the same numbers.
    [Fact]
    public async Task A_period_is_the_same_as_its_days_one_by_one()
    {
        var student = await Student(("Tuition", 20000));
        var book = new DailyBookRepository(_pc.Database, _clock);
        On("2026-04-10");
        var cancelled = await Collect(student, 700);
        var cheque = await Collect(student, 400, PaymentMode.Cheque);
        await Collect(student, 500, PaymentMode.Upi);
        await Spend(Rupees(300), PaymentMode.Upi);
        await Spend(Rupees(120), PaymentMode.Cash);
        Assert.True((await new AddCashMovementAction(book).RunAsync(Accountant, new NewCashMovement(MovementKind.Added, Rupees(1000)))).IsSuccess);

        // A day with only a cancelled receipt, one with only a cleared cheque and one that was only counted.
        On("2026-04-12");
        Assert.True(_receipts.Cancel(cancelled.Id, "Mistake", Head).IsSuccess);
        On("2026-04-14");
        Assert.True((await new ClearChequeAction(_receipts).RunAsync(Accountant, cheque.Id)).IsSuccess);
        On("2026-04-16");
        var expected = book.Read(_clock.Today, Head).Value.Expected;
        Assert.True((await new CloseDayAction(book, _clock).RunAsync(Accountant, new NewCount(_clock.Today, expected - Rupees(10), "Counted twice"))).IsSuccess);
        On("2026-04-18");
        await Collect(student, 50);
        On("2026-04-20");

        var days = book.ReadDays(Date("2026-04-01"), Date("2026-04-20"), Head).Value;

        Assert.Equal(
            ["2026-04-10", "2026-04-12", "2026-04-14", "2026-04-16", "2026-04-18"],
            days.Select(day => day.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        Assert.All(days, day =>
        {
            var alone = book.Read(day.Date, Head).Value;
            Assert.Equal(
                (alone.Opening, alone.CashIn, alone.CashOut, alone.Expected, alone.Upi, alone.ClearedCheques, alone.Count),
                (day.Opening, day.CashIn, day.CashOut, day.Expected, day.Upi, day.ClearedCheques, day.Count));
            Assert.Equal(alone.Entries, day.Entries);
        });

        // The columns and lines of one day (BUG-215), and no line for a gap that is not there (BUG-217).
        var first = await Make(ReportKind.DailyBook, Day("2026-04-10"));
        Assert.Equal((Rupees(1000), null), (first.Rows[^1].Cells[3], first.Rows[^1].Cells[4]));
        Assert.Equal((Rupees(500), Rupees(300), Rupees(200)), (Sum(first, "UPI received"), Sum(first, "UPI paid out"), Sum(first, "UPI net")));
        var counted = await Make(ReportKind.DailyBook, Day("2026-04-16"));
        Assert.Equal(Rupees(10), Sum(counted, "Short"));
        Assert.Equal(["Note on the count: Counted twice"], counted.Notes);

        // The rows of the period report itself: a short count, and the next day opens with the cash that was counted.
        var period = await Make(ReportKind.DailyBook, Period("2026-04-01", "2026-04-20"));
        Assert.Equal(5, period.Rows.Count);
        Assert.Equal([Date("2026-04-10"), Money.Zero, Rupees(1700), Rupees(120), Rupees(1580), null, null, Rupees(200), Money.Zero, Money.Zero], period.Rows[0].Cells);
        Assert.Equal([Date("2026-04-12"), Rupees(1580), Money.Zero, Rupees(700), Rupees(880), null, null, Money.Zero, Money.Zero, Money.Zero], period.Rows[1].Cells);
        Assert.Equal([Date("2026-04-14"), Rupees(880), Money.Zero, Money.Zero, Rupees(880), null, null, Money.Zero, Money.Zero, Money.Zero], period.Rows[2].Cells);
        Assert.Equal([Date("2026-04-16"), Rupees(880), Money.Zero, Money.Zero, Rupees(880), Rupees(870), Rupees(-10), Money.Zero, Money.Zero, Money.Zero], period.Rows[3].Cells);
        Assert.Equal([Date("2026-04-18"), Rupees(870), Rupees(50), Money.Zero, Rupees(920), null, null, Money.Zero, Money.Zero, Money.Zero], period.Rows[4].Cells);

        await RightCountHasNoGapLine(student, book);
    }

    private async Task RightCountHasNoGapLine(long student, DailyBookRepository book)
    {
        On("2026-04-21");
        await Collect(student, 25);
        var expected = book.Read(_clock.Today, Head).Value.Expected;
        Assert.True((await new CloseDayAction(book, _clock).RunAsync(Accountant, new NewCount(_clock.Today, expected))).IsSuccess);

        var counted = await Make(ReportKind.DailyBook, Day("2026-04-21"));

        Assert.DoesNotContain(counted.Sums, sum => sum.Label is "Short" or "Extra");
    }

    [Theory]
    [InlineData(-10, "Short")]
    [InlineData(10, "Extra")]
    public async Task A_count_with_a_gap_says_which_way_it_is(long gap, string label)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        await Collect(student, 100);
        Assert.True((await new CloseDayAction(new DailyBookRepository(_pc.Database, _clock), _clock)
            .RunAsync(Accountant, new NewCount(_clock.Today, Rupees(100 + gap), "Counted twice"))).IsSuccess);

        var table = await Make(ReportKind.DailyBook, Day("2026-04-10"));

        Assert.Equal(Rupees(10), Sum(table, label));
        Assert.Single(table.Sums, sum => sum.Label is "Short" or "Extra");
    }

    // BUG-213: a year of a large school is ready quickly, and it does not wait for, or hold up, a save.
    [Fact]
    public async Task The_daily_book_of_a_year_is_quick_and_does_not_block_saving()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var receipt = await Collect(student, 100);
        _pc.Execute($"""
            WITH RECURSIVE n(at) AS (SELECT 1 UNION ALL SELECT at + 1 FROM n WHERE at < 40000)
            INSERT INTO receipt (receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, print_snapshot_json, request_id, created_at, created_by)
            SELECT 'BULK-' || at, financial_year_id, academic_year_id, student_id, date('2027-03-31', '-' || (at % 300) || ' days'),
                total_paise, balance_after_paise, mode, split_mode, print_snapshot_json, 'bulk-' || at, created_at, created_by
            FROM receipt, n WHERE id = {receipt.Id};
            """);
        On("2027-03-31");

        // Somebody is in the middle of saving.
        using var saving = new UnitOfWork(_pc.Database, _clock);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var days = new DailyBookRepository(_pc.Database, _clock).ReadDays(Date("2026-04-01"), Date("2027-03-31"), Head);

        Assert.True(days.IsSuccess, days.Error?.Message);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"It took {watch.Elapsed.TotalSeconds:0.0} seconds.");
        Assert.Equal(301, days.Value.Count);
        saving.Dispose();
        // The same as for that day alone, which adds up the whole year for its opening.
        Assert.Equal(new DailyBookRepository(_pc.Database, _clock).Read(Date("2027-03-31"), Head).Value.Expected, days.Value[^1].Expected);
    }

    [Fact]
    public async Task Expenses_add_up_by_category_and_a_cancelled_one_does_not_count()
    {
        On("2026-04-10");
        await Spend(Rupees(800), PaymentMode.Cash);
        await Spend(Rupees(200), PaymentMode.Upi);
        await Spend(Rupees(90), PaymentMode.Cash, category: 1);
        var wrong = await Spend(Rupees(50), PaymentMode.Cash);
        var book = new DailyBookRepository(_pc.Database, _clock);
        Assert.True((await new CancelExpenseAction(book).RunAsync(Head, wrong, "Typed twice")).IsSuccess);
        var names = book.Categories().Value;

        var table = await Make(ReportKind.Expenses, Day("2026-04-10"));

        Assert.Equal(4, table.Rows.Count);
        Assert.Equal(Rupees(1090), table.Totals[^1]);
        Assert.Equal(
            new[] { (names[0].Name, Rupees(1000)), (names[1].Name, Rupees(90)) }.OrderBy(sum => sum.Item1, StringComparer.OrdinalIgnoreCase),
            table.Sums.Select(sum => (sum.Label, sum.Amount)));
        Assert.Equal([MoneyReportsAction.CancelledNote], table.Notes);
    }

    [Fact]
    public async Task Refunds_are_listed_by_the_day_they_were_paid()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var receipt = await Collect(student, 300);
        On("2026-04-12");
        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, receipt.Id)).Value.Lines.Single().ReceiptLineId;
        Assert.True((await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line, Rupees(100))], PaymentMode.Cash, "Left the bus"))).IsSuccess);

        var row = Assert.Single((await Make(ReportKind.Refunds, Day("2026-04-12"))).Rows);

        Assert.Equal(
            [Date("2026-04-12"), "2026-27/R-0001", receipt.Number, "Asha Rao", "Cash", "Head", "Left the bus", Rupees(100)],
            row.Cells.Where((_, at) => at != 4));
        Assert.Empty((await Make(ReportKind.Refunds, Day("2026-04-10"))).Rows);
    }

    private async Task<long> Spend(Money amount, PaymentMode mode, int category = 0)
    {
        var book = new DailyBookRepository(_pc.Database, _clock);
        var saved = await new AddExpenseAction(book, _clock).RunAsync(
            Accountant, new NewExpense(_clock.Today, book.Categories().Value[category].Id, "Power company", amount, mode));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value.Id;
    }

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private async Task<SavedReceipt> Collect(long student, long rupees, PaymentMode mode = PaymentMode.Cash)
    {
        var payment = new Payment(student, Rupees(rupees), _clock.Today);
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        var saved = await new CollectFeeAction(_receipts).RunAsync(
            Accountant, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    private void Refund(long receipt, long rupees)
    {
        _pc.Execute($$"""INSERT INTO refund (id, voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reason, approved_by, print_snapshot_json, request_id, created_at, created_by) SELECT 900, 'R-1', financial_year_id, id, receipt_date, {{rupees * 100}}, 'CASH', 'Left the bus', 72, '{}', 'refund-900', '2026-04-10T06:00:00Z', 72 FROM receipt WHERE id = {{receipt}};""");
        _pc.Execute($"INSERT INTO refund_line (refund_id, receipt_line_id, amount_paise, effect) SELECT 900, id, {rupees * 100}, 'DUE_AGAIN' FROM receipt_line WHERE receipt_id = {receipt} LIMIT 1;");
    }

    private static Money Sum(ReportTable table, string label) => table.Sums.Single(sum => sum.Label == label).Amount;

    private static ReportPeriod Day(string day) => new(Date(day), Date(day));

    private static ReportPeriod Period(string from, string to) => new(Date(from), Date(to));

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);
}
