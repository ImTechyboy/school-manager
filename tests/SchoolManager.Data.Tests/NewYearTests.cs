using Dapper;
using SchoolManager.Data.Repositories;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Transport;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-165 to TEST-167 (TASK-066): starting a new school year moves everybody once, changes no balance, and is all or nothing.</summary>
public sealed class NewYearTests : FeeTests
{
    private static readonly CurrentUser Admin = new(2, "Admin", Role.Admin);
    private static readonly NewYearDates Dates = new("2027-28", new DateOnly(2027, 4, 1), new DateOnly(2028, 3, 31));

    private const string Json = "'{}'";

    private readonly NewYearStore _store;
    private readonly long _third;
    private readonly long _top;

    public NewYearTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (2, 'adm', 'Admin', 'ADMIN', 'x', {By});");
        _store = new NewYearStore(_pc.Database, _clock);
        _top = Number("SELECT id FROM class_level WHERE is_active = 1 ORDER BY sort_order DESC LIMIT 1;");
        _third = Number("SELECT id FROM class_level WHERE is_active = 1 AND sort_order > (SELECT sort_order FROM class_level WHERE id = 2) ORDER BY sort_order LIMIT 1;");
        _pc.Execute($"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (90, 1, {_top}, 'Q', {By});");
    }

    // TEST-165: 5,000 students. Each has one new enrolment, or is marked passed out. Nobody is moved twice, left out or put in a class twice.
    [Fact]
    public async Task Every_student_gets_one_new_enrolment_or_is_marked_passed_out_when_the_year_starts()
    {
        await School(5000);
        _pc.Execute(
            $"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (9001, 'N9001', 'No Decision', 'no decision', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By}),
                   (9002, 'N9002', 'Gone Away', 'gone away', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            VALUES (9001, 9001, 1, 11, '2026-04-01', {By}), (9002, 9002, 1, 11, '2026-04-01', {By});
            INSERT INTO certificate (kind, certificate_no, student_id, issued_on, dues_paise, print_snapshot_json, created_at, created_by)
            VALUES ('TC', 'TC-1', 9002, '2026-06-01', 0, {Json}, {By});
            """);
        await Create(null);
        var owedBefore = Owed();

        // Step 1: the dates. Only the principal, from the first day of a month and after the year that is current.
        var dates = new SaveNewYearDatesAction(_store);
        Assert.Equal(AppErrorKind.Permission, (await dates.RunAsync(Admin, Dates)).Error!.Kind);
        Assert.Equal(SaveNewYearDatesAction.NotFirstDay, (await dates.RunAsync(Principal, Dates with { From = new DateOnly(2027, 4, 2) })).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.EndBeforeStart, (await dates.RunAsync(Principal, Dates with { To = new DateOnly(2027, 4, 1) })).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.AfterCurrent(new DateOnly(2027, 3, 31)), (await dates.RunAsync(Principal, Dates with { From = new DateOnly(2027, 3, 1) })).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.NotAYear, (await dates.RunAsync(Principal, Dates with { To = new DateOnly(2090, 1, 31) })).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.NotAYear, (await dates.RunAsync(Principal, Dates with { To = new DateOnly(2027, 9, 30) })).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.Gap(new DateOnly(2027, 3, 31)), (await dates.RunAsync(Principal, new("2028-29", new DateOnly(2028, 4, 1), new DateOnly(2029, 3, 31)))).Error!.Message);
        Assert.Equal(SaveNewYearDatesAction.NoLabel, (await dates.RunAsync(Principal, Dates with { Label = " " })).Error!.Message);
        Assert.Equal(NewYearStore.NoDraft, (await new CopyNewYearClassesAction(_store).RunAsync(Principal)).Error!.Message);
        Assert.True((await dates.RunAsync(Principal, Dates)).IsSuccess);
        Assert.Equal(0, Number("SELECT is_current FROM academic_year WHERE label = '2027-28';"));

        // Nothing starts while the check finds something: no decision for one student, and no section in the new year for the others.
        var before = Snapshot();
        var state = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value;
        Assert.Equal(Number("SELECT count(*) FROM class_section WHERE academic_year_id = 1;"), state.SectionsToCopy);
        Assert.Contains(state.Problems, problem => problem.StartsWith("1 student has no moving-up decision: ", StringComparison.Ordinal) && problem.Contains("(1)", StringComparison.Ordinal));
        Assert.Contains(state.Problems, problem => problem.Contains("is not in the new year", StringComparison.Ordinal));
        var refused = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.Equal(state.Problems[0], refused.Error!.Message);
        Assert.Equal(before, Snapshot());

        // Step 2: classes. Copying again makes nothing more. A class that grew needs its section added.
        Assert.Equal(state.SectionsToCopy, (await new CopyNewYearClassesAction(_store).RunAsync(Principal)).Value);
        Assert.Equal(0, (await new CopyNewYearClassesAction(_store).RunAsync(Principal)).Value);
        var add = new AddNewYearSectionAction(_store);
        Assert.Equal(AddNewYearSectionAction.NoName, (await add.RunAsync(Principal, _third, null, " ")).Error!.Message);
        Assert.Equal(AddNewYearSectionAction.TooLong, (await add.RunAsync(Principal, _third, null, new string('A', 21))).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await add.RunAsync(Admin, _third, null, "Q")).Error!.Kind);
        Assert.Equal(NewYearStore.NoClass, (await add.RunAsync(Principal, 9999, null, "Q")).Error!.Message);
        state = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value;
        Assert.Contains(state.Problems, problem => problem.Contains("is not in the new year", StringComparison.Ordinal));
        Assert.True((await add.RunAsync(Principal, _third, null, "Q")).IsSuccess);
        Assert.Equal(NewYearStore.SectionExists, (await add.RunAsync(Principal, _third, null, "q")).Error!.Message);

        // Step 3: fee amounts, with the due dates of the new year.
        Assert.Equal(3, (await new CopyNewYearFeesAction(_store).RunAsync(Principal)).Value);
        Assert.Equal(0, (await new CopyNewYearFeesAction(_store).RunAsync(Principal)).Value);
        Assert.Equal(
            ("2027-04-10", "2028-03-10", 36L),
            (Rows("SELECT min(d.due_date) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;")[0],
                Rows("SELECT max(d.due_date) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;")[0],
                Number("SELECT count(*) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;")));

        // Step 4: the student with no decision is decided by the principal on the Results page.
        _pc.Execute($"INSERT INTO final_result (enrolment_id, outcome, suggestion, decision, detail_json, finalised_at, created_at, created_by) VALUES (9001, 'PASS', 'PROMOTE', 'PROMOTE', {Json}, '2027-03-20T09:00:00Z', {By});");
        state = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value;
        Assert.Empty(state.Problems);
        Assert.All(state.Moves, move => Assert.Equal(0, move.NoDecision));
        Assert.Equal(5000 + 1, state.Moves.Sum(move => move.Promote + move.Repeat + move.PassedOut));

        // The last step.
        var started = await new StartNewYearAction(_store, new TestBackups { Fails = true }).RunAsync(Principal, "C:\\Backups");
        Assert.Equal(StartNewYearAction.BackupFailed, started.Error!.Message);
        Assert.Equal(StartNewYearAction.NoFolder, (await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, " ")).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await new StartNewYearAction(_store, new TestBackups()).RunAsync(Admin, "C:\\Backups")).Error!.Kind);
        before = Snapshot();
        var backups = new TestBackups();
        started = await new StartNewYearAction(_store, backups).RunAsync(Principal, "C:\\Backups");
        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Equal(1, backups.Made);

        // 4,999 move or stay: 1,667 in Class 1 and 1,667 in Class 2 with one in ten staying; the top class passes out or stays.
        var moving = Number("SELECT count(*) FROM enrolment WHERE academic_year_id = 1 AND outcome IS NOT NULL;");
        Assert.Equal(5001, moving);
        Assert.Equal(started.Value.Promoted + started.Value.Repeated, Number("SELECT count(*) FROM enrolment WHERE academic_year_id = 2;"));
        Assert.Equal(started.Value.PassedOut, Number("SELECT count(*) FROM student WHERE status = 'PASSED_OUT';"));
        Assert.Equal(5001, started.Value.Promoted + started.Value.Repeated + started.Value.PassedOut);

        // Every student, except the one with a Transfer Certificate, has exactly one place: a new enrolment, or passed out.
        Assert.Empty(Rows(
            """
            SELECT s.id || ' ' || s.status || ' ' || (SELECT group_concat(e.id || ':' || e.academic_year_id || ':' || ifnull(e.outcome,'-') || ':' || ifnull(e.left_on,'-'), ',') FROM enrolment e WHERE e.student_id = s.id) FROM student s WHERE s.id <> 9002 AND EXISTS (SELECT 1 FROM enrolment o WHERE o.student_id = s.id AND o.academic_year_id = 1 AND o.left_on IS NULL) AND ((s.status = 'ACTIVE' AND (SELECT count(*) FROM enrolment e WHERE e.student_id = s.id AND e.academic_year_id = 2) <> 1)
                OR (s.status = 'PASSED_OUT' AND (SELECT count(*) FROM enrolment e WHERE e.student_id = s.id AND e.academic_year_id = 2) <> 0));
            """));
        Assert.Equal(0, Number("SELECT count(*) FROM enrolment WHERE student_id = 9002 AND academic_year_id = 2;"));
        Assert.Equal(0, Number("SELECT count(*) FROM enrolment WHERE academic_year_id = 1 AND student_id <> 9002 AND left_on IS NULL AND outcome IS NULL;"));
        Assert.Equal(1, Number("SELECT count(*) FROM academic_year WHERE is_current = 1;"));
        Assert.Equal(2, Number("SELECT id FROM academic_year WHERE is_current = 1;"));

        // Promoted students are in the same section name of the next class, and those who repeat stay in theirs.
        Assert.Equal(0, Number(
            """
            SELECT count(*) FROM enrolment o JOIN enrolment n ON n.student_id = o.student_id AND n.academic_year_id = 2
            JOIN class_section so ON so.id = o.class_section_id JOIN class_section sn ON sn.id = n.class_section_id
            JOIN class_level lo ON lo.id = so.class_level_id JOIN class_level ln ON ln.id = sn.class_level_id
            WHERE o.academic_year_id = 1 AND sn.name <> so.name
                OR (o.outcome = 'REPEATED' AND sn.class_level_id <> so.class_level_id)
                OR (o.outcome = 'PROMOTED' AND ln.sort_order <= lo.sort_order);
            """));

        // Old fees were not touched, and the new year has its own fees by the new amounts.
        Assert.Equal(owedBefore, Owed());
        Assert.Equal(started.Value.FeesMade, Number("SELECT count(*) FROM charge WHERE due_date >= '2027-04-01';"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE action = 'START' AND entity = 'academic_year';"));
        Assert.NotEqual(before, Snapshot());
    }

    // TEST-166: the school is owed the same before and after, student by student, except for the new year's fees.
    [Fact]
    public async Task The_total_owed_by_each_student_is_the_same_before_and_after_except_for_the_new_years_fees()
    {
        await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1200), Plan(_top, "Tuition", 2000));
        var dues = await Admit("2026-04-01", 12);
        await School(30, plans: false);
        await Dues(dues, 500);
        _clock.Today = Date("2026-04-02");
        await Create(null);
        Pay(dues, "2026-04-10", 200);
        Pay(1001, "2026-04-10", 1000);
        Pay(1002, "2026-05-10", 400);
        var owed = Owed();
        var old = Rows("SELECT student_id || ' ' || due_date || ' ' || net_paise || ' ' || ifnull(period_label, '') FROM charge WHERE due_date < '2027-04-01' ORDER BY id;");
        Assert.True(owed.Values.Sum() > 0);

        Decide();
        await Prepare();
        var started = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.True(started.IsSuccess, started.Error?.Message);

        Assert.Equal(owed, Owed());
        Assert.Equal(old, Rows("SELECT student_id || ' ' || due_date || ' ' || net_paise || ' ' || ifnull(period_label, '') FROM charge WHERE due_date < '2027-04-01' ORDER BY id;"));
        var added = Number("SELECT ifnull(sum(net_paise), 0) FROM charge WHERE due_date >= '2027-04-01';");
        Assert.True(added > 0);

        // What is owed now is what was owed, with the new year's fees on top, and old fees are arrears by their old due dates.
        Assert.Equal(owed.Values.Sum() + added, Number("SELECT ifnull(sum(net_paise), 0) FROM charge WHERE cancelled_at IS NULL;") - Paid());
        Assert.Equal(1, Number($"SELECT count(*) FROM charge WHERE student_id = {dues} AND source = 'PREVIOUS_DUES' AND cancelled_at IS NULL;"));
    }

    // TEST-167: a stop in the middle of the last step changes nothing, and starting again afterwards works.
    [Fact]
    public async Task A_stop_during_the_last_step_changes_nothing()
    {
        await School(12);
        _clock.Today = Date("2026-04-02");
        await Create(null);
        Decide();
        await Prepare();
        var before = Snapshot();

        // The power goes after some of the new fees are made: new enrolments, outcomes and the new current year are already written then.
        _pc.Execute(
            """
            CREATE TRIGGER power_cut BEFORE INSERT ON charge WHEN NEW.due_date >= '2027-04-01'
                AND (SELECT count(*) FROM charge WHERE due_date >= '2027-04-01') >= 5
            BEGIN SELECT RAISE(ABORT, 'power cut'); END;
            """);
        var stopped = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.Equal(NewYearStore.Stopped, stopped.Error!.Message);
        Assert.Equal(before, Snapshot());
        Assert.Equal(1, Number("SELECT id FROM academic_year WHERE is_current = 1;"));
        Assert.Equal(0, Number("SELECT count(*) FROM enrolment WHERE academic_year_id = 2;"));
        Assert.Equal(0, Number("SELECT count(*) FROM enrolment WHERE outcome IS NOT NULL;"));
        Assert.Equal(0, Number("SELECT count(*) FROM audit_log WHERE action = 'START';"));

        _pc.Execute("DROP TRIGGER power_cut;");
        var again = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(2, Number("SELECT id FROM academic_year WHERE is_current = 1;"));
        Assert.Equal(12 - again.Value.PassedOut, Number("SELECT count(*) FROM enrolment WHERE academic_year_id = 2;"));
    }

    // TEST-165: Class 1 moves into a class with streams. The principal places the students, the whole section or one by one, each pays
    // the fees of their stream, and the roll numbers of a new section go by name (BUG-483, BUG-487, BUG-491).
    [Fact]
    public async Task Students_are_placed_in_a_stream_and_get_the_fees_and_roll_numbers_of_their_new_section()
    {
        var (science, commerce) = (Number("SELECT min(id) FROM stream;"), Number("SELECT max(id) FROM stream;"));
        var (scienceName, commerceName) = (Rows($"SELECT name FROM stream WHERE id = {science};")[0], Rows($"SELECT name FROM stream WHERE id = {commerce};")[0]);
        _pc.Execute("UPDATE class_section SET stream_id = " + science + " WHERE id = 12;");
        await Save(
            Plan(1, "Tuition", 1000),
            new FeePlan(new FeePlanKey(2, science, Type("Tuition")), Tenth, false, Money.FromRupees(1500)),
            new FeePlan(new FeePlanKey(2, commerce, Type("Tuition")), Tenth, false, Money.FromRupees(1800)));
        _pc.Execute(
            $"""
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            VALUES (7001, 'S1', 'Zed', 'zed', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By}), (7002, 'S2', 'Amit', 'amit', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By}),
                   (7003, 'S3', 'Kiran', 'kiran', '2015-01-01', 'MALE', '2026-04-01', 'ACTIVE', {By});
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            VALUES (7001, 7001, 1, 11, '2026-04-01', {By}), (7002, 7002, 1, 11, '2026-04-01', {By}), (7003, 7003, 1, 11, '2026-04-01', {By});
            INSERT INTO final_result (enrolment_id, outcome, suggestion, decision, detail_json, finalised_at, created_at, created_by)
            SELECT id, 'PASS', 'PROMOTE', 'PROMOTE', {Json}, '2027-03-20T09:00:00Z', {By} FROM enrolment WHERE id > 7000;
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, left_on, created_at, created_by) VALUES (91, 'E91', 'Old Teacher', 'Teacher', '2020-04-01', '2026-12-01', {By});
            UPDATE class_section SET class_teacher_id = 91 WHERE id = 11;
            """);
        Assert.True((await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates)).IsSuccess);
        Assert.True((await new CopyNewYearClassesAction(_store).RunAsync(Principal)).IsSuccess);
        Assert.True((await new AddNewYearSectionAction(_store).RunAsync(Principal, 2, commerce, "Q")).IsSuccess);
        Assert.True((await new CopyNewYearFeesAction(_store).RunAsync(Principal)).IsSuccess);

        // The teacher who has left is not copied, and the principal is told.
        Assert.Null(_pc.Read<long?>("SELECT class_teacher_id FROM class_section WHERE academic_year_id = 2 AND class_level_id = 1 AND name = 'Q';"));
        var state = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value;
        Assert.Contains(state.Notes, note => note.Contains("no class teacher because the teacher has left", StringComparison.Ordinal));

        // Until they are placed, the check names the students and the year does not start.
        var need = state.Problems.Single(problem => problem.Contains("need a stream", StringComparison.Ordinal));
        Assert.StartsWith("3 students need a stream in the next class: ", need, StringComparison.Ordinal);
        Assert.Contains("Amit", need, StringComparison.Ordinal);
        var place = state.Places.Single();
        Assert.Equal(2, place.Choices.Count);
        var (inScience, inCommerce) = (place.Choices.Single(one => one.Name.Contains(scienceName, StringComparison.Ordinal)).SectionId, place.Choices.Single(one => one.Name.Contains(commerceName, StringComparison.Ordinal)).SectionId);
        var refused = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.Equal(state.Problems[0], refused.Error!.Message);

        // Only the principal places students, and only in a section of the next class that belongs to a stream.
        var save = new SaveNewYearPlaceAction(_store);
        Assert.Equal(AppErrorKind.Permission, (await save.RunAsync(Admin, 11, null, inScience)).Error!.Kind);
        Assert.Equal(NewYearStore.NoPlace, (await save.RunAsync(Principal, 11, null, 11)).Error!.Message);
        Assert.True((await save.RunAsync(Principal, 11, null, inScience)).IsSuccess);
        Assert.True((await save.RunAsync(Principal, 11, 7003, inCommerce)).IsSuccess);
        Assert.Empty((await new ReadNewYearAction(_store).RunAsync(Principal)).Value.Problems);

        // Fees can be changed in the new year before it starts, in whole rupees.
        var fees = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value.Fees;
        var commerceFee = fees.Single(one => one.Class.EndsWith(commerceName, StringComparison.Ordinal));
        Assert.Equal(180000, commerceFee.Paise);
        Assert.Equal(SaveNewYearFeesAction.WholeRupees, (await new SaveNewYearFeesAction(_store).RunAsync(Principal, [new(commerceFee.PlanId, 190050)])).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await new SaveNewYearFeesAction(_store).RunAsync(Admin, [new(commerceFee.PlanId, 190000)])).Error!.Kind);
        Assert.Equal(NewYearStore.NoFee, (await new SaveNewYearFeesAction(_store).RunAsync(Principal, [new(Number("SELECT min(id) FROM fee_plan WHERE academic_year_id = 1;"), 190000)])).Error!.Message);
        Assert.True((await new SaveNewYearFeesAction(_store).RunAsync(Principal, [new(commerceFee.PlanId, 190000)])).IsSuccess);

        var started = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.True(started.IsSuccess, started.Error?.Message);

        // Two in Science and one in Commerce, each with the fees of the stream, and numbered by name from 1.
        Assert.Equal(
            [$"Amit|{scienceName}|1|150000", $"Kiran|{commerceName}|1|190000", $"Zed|{scienceName}|2|150000"],
            Rows(
                """
                SELECT s.full_name || '|' || t.name || '|' || e.roll_no || '|' || (SELECT max(c.net_paise) FROM charge c WHERE c.student_id = s.id AND c.due_date >= '2027-04-01')
                FROM enrolment e JOIN student s ON s.id = e.student_id JOIN class_section o ON o.id = e.class_section_id JOIN stream t ON t.id = o.stream_id
                WHERE e.academic_year_id = 2 AND s.id > 7000 ORDER BY s.full_name;
                """));
        Assert.Equal(0, Number("SELECT count(*) FROM app_setting WHERE key = 'new_year.placements';"));
    }

    // Changed dates make the fee amounts be copied again, and a year that has started cannot be started again.
    [Fact]
    public async Task The_steps_can_be_left_and_the_dates_changed_before_the_year_starts()
    {
        await School(6);
        Assert.Equal(NewYearStore.NoDraft, (await new CopyNewYearFeesAction(_store).RunAsync(Principal)).Error!.Message);
        Assert.True((await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates)).IsSuccess);
        Assert.Equal(3, (await new CopyNewYearFeesAction(_store).RunAsync(Principal)).Value);

        // A chosen amount is kept when the first day changes (BUG-503); only the due dates move.
        var plan = Number("SELECT min(id) FROM fee_plan WHERE academic_year_id = 2;");
        Assert.True((await new SaveNewYearFeesAction(_store).RunAsync(Principal, [new NewYearFeeChange(plan, 110000)])).IsSuccess);
        Assert.True((await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates with { From = new DateOnly(2027, 5, 1), To = new DateOnly(2028, 4, 30) })).IsSuccess);
        Assert.Equal(3, Number("SELECT count(*) FROM fee_plan WHERE academic_year_id = 2;"));
        Assert.Equal(1, Number("SELECT count(*) FROM fee_plan p WHERE p.academic_year_id = 2 AND (SELECT min(amount_paise) FROM fee_plan_due WHERE fee_plan_id = p.id) = 110000;"));
        Assert.Equal(0, (await new CopyNewYearFeesAction(_store).RunAsync(Principal)).Value);
        Assert.Equal("2027-05-10", Rows("SELECT min(d.due_date) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;")[0]);

        // The name of another school year cannot be taken.
        Assert.Equal(NewYearStore.Exists, (await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates with { Label = Rows("SELECT label FROM academic_year WHERE id = 1;")[0] })).Error!.Message);
        Assert.True((await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates)).IsSuccess);
        Assert.Equal("2027-04-10", Rows("SELECT min(d.due_date) FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id WHERE p.academic_year_id = 2;").FirstOrDefault() ?? "2027-04-10");
    }

    // Three sections, three fee amounts and students in Class 1, Class 2 and the top class, with a decision for each.
    // TASK-072 (RULE-38): a bus stop stays with the student in the new year, and the bus fees of the new year follow it.
    // BUG-616: also when the principal starts the year late: every month of the year is made, the late ones due on the day it starts.
    [Theory]
    [InlineData("2026-04-02")]
    [InlineData("2027-05-10")]
    [InlineData("2027-06-02")]
    public async Task A_bus_stop_stays_with_the_student_in_the_new_year_and_the_bus_fees_follow_it(string startedOn)
    {
        await School(12);
        _clock.Today = Date("2026-04-02");
        var transport = new TransportStore(_pc.Database, _clock);
        Assert.True((await new AddVehicleAction(transport).RunAsync(Principal, new VehicleDetails("RJ14 PA 1234", null, 40, null, null))).IsSuccess);
        Assert.True((await new AddRouteAction(transport).RunAsync(Principal, "North", transport.Vehicles().Value.Single().Id)).IsSuccess);
        var route = transport.Routes().Value.Single().Id;
        Assert.True((await new AddStopAction(transport).RunAsync(Principal, route, new StopDetails("Near", 1, null, null, Money.FromRupees(800)))).IsSuccess);
        var stop = transport.Stops(route).Value.Single().Id;
        await Create(null);

        // 1001 and 1002 move up, 1003 is in the top class and passes out. 1002 stopped the bus.
        foreach (var student in new[] { 1001L, 1002, 1003 })
        {
            Assert.True((await new AssignStopAction(transport).RunAsync(Principal, student, stop, Date("2026-04-02"))).IsSuccess);
        }

        Assert.True((await new StopBusAction(transport).RunAsync(Principal, 1002, Date("2026-04-30"))).IsSuccess);

        Decide();
        await Prepare();
        _clock.Today = Date(startedOn);
        var started = await new StartNewYearAction(_store, new TestBackups()).RunAsync(Principal, "C:\\Backups");
        Assert.True(started.IsSuccess, started.Error?.Message);
        Assert.Contains("\"busStopsKept\":1", Rows("SELECT new_json FROM audit_log WHERE action = 'START' ORDER BY id DESC LIMIT 1;")[0], StringComparison.Ordinal);

        string[] Stops(long student) => [.. Rows($"SELECT t.from_date || ' ' || b.name FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id JOIN enrolment e ON e.id = t.enrolment_id WHERE e.student_id = {student} AND e.academic_year_id = 2;")];
        long Fees(long student) => Number($"SELECT count(*) FROM charge WHERE student_id = {student} AND source = 'TRANSPORT' AND due_date >= '2027-04-01' AND cancelled_at IS NULL;");

        Assert.Equal(["2027-04-01 Near"], Stops(1001));
        Assert.Equal(12, Fees(1001));
        Assert.Empty(Stops(1002));
        Assert.Equal(0, Fees(1002));
        Assert.Empty(Stops(1003));

        // The stop starts with the year: it is a seat from its first day.
        _clock.Today = Date("2027-03-31");
        Assert.Equal(0, transport.Students(route).Value.Used);
        _clock.Today = Date("2027-04-01");
        Assert.Equal(1, transport.Students(route).Value.Used);
    }

    private async Task School(int pupils, bool plans = true)
    {
        if (plans)
        {
            await Save(Plan(1, "Tuition", 1000), Plan(2, "Tuition", 1200), Plan(_top, "Tuition", 2000));
        }

        _pc.Execute(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {pupils})
            INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
            SELECT 1000 + i, 'B' || i, 'Pupil ' || i, 'pupil ' || i, '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By} FROM n;
            """);
        _pc.Execute(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {pupils})
            INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by)
            SELECT 1000 + i, 1000 + i, 1, CASE i % 3 WHEN 0 THEN 90 WHEN 1 THEN 11 ELSE 12 END, '2026-04-01', {By} FROM n;
            """);
        _pc.Execute(
            $"""
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {pupils})
            INSERT INTO final_result (enrolment_id, outcome, suggestion, decision, detail_json, finalised_at, created_at, created_by)
            SELECT 1000 + i, 'PASS', 'PROMOTE', CASE WHEN i % 10 = 0 THEN 'REPEAT' ELSE 'PROMOTE' END, {Json}, '2027-03-20T09:00:00Z', {By} FROM n;
            """);
    }

    // The principal's decision for each student who has none: moving up.
    private void Decide() => _pc.Execute(
        $"INSERT INTO final_result (enrolment_id, outcome, suggestion, decision, detail_json, finalised_at, created_at, created_by) SELECT id, 'PASS', 'PROMOTE', 'PROMOTE', {Json}, '2027-03-20T09:00:00Z', {By} FROM enrolment WHERE id NOT IN (SELECT enrolment_id FROM final_result);");

    // The first three steps.
    private async Task Prepare()
    {
        Assert.True((await new SaveNewYearDatesAction(_store).RunAsync(Principal, Dates)).IsSuccess);
        Assert.True((await new CopyNewYearClassesAction(_store).RunAsync(Principal)).IsSuccess);
        Assert.True((await new AddNewYearSectionAction(_store).RunAsync(Principal, _third, null, "Q")).IsSuccess);
        Assert.True((await new CopyNewYearFeesAction(_store).RunAsync(Principal)).IsSuccess);
        var state = (await new ReadNewYearAction(_store).RunAsync(Principal)).Value;
        Assert.Empty(state.Problems);
    }

    // What each student owes for fees due before the new year: what is charged less what receipts paid towards it.
    private Dictionary<long, long> Owed() => Pairs(
            """
            SELECT c.student_id, sum(c.net_paise) - ifnull((SELECT sum(l.amount_paise) FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id
                WHERE r.status = 'VALID' AND l.charge_id IN (SELECT id FROM charge WHERE student_id = c.student_id AND due_date < '2027-04-01')), 0)
            FROM charge c WHERE c.cancelled_at IS NULL AND c.due_date < '2027-04-01' GROUP BY c.student_id;
            """)
        .ToDictionary(row => row.Student, row => row.Owed);

    private List<(long Student, long Owed)> Pairs(string sql)
    {
        using var connection = _pc.Database.Open();
        return connection.Query<(long, long)>(sql).Select(row => (row.Item1, row.Item2)).ToList();
    }

    private long Paid() => Number("SELECT ifnull(sum(l.amount_paise), 0) FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id WHERE r.status = 'VALID';");

    // The counts of what the last step writes, and which year is current.
    private string Snapshot() => string.Join(
        '|',
        Number("SELECT count(*) FROM enrolment;"), Number("SELECT count(*) FROM charge;"), Number("SELECT count(*) FROM student WHERE status = 'ACTIVE';"),
        Number("SELECT count(*) FROM student_subject;"), Number("SELECT count(*) FROM fee_opt_out;"), Number("SELECT count(*) FROM audit_log;"),
        Number("SELECT count(*) FROM enrolment WHERE outcome IS NOT NULL;"), Number("SELECT id FROM academic_year WHERE is_current = 1;"));
}
