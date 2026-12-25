using System.Security.Cryptography;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Licence;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-057, TEST-058, TEST-228, TEST-231 and the rules of TASK-021.</summary>
public sealed class SettingsTests : IDisposable
{
    private const string By = "'2026-12-25T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly ClassStore _classes;
    private readonly SchoolStore _school;
    private readonly HolidayStore _holidays;
    private readonly UnitOfWorkFactory _work;
    private readonly PcSettingsFile _here;

    public SettingsTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1;");
        var clock = new SystemClock();
        _classes = new ClassStore(_pc.Database, clock);
        _school = new SchoolStore(_pc.Database, clock);
        _holidays = new HolidayStore(_pc.Database, clock);
        _work = new UnitOfWorkFactory(_pc.Database, clock);
        _here = new PcSettingsFile(Path.Combine(_pc.Root, "pc.json"));
    }

    public void Dispose() => _pc.Dispose();

    // TEST-057
    [Theory]
    [InlineData(Role.Principal, true, true)]
    [InlineData(Role.Admin, false, true)]
    [InlineData(Role.Accountant, false, false)]
    [InlineData(Role.AdmissionClerk, false, false)]
    [InlineData(Role.Receptionist, false, false)]
    [InlineData(Role.Teacher, false, false)]
    public async Task Each_role_can_change_only_its_own_settings(Role role, bool principalOnes, bool adminOnes)
    {
        var user = new CurrentUser(1, "Someone", role);
        var page = _school.Read().Value;

        var school = await new SaveSchoolAction(_school).RunAsync(
            user, page.Profile with { Phone = "0141-222" }, page.Version, null, nameConfirmed: false);
        var security = await new SaveSecurityAction(_work).RunAsync(user, new SecuritySettings(5, true, 3));
        var holiday = await new AddHolidayAction(_holidays).RunAsync(
            user, new NewHoliday("Diwali", new(2026, 11, 8), new(2026, 11, 9), HolidayFor.Both), marksConfirmed: true);
        var weekly = await new SaveWeeklyOffAction(_work).RunAsync(user, [7, 6]);
        var printing = await new SavePrintingAction(_work, _here).RunAsync(
            user, new PcSettings("Office", ReceiptLayout.Thermal), receiptHindi: true);

        Assert.Equal(principalOnes, school.IsSuccess);
        Assert.Equal(principalOnes, security.IsSuccess);
        Assert.Equal(adminOnes, holiday.IsSuccess);
        Assert.Equal(principalOnes, (await new ReadSchoolAction(_school).RunAsync(user)).IsSuccess);
        Assert.Equal(principalOnes, (await new ReadSecurityAction(_work).RunAsync(user)).IsSuccess);
        Assert.Equal(adminOnes, (await new ReadHolidaysAction(_holidays).RunAsync(user)).IsSuccess);
        var there = _holidays.Read().Value;
        Assert.Equal(adminOnes ? 1 : 0, there.Count);
        var changed = await new ChangeHolidayAction(_holidays).RunAsync(
            user, adminOnes ? there[0].Id : 1, 1, new NewHoliday("Deepavali", new(2026, 11, 8), new(2026, 11, 9), HolidayFor.Both), true);
        Assert.Equal(adminOnes, changed.IsSuccess);
        var removed = await new RemoveHolidayAction(_holidays).RunAsync(
            user, adminOnes ? there[0].Id : 1, adminOnes ? 2 : 1);
        Assert.Equal(adminOnes, removed.IsSuccess);
        Assert.Equal(adminOnes ? 3 : 0, History("holiday"));
        Assert.Equal(adminOnes, weekly.IsSuccess);
        Assert.Equal(adminOnes, printing.IsSuccess);
        Assert.Equal(adminOnes, (await new ReadWeeklyOffAction(_work).RunAsync(user)).IsSuccess);
        Assert.Equal(principalOnes ? "5" : "10", Setting("security.auto_lock_minutes"));
        Assert.Equal(adminOnes ? "6,7" : "7", Setting("calendar.weekly_off_days"));
        Assert.Equal(adminOnes ? "ON" : "OFF", Setting("print.receipt_hindi"));
        Assert.Equal(adminOnes ? "Office" : null, _here.Read().Printer);
        Assert.Equal(principalOnes ? "0141-222" : "", _school.Read().Value.Profile.Phone);
    }

    // TEST-057, the bad values. One bad value saves none of the form.
    [Theory]
    [InlineData(0, 7, "Auto lock minutes must be from 1 to 60.")]
    [InlineData(61, 7, "Auto lock minutes must be from 1 to 60.")]
    [InlineData(5, -1, "The number of days cannot be below 0.")]
    public async Task A_bad_security_value_saves_nothing(int minutes, int days, string message)
    {
        var saved = await new SaveSecurityAction(_work).RunAsync(Principal, new SecuritySettings(minutes, true, days));

        Assert.Equal(message, saved.Error!.Message);
        Assert.Equal(("10", "OFF", "7"), (Setting("security.auto_lock_minutes"), Setting("security.teacher_logins"), Setting("security.attendance_edit_days")));
        Assert.Equal(0, History("app_setting"));
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 8 })]
    [InlineData(new[] { 7, 7 })]
    public async Task A_bad_weekly_off_is_refused(int[] days)
    {
        Assert.False((await new SaveWeeklyOffAction(_work).RunAsync(Principal, days)).IsSuccess);
        Assert.Equal("7", Setting("calendar.weekly_off_days"));
    }

    [Fact]
    public async Task Each_changed_setting_has_a_history_row_with_old_and_new_value()
    {
        var save = new SaveSecurityAction(_work);

        Assert.True((await save.RunAsync(Principal, new SecuritySettings(15, false, 7))).IsSuccess);
        Assert.True((await save.RunAsync(Principal, new SecuritySettings(15, false, 7))).IsSuccess);

        Assert.Equal(1, History("app_setting"));
        Assert.Equal(1, _pc.Read<long>(
            "SELECT count(*) FROM audit_log WHERE entity = 'app_setting' AND old_json LIKE '%\"10\"%' AND new_json LIKE '%\"15\"%';"));
        Assert.True((await new SavePrintingAction(_work, _here).RunAsync(
            Principal, new PcSettings("Office", ReceiptLayout.Thermal), false)).IsSuccess);
        Assert.Equal(1, History("pc_setting"));
        Assert.Contains("\"receiptLayout\": \"THERMAL\"", File.ReadAllText(Path.Combine(_pc.Root, "pc.json")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{\"receiptLayout\": 7}")]
    public void A_damaged_pc_file_gives_the_starting_values(string text)
    {
        File.WriteAllText(Path.Combine(_pc.Root, "pc.json"), text);

        Assert.Equal(new PcSettings(null, ReceiptLayout.A4), _here.Read());
    }

    // The school's details, its logo, and the check of the row version.
    [Fact]
    public async Task School_details_are_saved_with_history_and_a_stale_page_is_refused()
    {
        var page = _school.Read().Value;
        var save = new SaveSchoolAction(_school);
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

        var first = await save.RunAsync(
            Principal, page.Profile with { Name = " Sunrise  Public School " }, page.Version,
            new LogoChange(new LogoImage("logo.png", "image/png", png)), false);
        var second = await save.RunAsync(Principal, page.Profile with { Phone = "1" }, page.Version, null, false);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(ConcurrentChange.Message, second.Error!.Message);
        var after = _school.Read().Value;
        Assert.Equal(("Sunrise Public School", ""), (after.Profile.Name, after.Profile.Phone));
        Assert.Equal(png, after.Logo);
        Assert.Equal(1, History("school_profile"));

        Assert.True((await save.RunAsync(Principal, after.Profile, after.Version, new LogoChange(null), false)).IsSuccess);
        Assert.Null(_school.Read().Value.Logo);
    }

    [Theory]
    [InlineData("image/png", 100, false)]
    [InlineData("image/gif", 100, true)]
    [InlineData("image/png", 2097153, true)]
    public async Task A_logo_that_is_too_large_or_not_a_picture_is_refused(string type, int size, bool png)
    {
        var content = new byte[size];

        if (png)
        {
            new byte[] { 0x89, 0x50, 0x4E, 0x47 }.CopyTo(content, 0);
        }

        var page = _school.Read().Value;
        var saved = await new SaveSchoolAction(_school).RunAsync(
            Principal, page.Profile, page.Version, new LogoChange(new LogoImage("x", type, content)), false);

        Assert.Equal(SaveSchoolAction.LogoRefused, saved.Error!.Message);
        Assert.Null(_school.Read().Value.Logo);
    }

    // RULE-16 and DEC-35.
    [Fact]
    public async Task A_new_name_that_would_stop_the_licence_key_is_warned_about_first()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        _pc.Execute($"UPDATE school_profile SET licence_key = '{LicenceKey.Create("Sunrise School", signer)}';");
        var save = new SaveSchoolAction(_school, publicKey);
        var page = _school.Read().Value;
        var renamed = page.Profile with { Name = "Moonrise School" };

        var warned = await save.RunAsync(Principal, renamed, page.Version, null, nameConfirmed: false);
        Assert.Equal(SaveSchoolAction.NameWarning, warned.Error!.Message);
        Assert.Equal("Sunrise School", _school.Read().Value.Profile.Name);

        // Capitals only need no warning, and a confirmed change is saved.
        Assert.True((await save.RunAsync(Principal, page.Profile with { Name = "SUNRISE SCHOOL" }, page.Version, null, false)).IsSuccess);
        var now = _school.Read().Value;
        Assert.True((await save.RunAsync(Principal, renamed, now.Version, null, nameConfirmed: true)).IsSuccess);
        Assert.Equal("Moonrise School", _school.Read().Value.Profile.Name);
        Assert.DoesNotContain("licence", _pc.Read<string>("SELECT group_concat(ifnull(old_json,'') || ifnull(new_json,'')) FROM audit_log;"), StringComparison.OrdinalIgnoreCase);
    }

    // TEST-058
    [Theory]
    [InlineData(HolidayFor.Both, true)]
    [InlineData(HolidayFor.Students, true)]
    [InlineData(HolidayFor.Staff, false)]
    public async Task A_holiday_on_marked_days_asks_first_and_keeps_the_marks(HolidayFor who, bool asks)
    {
        _pc.Execute("DELETE FROM student_attendance; DELETE FROM attendance_register; DELETE FROM daily_staff_attendance;");
        _pc.Execute($"INSERT INTO attendance_register (id, class_section_id, attendance_date, created_at, created_by) VALUES (9, 1, '2026-08-15', {By});");
        _pc.Execute("INSERT INTO student_attendance (register_id, enrolment_id, status) VALUES (9, 1, 'PRESENT');");
        var add = new AddHolidayAction(_holidays);
        var holiday = new NewHoliday("Independence Day", new(2026, 8, 14), new(2026, 8, 16), who);

        var first = await add.RunAsync(Principal, holiday, marksConfirmed: false);

        Assert.Equal(asks ? AddHolidayAction.MarksThere : null, first.Error?.Message);
        Assert.Equal(asks ? 0 : 1, _holidays.Read().Value.Count);

        if (asks)
        {
            Assert.True((await add.RunAsync(Principal, holiday, marksConfirmed: true)).IsSuccess);
        }

        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM student_attendance;"));
        Assert.Equal(1, History("holiday"));
    }

    [Fact]
    public async Task A_holiday_is_removed_with_history_and_a_bad_one_is_refused()
    {
        var add = new AddHolidayAction(_holidays);
        Assert.False((await add.RunAsync(Principal, new NewHoliday(" ", new(2026, 1, 1), new(2026, 1, 1), HolidayFor.Both), true)).IsSuccess);
        Assert.False((await add.RunAsync(Principal, new NewHoliday("X", new(2026, 1, 2), new(2026, 1, 1), HolidayFor.Both), true)).IsSuccess);
        Assert.True((await add.RunAsync(Principal, new NewHoliday("Holi", new(2026, 3, 3), new(2026, 3, 3), HolidayFor.Staff), true)).IsSuccess);
        var holiday = Assert.Single(_holidays.Read().Value);
        Assert.Equal((HolidayFor.Staff, new DateOnly(2026, 3, 3)), (holiday.AppliesTo, holiday.From));

        var remove = new RemoveHolidayAction(_holidays);
        Assert.Equal(ConcurrentChange.Message, (await remove.RunAsync(Principal, holiday.Id, holiday.Version + 1)).Error!.Message);
        Assert.True((await remove.RunAsync(Principal, holiday.Id, holiday.Version)).IsSuccess);
        Assert.Empty(_holidays.Read().Value);
        Assert.Equal(2, History("holiday"));
    }

    [Fact]
    public async Task A_holiday_moved_onto_marked_days_asks_first_and_a_stale_change_is_refused()
    {
        _pc.Execute("DELETE FROM student_attendance; DELETE FROM attendance_register; DELETE FROM daily_staff_attendance;");
        _pc.Execute($"INSERT INTO attendance_register (class_section_id, attendance_date, created_at, created_by) VALUES (1, '2026-08-15', {By});");
        Assert.True((await new AddHolidayAction(_holidays).RunAsync(
            Principal, new NewHoliday("Break", new(2026, 8, 1), new(2026, 8, 2), HolidayFor.Both), false)).IsSuccess);
        var old = Assert.Single(_holidays.Read().Value);
        var change = new ChangeHolidayAction(_holidays);
        var moved = new NewHoliday("Break", new(2026, 8, 14), new(2026, 8, 16), HolidayFor.Students);

        var asked = await change.RunAsync(Principal, old.Id, old.Version, moved, marksConfirmed: false);
        Assert.Equal(AddHolidayAction.MarksThere, asked.Error!.Message);
        Assert.Equal(old, Assert.Single(_holidays.Read().Value));
        Assert.True((await change.RunAsync(Principal, old.Id, old.Version, moved, marksConfirmed: true)).IsSuccess);
        var stale = await change.RunAsync(Principal, old.Id, old.Version, moved with { Name = "Other" }, marksConfirmed: true);

        Assert.Equal(ConcurrentChange.Message, stale.Error!.Message);
        var now = Assert.Single(_holidays.Read().Value);
        Assert.Equal(("Break", new DateOnly(2026, 8, 14), HolidayFor.Students), (now.Name, now.From, now.AppliesTo));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'holiday' AND action = 'EDIT' AND old_json LIKE '%2026-08-01%' AND new_json LIKE '%2026-08-14%';"));
    }

    // TEST-228, sections.
    [Fact]
    public async Task Only_a_section_that_nobody_used_can_be_removed_and_any_can_be_renamed()
    {
        var setup = _classes.ReadClasses().Value;
        var one = setup.Classes[0].Id;
        var all = setup.Classes.Select(c => c.Id).ToList();
        Assert.True((await new SaveClassesAction(_classes).RunAsync(Principal, new ClassChanges(
            all, [new SectionRow(one, null, "B"), new SectionRow(one, null, "C"), new SectionRow(one, null, "D"), new SectionRow(one, null, "E")]))).IsSuccess);
        var sections = _classes.ReadClasses().Value.Sections.ToDictionary(s => s.Name);
        _pc.Execute($"INSERT INTO attendance_register (class_section_id, attendance_date, created_at, created_by) VALUES ({sections["C"].Id}, '2026-05-01', {By});");
        _pc.Execute($"INSERT INTO section_teacher (class_section_id, staff_id, created_at, created_by) VALUES ({sections["D"].Id}, 1, {By});");
        _pc.Execute($"UPDATE class_section SET class_teacher_id = 1 WHERE id = {sections["E"].Id};");

        // Section A has the seed's one student, who has left: that still counts.
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        var remove = new RemoveSectionAction(_classes);
        var level = setup.Classes[0].Name;

        foreach (var (name, why) in new[]
        {
            ("A", "a student is or was in it."),
            ("C", "attendance has been marked for it."),
            ("D", "a teacher is linked to it. Take the teacher off it first."),
            ("E", "a teacher is linked to it. Take the teacher off it first."),
        })
        {
            var refused = await remove.RunAsync(Principal, sections[name].Id, sections[name].Version);
            Assert.Equal($"Section {name} of {level} cannot be removed: {why}", refused.Error!.Message);
        }

        Assert.True((await remove.RunAsync(Principal, sections["B"].Id, sections["B"].Version)).IsSuccess);

        var rename = new RenameSectionAction(_classes);
        var taken = await rename.RunAsync(Principal, sections["C"].Id, sections["C"].Version, " a ");
        Assert.Equal($"There is already a section a in {level}.", taken.Error!.Message);
        Assert.True((await rename.RunAsync(Principal, sections["A"].Id, sections["A"].Version, "Rose")).IsSuccess);

        var after = _classes.ReadClasses().Value.Sections;
        Assert.Equal(["C", "D", "E", "Rose"], after.Select(s => s.Name));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'class_section' AND action = 'REMOVE';"));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'class_section' AND action = 'EDIT' AND old_json LIKE '%\"A\"%' AND new_json LIKE '%Rose%';"));
    }

    // TEST-228, subjects.
    [Fact]
    public async Task A_subject_is_refused_hidden_or_deleted_by_where_it_was_used()
    {
        var one = _classes.ReadClasses().Value.Classes[0].Id;
        var save = new SaveSubjectsAction(_classes);
        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            one, null,
            [new NewSubject("Studied", null, false), new NewSubject("Unused", null, false), new NewSubject("Taught", null, false), new NewSubject("Old", "पुराना", false)],
            [new StudiedSubject("Studied", false)]))).IsSuccess);
        var subjects = _classes.ReadSubjects(null, null).Value.Subjects.ToDictionary(s => s.Name);
        _pc.Execute($"INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by) VALUES (1, 1, {subjects["Taught"].Id}, {By});");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_closed, created_at, created_by) VALUES (7, '2025-26', '2025-04-01', '2026-03-31', 1, {By});");
        _pc.Execute($"INSERT INTO class_subject (academic_year_id, class_level_id, subject_id, sort_order, created_at, created_by) VALUES (7, {one}, {subjects["Old"].Id}, 1, {By});");
        var remove = new RemoveSubjectAction(_classes);

        var studied = await remove.RunAsync(Principal, subjects["Studied"].Id, subjects["Studied"].Version);
        var taught = await remove.RunAsync(Principal, subjects["Taught"].Id, subjects["Taught"].Version);
        Assert.True((await remove.RunAsync(Principal, subjects["Unused"].Id, subjects["Unused"].Version)).IsSuccess);
        Assert.True((await remove.RunAsync(Principal, subjects["Old"].Id, subjects["Old"].Version)).IsSuccess);

        Assert.Equal("Studied cannot be removed: a class studies it. Untick it for those classes first.", studied.Error!.Message);
        Assert.Equal("Taught cannot be removed: a teacher has it. Take it off the teacher first.", taught.Error!.Message);
        Assert.Equal(["Studied", "Taught"], _classes.ReadSubjects(null, null).Value.Subjects.Select(s => s.Name));
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM subject WHERE name = 'Unused';"));
        // Hidden, and still in the old year's records.
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM class_subject c JOIN subject s ON s.id = c.subject_id WHERE s.name = 'Old' AND s.is_active = 0;"));

        Assert.True((await save.RunAsync(Principal, new SubjectChanges(null, null, [new NewSubject("old", null, false)], []))).IsSuccess);
        var back = _classes.ReadSubjects(null, null).Value.Subjects.Single(s => s.Id == subjects["Old"].Id);
        Assert.Equal(("Old", "पुराना", false), (back.Name, back.HindiName, back.Activity));

        var rename = new RenameSubjectAction(_classes);
        var taken = await rename.RunAsync(Principal, back.Id, back.Version, "STUDIED", null);
        Assert.Equal("There is already a subject called STUDIED.", taken.Error!.Message);
        Assert.True((await rename.RunAsync(Principal, back.Id, back.Version, "Sanskrit", "संस्कृत")).IsSuccess);
        Assert.Contains(_classes.ReadSubjects(null, null).Value.Subjects, s => s is { Name: "Sanskrit", HindiName: "संस्कृत" });
        // Added, removed, hidden, returned, renamed.
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'subject' AND action = 'REMOVE';"));
        Assert.Equal(3, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'subject' AND action = 'EDIT';"));
    }

    // TEST-231 (DEC-47).
    [Fact]
    public async Task A_save_from_an_older_copy_of_the_classes_is_refused()
    {
        var first = _classes.ReadClasses().Value;
        var second = _classes.ReadClasses().Value;
        var all = first.Classes.Select(c => c.Id).ToList();
        var lkg = all[1];
        var save = new SaveClassesAction(_classes);

        Assert.True((await save.RunAsync(Principal, Changes(first, all.Where(id => id != lkg).ToList(), []))).IsSuccess);
        var stale = await save.RunAsync(Principal, Changes(second, all.Where(id => id != lkg).ToList(), [new SectionRow(all[2], null, "Z")]));

        Assert.Equal(ConcurrentChange.Message, stale.Error!.Message);
        Assert.DoesNotContain(_classes.ReadClasses().Value.Sections, s => s.Name == "Z");

        static ClassChanges Changes(ClassSetup read, List<long> used, List<SectionRow> added) =>
            new(used, added) { ReadVersions = read.Classes.ToDictionary(c => c.Id, c => c.Version) };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_from_an_older_copy_of_the_subjects_is_refused(bool removedByTheFirst)
    {
        var one = _classes.ReadClasses().Value.Classes[0].Id;
        var save = new SaveSubjectsAction(_classes);
        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            one, null, [new NewSubject("Maths", null, false)], [new StudiedSubject("Maths", false)]))).IsSuccess);
        var read = _classes.ReadSubjects(one, null).Value;

        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            one, null, [], removedByTheFirst ? [] : [new StudiedSubject("Maths", true)]) { ReadVersions = read.ReadVersions })).IsSuccess);
        var stale = await save.RunAsync(Principal, new SubjectChanges(
            one, null, [new NewSubject("Art", null, true)], [new StudiedSubject("Maths", false)]) { ReadVersions = read.ReadVersions });

        Assert.Equal(ConcurrentChange.Message, stale.Error!.Message);
        Assert.DoesNotContain(_classes.ReadSubjects(null, null).Value.Subjects, s => s.Name == "Art");
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.Accountant)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    public async Task Only_the_principal_can_rename_or_remove_a_section_or_a_subject(Role role)
    {
        var user = new CurrentUser(1, "Someone", role);
        var level = _classes.ReadClasses().Value.Classes[0].Id;
        _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by) SELECT id, {level}, 'Q', {By} FROM academic_year WHERE is_current = 1;");
        _pc.Execute($"INSERT INTO subject (name, kind, created_at, created_by) VALUES ('Zed', 'MAIN', {By});");
        var section = _classes.ReadClasses().Value.Sections.Single(one => one.Name == "Q");
        var subject = _classes.ReadSubjects(null, null).Value.Subjects.Single(one => one.Name == "Zed");

        Assert.False((await new RenameSectionAction(_classes).RunAsync(user, section.Id, section.Version, "R")).IsSuccess);
        Assert.False((await new RemoveSectionAction(_classes).RunAsync(user, section.Id, section.Version)).IsSuccess);
        Assert.False((await new RenameSubjectAction(_classes).RunAsync(user, subject.Id, subject.Version, "Y", null)).IsSuccess);
        Assert.False((await new RemoveSubjectAction(_classes).RunAsync(user, subject.Id, subject.Version)).IsSuccess);
    }

    [Fact]
    public void A_subject_only_a_teacher_had_in_a_closed_year_is_hidden_and_comes_back_with_history()
    {
        var level = _classes.ReadClasses().Value.Classes[0].Id;
        _pc.Execute($"INSERT INTO academic_year (label, start_date, end_date, is_closed, created_at, created_by) VALUES ('old', '2019-04-01', '2020-03-31', 1, {By});");
        _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by) SELECT id, {level}, 'Q', {By} FROM academic_year WHERE label = 'old';");
        _pc.Execute($"INSERT INTO subject (name, kind, created_at, created_by) VALUES ('Zed', 'MAIN', {By});");
        _pc.Execute($"INSERT INTO staff (staff_no, full_name, designation, joined_on, created_at, created_by) VALUES ('T1', 'Made Up', 'Teacher', '2019-04-01', {By});");
        _pc.Execute($"INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by) SELECT c.id, t.id, s.id, {By} FROM class_section c, staff t, subject s WHERE c.name = 'Q' AND t.staff_no = 'T1' AND s.name = 'Zed';");
        var subject = _classes.ReadSubjects(null, null).Value.Subjects.Single(one => one.Name == "Zed");

        Assert.True(_classes.RemoveSubject(subject.Id, subject.Version, Principal).IsSuccess);
        Assert.Equal(0, _pc.Read<long>("SELECT is_active FROM subject WHERE name = 'Zed';"));

        Assert.True(_classes.SaveSubjects(new SubjectChanges(null, null, [new NewSubject("Zed", null, false)], []), Principal).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'subject' AND old_json LIKE '%\"hidden\":true%' AND new_json LIKE '%\"hidden\":false%';"));
    }

    [Fact]
    public void A_removed_holiday_keeps_its_name_in_the_history()
    {
        Assert.True(_holidays.Add(new NewHoliday("Diwali", new(2026, 11, 8), new(2026, 11, 8), HolidayFor.Both), true, Principal).IsSuccess);
        var holiday = _holidays.Read().Value[0];

        Assert.True(_holidays.Remove(holiday.Id, holiday.Version, Principal).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'holiday' AND action = 'REMOVE' AND old_json LIKE '%Diwali%';"));
    }

    [Theory]
    [InlineData(HolidayFor.Staff, false)]
    [InlineData(HolidayFor.Both, false)]
    [InlineData(HolidayFor.Students, true)]
    public void A_holiday_on_marked_staff_days_asks_first(HolidayFor who, bool added)
    {
        _pc.Execute($"INSERT INTO staff (staff_no, full_name, designation, joined_on, created_at, created_by) VALUES ('T1', 'Made Up', 'Teacher', '2019-04-01', {By});");
        _pc.Execute($"INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, created_at, created_by) SELECT id, '2026-11-08', 'PRESENT', 'MANUAL', {By} FROM staff WHERE staff_no = 'T1';");

        Assert.Equal(added, _holidays.Add(new NewHoliday("Diwali", new(2026, 11, 7), new(2026, 11, 9), who), false, Principal).IsSuccess);
    }

    [Fact]
    public async Task Printer_settings_that_cannot_be_written_leave_no_history_and_no_change()
    {
        // A file where the folder should be, so nothing can be written there.
        var file = Path.Combine(_pc.Root, "a-file");
        File.WriteAllText(file, "x");

        var saved = await new SavePrintingAction(_work, new PcSettingsFile(Path.Combine(file, "pc.json")))
            .RunAsync(Principal, new PcSettings("Office", ReceiptLayout.Thermal), receiptHindi: true);

        Assert.False(saved.IsSuccess);
        Assert.Equal(0, History("pc_setting"));
        Assert.Equal("OFF", Setting("print.receipt_hindi"));
    }

    [Fact]
    public void A_new_logo_is_in_the_history()
    {
        var page = _school.Read().Value;
        var logo = new LogoChange(new LogoImage("logo.png", "image/png", [0x89, 0x50, 0x4E, 0x47]));

        Assert.True(_school.Save(page.Profile, page.Version, logo, Principal).IsSuccess);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'school_profile' AND old_json LIKE '%\"logoId\":null%' AND new_json LIKE '%\"logoId\":' || (SELECT logo_id FROM school_profile) || '%';"));
    }

    [Theory]
    [InlineData("MAIN", "a main subject")]
    [InlineData("ACTIVITY", "an activity")]
    public void A_hidden_subject_added_again_as_the_other_kind_is_refused_and_nothing_is_saved(string kind, string words)
    {
        var activity = kind == "ACTIVITY";
        _pc.Execute($"INSERT INTO subject (name, kind, is_active, created_at, created_by) VALUES ('Dance', '{kind}', 0, {By});");

        var refused = _classes.SaveSubjects(
            new SubjectChanges(null, null, [new NewSubject("Zed", null, false), new NewSubject("dance", null, !activity)], []), Principal);

        Assert.Equal($"Dance was used before as {words}. Add it as {words}, or use another name.", refused.Error!.Message);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM subject WHERE name = 'Zed' OR (name = 'Dance' AND is_active = 1);"));
        Assert.Equal(0, History("subject"));

        Assert.True(_classes.SaveSubjects(new SubjectChanges(null, null, [new NewSubject("Dance", null, activity)], []), Principal).IsSuccess);
        Assert.Equal(1, _pc.Read<long>($"SELECT count(*) FROM subject WHERE name = 'Dance' AND kind = '{kind}' AND is_active = 1;"));
    }

    private string Setting(string key) => _pc.Read<string>($"SELECT value FROM app_setting WHERE key = '{key}';");

    private long History(string entity) => _pc.Read<long>($"SELECT count(*) FROM audit_log WHERE entity = '{entity}';");
}
