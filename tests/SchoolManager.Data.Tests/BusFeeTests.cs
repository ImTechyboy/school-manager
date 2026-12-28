using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-072 (TEST-175, TEST-176): a student's stop and the bus fee of each month (RULE-24, RULE-38).</summary>
public sealed class BusFeeTests : FeeTests
{
    private static readonly CurrentUser Office = new(82, "Office", Role.Admin);
    private static readonly CurrentUser Accountant = new(83, "Accountant", Role.Accountant);

    private readonly TransportStore _transport;

    public BusFeeTests()
    {
        _pc.Execute(
            $"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (82, 'office', 'Office', 'ADMIN', 'x', {By}), (83, 'acc', 'Accountant', 'ACCOUNTANT', 'x', {By});");
        _transport = new TransportStore(_pc.Database, _clock);
    }

    private async Task<(long Near, long Far)> TwoStops(int seats = 40)
    {
        Assert.True((await new AddVehicleAction(_transport).RunAsync(Principal, new VehicleDetails("RJ14 PA 1234", null, seats, null, null))).IsSuccess);
        Assert.True((await new AddRouteAction(_transport).RunAsync(Principal, "North", _transport.Vehicles().Value.Single().Id)).IsSuccess);
        var route = _transport.Routes().Value.Single().Id;
        Assert.True((await new AddStopAction(_transport).RunAsync(Principal, route, new StopDetails("Near", 1, null, null, Money.FromRupees(800)))).IsSuccess);
        Assert.True((await new AddStopAction(_transport).RunAsync(Principal, route, new StopDetails("Far", 2, null, null, Money.FromRupees(1000)))).IsSuccess);
        var stops = _transport.Stops(route).Value;
        return (stops.Single(one => one.Name == "Near").Id, stops.Single(one => one.Name == "Far").Id);
    }

    private List<string> Bus(long student) => Rows(
        $"SELECT period_label || ' ' || due_date || ' ' || (gross_paise / 100) FROM charge WHERE student_id = {student} AND source = 'TRANSPORT' AND cancelled_at IS NULL ORDER BY due_date;");

    private async Task<BusAssigned> Give(long student, long stop, string from, CurrentUser? by = null)
    {
        var assigned = await new AssignStopAction(_transport).RunAsync(by ?? Office, student, stop, Date(from));
        Assert.True(assigned.IsSuccess, assigned.Error?.Message);
        return assigned.Value;
    }

    [Fact]
    public async Task Changing_the_stop_after_the_due_date_keeps_this_month_and_changes_the_next_ones()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");

        await Give(student, near, "2026-12-01");

        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 800", "February 2027-02-10 800", "March 2027-03-10 800"], Bus(student));

