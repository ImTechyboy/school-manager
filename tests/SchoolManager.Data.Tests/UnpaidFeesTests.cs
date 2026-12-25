using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-104 and the rules of TASK-037. Today is 24 December, and the fine is 10 rupees a day after 5 days.</summary>
public sealed class UnpaidFeesTests : IDisposable
{
    private const string By = "'2026-04-01T09:00:00Z', 1";
    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly DecemberClock _clock = new();
    private readonly StudentRepository _students;
    private int _next = 700;

    // Sections 31 and 32 are Class 1's and Class 2's.
    public UnpaidFeesTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (31, 1, 1, 'Q', {By}), (32, 1, 2, 'Q', {By});");
        Rules("DAILY", 10);
        _students = new StudentRepository(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    // TEST-104
    [Fact]
    public async Task The_list_total_is_the_sum_of_every_students_fees_tab()
    {
        // A fee and a bus fee of one date, with a fine that no receipt has saved yet.
        var growing = Student("Asha", 31);
        Charge(growing, "2026-12-10", 1000);
        Charge(growing, "2026-12-10", 500, "TRANSPORT", "TRANSPORT");
        Charge(growing, "2027-01-10", 1000);

        // A fine that was saved at 50 four days ago, with 20 paid and 10 removed.
        var part = Student("Binu", 32);
        var fee = Charge(part, "2026-12-10", 1000);
        Pay(part, fee, 400, "2026-12-20");
        var fine = Charge(part, "2026-12-10", 50, "LATE_FINE", "LATE_FINE");
        _pc.Execute($"UPDATE charge SET fine_as_of = '2026-12-20', adjusted_paise = 1000 WHERE id = {fine};");
        Pay(part, fine, 20, "2026-12-20");

        // The fees are paid and the fine is not, so it no longer grows.
        var onlyFine = Student("Chand", 32);
        Pay(onlyFine, Charge(onlyFine, "2026-12-10", 1000), 1000, "2026-12-20");
        _pc.Execute($"UPDATE charge SET fine_as_of = '2026-12-20' WHERE id = {Charge(onlyFine, "2026-12-10", 50, "LATE_FINE", "LATE_FINE")};");

        // These two never earn a fine. The student has left.
        var left = Student("Dev", 31);
        Charge(left, "2026-03-31", 5000, "PREVIOUS_DUES", "PREVIOUS_DUES");
        Charge(left, "2026-12-01", 200, "BOUNCE", "BOUNCE_CHARGE");
        _pc.Execute($"UPDATE student SET status = 'LEFT', left_on = '2026-12-05', left_reason = 'Moved' WHERE id = {left};");

        var today = Student("Esha", 31);
        Charge(today, "2026-12-24", 300);

        // Nothing is due from these three.
        var paid = Student("Farah", 31);
        Pay(paid, Charge(paid, "2026-12-10", 1000), 1000, "2026-12-12");
        Charge(Student("Gita", 31), "2027-01-10", 1000);
        var cancelled = Student("Hari", 31);
        _pc.Execute($"UPDATE charge SET cancelled_at = '2026-12-01T00:00:00Z', cancelled_by = 1, cancel_reason = 'Left school' WHERE id = {Charge(cancelled, "2026-12-10", 1000)};");

        var list = (await new ReadUnpaidFeesAction(_students).RunAsync(Principal)).Value;
        var mine = list.Rows.Where(row => row.ClassName.EndsWith('Q')).ToList();

        Assert.Equal(["Asha", "Dev", "Esha", "Binu", "Chand"], mine.Select(row => row.Name));
        Assert.Equal([1590, 5200, 300, 660, 50], mine.Select(row => row.Total.Paise / 100));
        Assert.Equal([14, 268, 0, 14, 14], mine.Select(row => row.DaysLate));
        Assert.Equal(new DateOnly(2026, 3, 31), mine[1].OldestDue);
        Assert.Equal([false, true, false, false, false], mine.Select(row => row.HasLeft));
        Assert.Equal([null, new DateOnly(2026, 12, 5), null, null, null], mine.Select(row => row.LeftOn));
        Assert.Equal("Sunrise School", list.School.Name);

        var tabs = _pc.Read<string>("SELECT group_concat(id) FROM student;").Split(',').Select(long.Parse)
            .ToDictionary(id => id, id => DueNow(MoneyOf(id)));
        Assert.All(tabs, tab => Assert.Equal(
            tab.Value, list.Rows.SingleOrDefault(row => row.Id == tab.Key)?.Total ?? Money.Zero));
        Assert.Equal(Sum(tabs.Values), Sum(list.Rows.Select(row => row.Total)));

        // The fine of each date is one line, also when it is saved already.
        Assert.Equal(["Tuition 1000", "Transport 500", "Late fine 90", "Tuition 1000"], Lines(growing));
        Assert.Equal(["Tuition 600", "Late fine 60"], Lines(part));
    }

    [Fact]
    public void Without_a_fine_rule_only_the_fees_are_owed()
    {
        Rules("NONE", 0);
        var id = Student("Asha", 31);
        Charge(id, "2026-12-10", 1000);

        Assert.Equal(Money.FromRupees(1000), Row(id).Total);
        Assert.Equal(["Tuition 1000"], Lines(id));
    }

    [Fact]
    public void A_student_without_a_phone_or_a_class_is_in_the_list()
    {
        var id = Student("Asha", null);
        Charge(id, "2026-12-10", 1000);
        var phone = Student("Binu", 31);
        Charge(phone, "2026-12-10", 1000);
        _pc.Execute($"INSERT INTO guardian (student_id, relation, full_name, phone, is_primary, created_at, created_by) VALUES ({phone}, 'FATHER', 'Mohan', '9876500000', 1, {By});");

        Assert.Equal(("", null, null), (Row(id).ClassName, Row(id).ClassId, Row(id).Phone));
        Assert.Equal(("Mohan", "9876500000"), (Row(phone).Parent, Row(phone).Phone));
        Assert.Equal((1L, Row(phone).ClassName), (Row(phone).ClassId, $"{Row(phone).ClassLevel} Q"));
    }

    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.AdmissionClerk, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_the_principal_and_the_accountant_see_who_owes(Role role, bool allowed)
    {
        var read = await new ReadUnpaidFeesAction(_students).RunAsync(new CurrentUser(1, "Test", role));

        Assert.Equal(allowed, read.IsSuccess);
        Assert.Equal(allowed ? null : AppErrorKind.Permission, read.Error?.Kind);
    }

    private UnpaidStudent Row(long id) => _students.ReadUnpaid().Value.Rows.Single(row => row.Id == id);

    private StudentMoney MoneyOf(long id) =>
        _students.Profile(id, new ProfileScope(null, false, false, true, false)).Value.Money!;

    private string[] Lines(long id) =>
        [.. MoneyOf(id).Fees.Select(fee => $"{fee.FeeType} {fee.Unpaid.Paise / 100}")];

    private Money DueNow(StudentMoney money) =>
        Sum(money.Fees.Where(fee => fee.DueOn <= _clock.Today).Select(fee => fee.Unpaid));

    private static Money Sum(IEnumerable<Money> amounts) => amounts.Aggregate(Money.Zero, (sum, one) => sum + one);

    private void Rules(string type, long rupees)
    {
        foreach (var (key, value) in new[]
        {
            ("type", type), ("amount_paise", $"{rupees * 100}"), ("grace_days", "5"), ("max_paise", "20000"),
        })
        {
            _pc.Execute($"UPDATE app_setting SET value = '{value}' WHERE key = 'fees.fine_{key}';");
        }
    }

    private long Student(string name, long? section)
    {
        var id = _next++;
        _pc.Execute($"INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by) VALUES ({id}, 'U{id}', '{name}', '{name}', '2015-01-01', 'FEMALE', '2026-04-01', {By});");

        if (section is not null)
        {
            _pc.Execute($"INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES ({id}, 1, {section}, '2026-04-01', {By});");
        }

        return id;
    }

    private long Charge(long student, string dueOn, long rupees, string source = "PLAN", string kind = "REGULAR")
    {
        var id = 7000 + _next++;
        _pc.Execute($"INSERT INTO charge (id, student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by) SELECT {id}, {student}, (SELECT id FROM enrolment WHERE student_id = {student}), id, '{source}', 'December', '{dueOn}', {rupees * 100}, {By} FROM fee_head WHERE kind = '{kind}' ORDER BY priority LIMIT 1;");
        return id;
    }

    private void Pay(long student, long charge, long rupees, string on)
    {
        var id = 7000 + _next++;
        _pc.Execute($"INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise, balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by) VALUES ({id}, 'R{id}', 1, 1, {student}, '{on}', {rupees * 100}, 0, 'CASH', 'A', 'VALID', '{{}}', 'r-{id}', {By});");
        _pc.Execute($"INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise) VALUES ({id}, 1, {charge}, 'Fee', 'December', {rupees * 100});");
    }

    private sealed class DecemberClock : IClock
    {
        public DateOnly Today => new(2026, 12, 24);

        public DateTimeOffset UtcNow => new(2026, 12, 24, 6, 0, 0, TimeSpan.Zero);
    }
}
