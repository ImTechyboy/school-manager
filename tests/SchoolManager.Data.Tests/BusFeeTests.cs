using SchoolManager.Application.Common;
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
            StopRules.LaterThanOld("2026-12-05"), (await new AssignStopAction(_transport).RunAsync(Office, student, far, Date("2026-12-05"))).Error!.Message);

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
}