        // On the 15th December is billed: it keeps ₹800, and the months that follow have the new stop (TEST-175).
        On("2026-12-15");
        await Give(student, far, "2026-12-15");

        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 1000", "February 2027-02-10 1000", "March 2027-03-10 1000"], Bus(student));
        Assert.Equal(1, Number($"SELECT count(*) FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student}) AND to_date = '2026-12-14';"));
    }

    [Fact]
    public async Task Changing_the_stop_mid_month_counts_from_next_month_even_if_this_month_is_not_billed_yet()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-03");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");

        On("2026-12-05");
        await Give(student, far, "2026-12-05");

        // DEC-135: this month keeps the stop of the 1st and its fee, though it is not billed yet.
        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 1000", "February 2027-02-10 1000", "March 2027-03-10 1000"], Bus(student));
    }

    [Fact]
    public async Task Starting_the_bus_mid_month_charges_that_month_in_full_and_stopping_mid_month_still_charges_it()
    {
        // Fees due on the 15th (TEST-175, DEC-135).
        await Save(Plan(1, "Tuition", 2000) with { Timing = new FeeTiming(FeeFrequency.Monthly, 15) });
        var (near, far) = await TwoStops();
        On("2026-12-03");
        var started = await Admit("2026-04-01");
        await Give(started, near, "2026-12-20");

        // Started on the 20th: December is charged in full, due on the day it starts.
        Assert.Equal(["December 2026-12-20 800", "January 2027-01-15 800", "February 2027-02-15 800", "March 2027-03-15 800"], Bus(started));

        // Changed on the 22nd: December keeps the first stop, the new fee counts from January.
        On("2026-12-22");
        await Give(started, far, "2026-12-22");
        Assert.Equal(["December 2026-12-20 800", "January 2027-01-15 1000", "February 2027-02-15 1000", "March 2027-03-15 1000"], Bus(started));

        // Stopped on the 25th: December is still charged, the months after it go.
        On("2026-12-25");
        var stopped = await new StopBusAction(_transport).RunAsync(Office, started, Date("2026-12-25"));
        Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        Assert.Equal(["December 2026-12-20 800"], Bus(started));
    }

    [Fact]
    public async Task A_changed_fee_of_a_stop_changes_only_the_months_that_are_not_billed()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        On("2026-12-15");

        // Money was paid towards January's bus fee: that month counts as billed too (RULE-24).
        _pc.Execute(
            $$"""
            INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, split_mode, status, print_snapshot_json, request_id, created_at, created_by)
            VALUES (900, 'R900', 1, 1, {{student}}, '2026-12-15', 10000, 0, 'CASH', 'A', 'VALID', '{}', 'r-900', '2026-12-15T09:00:00Z', 1);
            """);
        _pc.Execute(
            $"""
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise)
            SELECT 900, 1, id, 'Transport', period_label, 10000 FROM charge WHERE student_id = {student} AND source = 'TRANSPORT' AND period_label = 'January';
            """);

        var stop = _transport.Stops(_transport.Routes().Value.Single().Id).Value.Single(one => one.Id == near);
        var changed = await new ChangeStopAction(_transport).RunAsync(Principal, near, stop.Version, new StopDetails("Near", 1, null, null, Money.FromRupees(900)));

        Assert.True(changed.IsSuccess, changed.Error?.Message);
        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 800", "February 2027-02-10 900", "March 2027-03-10 900"], Bus(student));
    }

    [Fact]
    public async Task Stopping_the_bus_keeps_billed_months_and_cancels_the_rest()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");

        On("2026-12-20");
        var stopped = await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-20"));

        Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        Assert.Equal(["December 2026-12-10 800"], Bus(student));

        // After its last day there is no stop to end (on the last day itself it still rides).
        On("2026-12-21");
        Assert.Equal(
            StopRules.NoBus, (await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-21"))).Error!.Message);
    }

    [Fact]
    public async Task A_stop_that_starts_late_is_due_on_its_first_day_and_the_class_with_no_monthly_fee_uses_the_first()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-20");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-20");

        // December's date (the 10th) has passed: it is due on the day the stop starts, and later months are on their own dates.
        Assert.Equal("December 2026-12-20 800", Bus(student)[0]);
        Assert.Equal("January 2027-01-10 800", Bus(student)[1]);

        // Class 2 has no fee plan, so its months are due on the 1st.
        var other = await Admit("2026-04-01", section: 12);
        await Give(other, near, "2026-12-20");

        Assert.Equal(["December 2026-12-20 800", "January 2027-01-01 800", "February 2027-02-01 800", "March 2027-03-01 800"], Bus(other));
    }

    [Fact]
    public async Task More_students_than_seats_is_a_warning_and_the_stop_is_saved()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops(seats: 40);
        On("2026-12-05");
        BusAssigned last = new(false, 0, 0);

        for (var i = 0; i < 41; i++)
        {
            last = await Give(await Admit("2026-04-01"), near, "2026-12-05");

            Assert.Equal(i >= 40, last.OverSeats);
        }

        Assert.Equal(new BusAssigned(true, 41, 40), last);

        // "41 of 40 seats" is shown for the route (TEST-176).
        var seats = _transport.Students(_transport.Routes().Value.Single().Id).Value;

        Assert.Equal((41, 40, true), (seats.Used, seats.Seats, seats.OverSeats));
    }

    [Fact]
    public async Task Only_the_principal_and_an_admin_give_stops_and_a_student_who_left_is_not_counted()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");

        Assert.Equal("You are not allowed to do this.", (await new AssignStopAction(_transport).RunAsync(Accountant, student, near, Date("2026-12-05"))).Error!.Message);
        Assert.True((await new ReadRouteStudentsAction(_transport).RunAsync(Accountant, _transport.Routes().Value.Single().Id)).IsSuccess);

        await Give(student, near, "2026-12-05");

        // The same stop, a start before this month, before the joining day or on a stop that is not in use are refused.
        Assert.Equal(StopRules.SameStop, (await new AssignStopAction(_transport).RunAsync(Office, student, near, Date("2026-12-06"))).Error!.Message);
        Assert.Equal(
            StopRules.BeforeThisMonth("2026-12-01"), (await new AssignStopAction(_transport).RunAsync(Office, student, far, Date("2026-11-30"))).Error!.Message);
        Assert.Equal(
            StopRules.LaterThanOld("2026-12-05"), (await new AssignStopAction(_transport).RunAsync(Office, student, far, Date("2026-12-04"))).Error!.Message);

        _pc.Execute($"UPDATE enrolment SET left_on = '2026-12-06' WHERE student_id = {student};");

        Assert.Equal(0, _transport.Students(_transport.Routes().Value.Single().Id).Value.Used);
        Assert.Equal(0, _transport.Stops(_transport.Routes().Value.Single().Id).Value.Single(one => one.Id == near).Students);
    }

    [Fact]
    public async Task A_student_with_an_old_bus_fee_type_and_a_stop_is_listed()
    {
        await Save(Plan(1, "Tuition", 2000), Plan(1, "Bus fee", 500));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        var other = await Admit("2026-04-01");
        await Give(student, near, "2026-12-05");

        var listed = _transport.OldBusFee().Value;

        Assert.Equal([(student, "Bus fee")], listed.Select(one => (one.StudentId, one.FeeType)));
        Assert.DoesNotContain(listed, one => one.StudentId == other);
    }

    [Fact]
    public async Task A_new_admission_with_a_bus_stop_has_the_bus_fee_from_the_joining_month()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");

        var admitted = await new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails(
                    "Asha Rao", null, Date("2016-05-01"), Gender.Female, Date("2026-12-05")),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                11,
                BusStopId: near),
            continueAnyway: true);

        Assert.True(admitted.IsSuccess, admitted.Error?.Message);
        Assert.Equal(
            ["December 2026-12-10 800", "January 2027-01-10 800", "February 2027-02-10 800", "March 2027-03-10 800"],
            Bus(admitted.Value.StudentId!.Value));

        // A stop that does not exist saves nothing: not even the student.
        var before = Number("SELECT count(*) FROM student;");
        var refused = await new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            Principal,
            new Admission(
                new StudentDetails(
                    "Dev Rao", null, Date("2016-05-01"), Gender.Male, Date("2026-12-05")),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                11,
                BusStopId: 9999),
            continueAnyway: true);

        Assert.Equal(StopRules.NoStop, refused.Error!.Message);
        Assert.Equal(before, Number("SELECT count(*) FROM student;"));
    }

    private long Version(long student) => Number($"SELECT row_version FROM student WHERE id = {student};");

    // BUG-561 (DEC-64): paying the bus fee again starts with the month running today, not the months in between.
    [Fact]
    public async Task Paying_the_bus_fee_again_starts_with_the_month_running_today()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-04-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-04-05");
        On("2026-06-15");
        var transport = Number("SELECT id FROM fee_head WHERE kind = 'TRANSPORT';");
        Assert.True((await new OptOutAction(_charges).RunAsync(Principal, student, transport, "No bus")).IsSuccess);

        On("2026-12-05");
        Assert.True((await new OptOutAction(_charges).UndoAsync(Principal, student, transport)).IsSuccess);

        var months = Bus(student).Select(one => one.Split(' ')[0]).ToList();
        Assert.Equal(["April", "May", "June", "December", "January", "February", "March"], months);
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // BUG-563: a student who comes back gets the months from the day back, like Tuition, and not the months away.
    [Fact]
    public async Task A_student_who_comes_back_is_not_charged_for_the_bus_months_away()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-04-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-04-05");
        On("2026-08-31");
        Assert.True((await new MarkLeftAction(_students, _clock).RunAsync(Principal, new Leaving(student, Version(student), _clock.Today, "Moved"))).IsSuccess);

        On("2026-12-01");
        Assert.True((await new TakeBackAction(_students, _clock).RunAsync(Principal, new Returning(student, Version(student), _clock.Today))).IsSuccess);

        var months = Bus(student).Select(one => one.Split(' ')[0]).ToList();
        Assert.Equal(["April", "May", "June", "July", "August", "December", "January", "February", "March"], months);
        Assert.Equal(new FeesMade(0, 0), await Create(student));
    }

    // BUG-567: one stop at a time, also when the old stop has a planned last day.
    [Fact]
    public async Task A_new_stop_ends_an_old_stop_that_has_a_planned_last_day()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2027-02-28"))).IsSuccess);

        await Give(student, far, "2026-12-08");

        Assert.Equal(
            ["2026-12-01 2026-12-07", "2026-12-08 "],
            Rows($"SELECT from_date || ' ' || ifnull(to_date, '') FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student}) ORDER BY from_date;"));
        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 1000", "February 2027-02-10 1000", "March 2027-03-10 1000"], Bus(student));
    }

    // BUG-569: a stop of last school year does not fill a seat or keep a stop switched on.
    [Fact]
    public async Task A_stop_of_an_earlier_school_year_is_not_counted()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-05");
        var route = _transport.Routes().Value.Single().Id;
        Assert.Equal(1, _transport.Students(route).Value.Used);

        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (5, '2027-28', '2027-04-01', '2028-03-31', 0, {By});");
        _pc.Execute("UPDATE academic_year SET is_current = (id = 5);");

        Assert.Equal(0, _transport.Students(route).Value.Used);
        Assert.Equal(0, _transport.Stops(route).Value.Single(one => one.Id == near).Students);
        Assert.Equal(0, _transport.Routes().Value.Single().Students);
    }

    // BUG-571: the right to change Transport is checked when a student is admitted with a stop.
    [Fact]
    public async Task A_clerk_who_may_not_change_Transport_cannot_admit_a_student_with_a_stop()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var clerk = new CurrentUser(84, "Clerk", Role.AdmissionClerk);
        var before = Number("SELECT count(*) FROM student;");

        var refused = await new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            clerk,
            new Admission(
                new StudentDetails("Asha Rao", null, Date("2016-05-01"), Gender.Female, Date("2026-12-05")),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                11,
                BusStopId: near),
            continueAnyway: true);

        Assert.False(refused.IsSuccess);
        Assert.Equal(before, Number("SELECT count(*) FROM student;"));
        Assert.Equal(0, Number("SELECT count(*) FROM charge WHERE source = 'TRANSPORT';"));
    }

    // BUG-573: unbilled bus months follow a changed due day of the class.
    [Fact]
    public async Task Unbilled_bus_months_follow_a_changed_due_day_of_the_class()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-03");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");

        var fifth = Plan(1, "Tuition", 2000) with { Timing = Tenth with { DueDay = 5 } };
        var asked = await TrySave(null, fifth);
        Assert.True((await TrySave(asked.Value.Unbilled, fifth)).Value.Saved);
        await Create(student);

        Assert.Equal(["December 2026-12-05 800", "January 2027-01-05 800", "February 2027-02-05 800", "March 2027-03-05 800"], Bus(student));
    }

    // BUG-607: a month that was cancelled by stopping the bus does not come back when the fees are made again later.
    [Fact]
    public async Task A_bus_month_cancelled_before_its_due_date_does_not_come_back_when_the_fees_are_made_again()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-04");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-03"))).IsSuccess);

        // December is still charged (the bus ran in it); the later months are cancelled (DEC-135).
        Assert.Equal(["December 2026-12-10 800"], Bus(student));

        On("2027-02-02");
        await Create(student);

        Assert.Equal(["December 2026-12-10 800"], Bus(student));
    }

    // BUG-577: a wrong stop given today is put right today, with one stop at a time and the fees following.
    [Fact]
    public async Task A_wrong_stop_given_today_is_put_right_today()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-05");

        await Give(student, far, "2026-12-05");

        Assert.Equal(["2026-12-05 "], Rows($"SELECT from_date || ' ' || ifnull(to_date, '') FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student});"));
        Assert.Equal(["December 2026-12-10 1000", "January 2027-01-10 1000", "February 2027-02-10 1000", "March 2027-03-10 1000"], Bus(student));
        Assert.Equal(1, _transport.Stops(_transport.Routes().Value.Single().Id).Value.Single(one => one.Id == far).Students);
    }

    // BUG-619: giving the stop again for the day it began clears a last day, so the months after it are charged.
    [Fact]
    public async Task Giving_a_stop_again_for_the_day_it_began_clears_its_last_day()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-01");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-01"))).IsSuccess);
        Assert.Equal(["December 2026-12-10 800"], Bus(student));

        await Give(student, near, "2026-12-01");

        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 800", "February 2027-02-10 800", "March 2027-03-10 800"], Bus(student));

        // The same with another stop: the last day of the one that was wrong does not stay.
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2027-02-28"))).IsSuccess);
        await Give(student, far, "2026-12-01");

        Assert.Equal(["December 2026-12-10 1000", "January 2027-01-10 1000", "February 2027-02-10 1000", "March 2027-03-10 1000"], Bus(student));
        Assert.Equal(
            ["2026-12-01 "], Rows($"SELECT from_date || ' ' || ifnull(to_date, '') FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student});"));
    }

    // BUG-621: a stop with a last day still to come is the stop now: it counts, and its last day can be moved earlier.
    [Fact]
    public async Task A_stop_with_a_last_day_to_come_still_counts_and_can_end_earlier()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-01");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2027-02-28"))).IsSuccess);
        var route = _transport.Routes().Value.Single().Id;

        // Rides until 28 February: counted, found with its stop, and the stop cannot be switched off.
        Assert.Equal(1, _transport.Students(route).Value.Used);
        Assert.Equal(1, _transport.Stops(route).Value.Single(one => one.Id == near).Students);
        var admissionNo = Rows($"SELECT admission_no FROM student WHERE id = {student};")[0];
        Assert.EndsWith("Near", _transport.FindStudent(admissionNo).Value.StopText!, StringComparison.Ordinal);

        On("2026-12-15");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-31"))).IsSuccess);

        Assert.Equal(["December 2026-12-10 800"], Bus(student));

        // Past its last day it is not counted any more.
        On("2027-01-05");
        Assert.Equal(0, _transport.Students(route).Value.Used);
    }

    // BUG-631: a stop that starts on a later day has not started: one seat, and the bus can be stopped.
    [Fact]
    public async Task A_stop_that_starts_on_a_later_day_does_not_take_a_second_seat_and_the_bus_can_be_stopped()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, far) = await TwoStops();
        On("2026-12-01");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2026-12-01");
        var route = _transport.Routes().Value.Single().Id;
        On("2027-01-05");
        await Give(student, far, "2027-01-06");

        var seats = _transport.Students(route).Value;
        Assert.Equal(1, seats.Used);
        Assert.Equal([1, 0], seats.Stops.Select(one => one.Students.Count));

        // Stop the bus today: the stop that has not started is taken away, and no later month is charged.
        var stopped = await new StopBusAction(_transport).RunAsync(Office, student, Date("2027-01-05"));
        Assert.True(stopped.IsSuccess, stopped.Error?.Message);
        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 800"], Bus(student));
        Assert.Equal(1, Number($"SELECT count(*) FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student});"));
    }

    // BUG-631: a stop given from next week to a student who has none is not a seat today, and can be taken away.
    [Fact]
    public async Task A_stop_given_from_next_week_is_not_a_seat_today_and_can_be_taken_away()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-01");
        var student = await Admit("2026-04-01");
        var route = _transport.Routes().Value.Single().Id;
        await Give(student, near, "2026-12-08");

        Assert.Equal(0, _transport.Students(route).Value.Used);
        Assert.Equal(["December 2026-12-10 800", "January 2027-01-10 800", "February 2027-02-10 800", "March 2027-03-10 800"], Bus(student));

        On("2026-12-08");
        Assert.Equal(1, _transport.Students(route).Value.Used);

        On("2026-12-02");
        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-02"))).IsSuccess);
        Assert.Equal([], Bus(student));
        Assert.Equal(0, Number($"SELECT count(*) FROM student_transport WHERE enrolment_id = (SELECT id FROM enrolment WHERE student_id = {student});"));
    }

    // BUG-633: a first stop given from a later day can be found, taken back and is counted when the stop is switched off.
    [Fact]
    public async Task A_first_stop_given_from_a_later_day_can_be_found_and_taken_back()
    {
        await Save(Plan(1, "Tuition", 2000));
        var (near, _) = await TwoStops();
        On("2026-12-05");
        var student = await Admit("2026-04-01");
        await Give(student, near, "2027-01-01");
        var admissionNo = Rows($"SELECT admission_no FROM student WHERE id = {student};")[0];

        var found = _transport.FindStudent(admissionNo).Value;
        Assert.Null(found.StopText);
        Assert.Equal("North, Near from 2027-01-01", found.ComingText);

        var stored = _transport.Stops(_transport.Routes().Value.Single().Id).Value.Single(one => one.Id == near);
        var refused = await new SetStopActiveAction(_transport).RunAsync(Principal, stored.Id, stored.Version, false);
        Assert.False(refused.IsSuccess);

        Assert.True((await new StopBusAction(_transport).RunAsync(Office, student, Date("2026-12-05"))).IsSuccess);
        Assert.Equal([], Bus(student));
        Assert.Null(_transport.FindStudent(admissionNo).Value.ComingText);
    }
}
