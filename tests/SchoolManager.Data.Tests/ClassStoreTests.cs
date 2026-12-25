using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-056 and the rules of TASK-020.</summary>
public sealed class ClassStoreTests : IDisposable
{
    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly ClassStore _store;

    public ClassStoreTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1;");
        _store = new ClassStore(_pc.Database, new SystemClock());
    }

    public void Dispose() => _pc.Dispose();

    // TEST-056
    [Fact]
    public async Task Nursery_to_Class_12_with_streams_is_saved_and_shown_in_order()
    {
        var before = _store.ReadClasses().Value;
        var science = before.Streams.Single(s => s.Name == "Science").Id;
        var commerce = before.Streams.Single(s => s.Name == "Commerce").Id;
        var eleven = before.Classes.Single(c => c.Name == "Class 11").Id;
        var all = before.Classes.Select(c => c.Id).ToList();

        var saved = await new SaveClassesAction(_store).RunAsync(Principal, new ClassChanges(
            all,
            [new SectionRow(eleven, science, "B"), new SectionRow(eleven, science, "A"), new SectionRow(eleven, commerce, " A ")]));

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        var after = _store.ReadClasses().Value;
        Assert.Equal(
            ["Nursery", "LKG", "UKG", .. Enumerable.Range(1, 12).Select(n => $"Class {n}")],
            after.Classes.Select(c => c.Name));
        Assert.All(after.Classes, c => Assert.True(c.Used));
        Assert.Equal(
            [(science, "A"), (science, "B"), (commerce, "A")],
            after.Sections.Where(s => s.ClassId == eleven).Select(s => (s.StreamId!.Value, s.Name)));
    }

    // The acceptance criterion: Science and Commerce of one class study different subjects.
    [Fact]
    public async Task Each_stream_has_its_own_subjects_with_an_optional_mark()
    {
        var (eleven, science, commerce) = ElevenAndStreams();
        var save = new SaveSubjectsAction(_store);

        var first = await save.RunAsync(Principal, new SubjectChanges(
            eleven, science,
            [new NewSubject("Physics", "भौतिकी", false), new NewSubject("Yoga", "  ", true), new NewSubject("Accounts", null, false)],
            [new StudiedSubject("Physics", false), new StudiedSubject("Yoga", true)]));
        var second = await save.RunAsync(Principal, new SubjectChanges(
            eleven, commerce, [], [new StudiedSubject("Accounts", false)]));

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(second.IsSuccess, second.Error?.Message);
        var scienceSetup = _store.ReadSubjects(eleven, science).Value;
        Assert.Equal([new("Physics", false), new StudiedSubject("Yoga", true)], scienceSetup.Studied);
        Assert.Equal([new StudiedSubject("Accounts", false)], _store.ReadSubjects(eleven, commerce).Value.Studied);
        Assert.Contains(scienceSetup.Subjects, s => s is { Name: "Physics", HindiName: "भौतिकी", Activity: false });
        Assert.Contains(scienceSetup.Subjects, s => s is { Name: "Yoga", HindiName: null, Activity: true });

        // Unticked, and the mark taken off.
        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            eleven, science, [], [new StudiedSubject("Yoga", false)]))).IsSuccess);
        Assert.Equal([new StudiedSubject("Yoga", false)], _store.ReadSubjects(eleven, science).Value.Studied);
    }

    [Fact]
    public async Task A_repeated_section_or_subject_name_is_refused_and_nothing_is_saved()
    {
        var (eleven, science, commerce) = ElevenAndStreams();
        var all = _store.ReadClasses().Value.Classes.Select(c => c.Id).ToList();
        var classes = new SaveClassesAction(_store);
        Assert.True((await classes.RunAsync(Principal, new ClassChanges(all, [new SectionRow(eleven, science, "A")]))).IsSuccess);

        var repeated = await classes.RunAsync(Principal, new ClassChanges(
            all, [new SectionRow(eleven, commerce, "A"), new SectionRow(eleven, science, "a")]));
        var twice = await classes.RunAsync(Principal, new ClassChanges(
            all, [new SectionRow(eleven, null, "C"), new SectionRow(eleven, null, "C")]));

        Assert.Equal("There is already a section a in Class 11 Science.", repeated.Error!.Message);
        Assert.Equal("There is already a section C in Class 11.", twice.Error!.Message);
        Assert.Single(_store.ReadClasses().Value.Sections, s => s.ClassId == eleven);

        var subjects = new SaveSubjectsAction(_store);
        Assert.True((await subjects.RunAsync(Principal, new SubjectChanges(null, null, [new NewSubject("Hindi", null, false)], []))).IsSuccess);
        var again = await subjects.RunAsync(Principal, new SubjectChanges(
            null, null, [new NewSubject("Art", null, true), new NewSubject("hindi", null, false)], []));

        Assert.Equal("There is already a subject called hindi.", again.Error!.Message);
        Assert.DoesNotContain(_store.ReadSubjects(null, null).Value.Subjects, s => s.Name == "Art");
    }

    [Fact]
    public async Task A_class_with_students_cannot_be_hidden_and_an_empty_one_can()
    {
        // The test data has one student in section A of the first class.
        var classes = _store.ReadClasses().Value.Classes;
        var save = new SaveClassesAction(_store);
        var all = classes.Select(c => c.Id).ToList();

        var refused = await save.RunAsync(Principal, new ClassChanges(all.Skip(2).ToList(), []));

        Assert.Equal("Nursery has students, so it cannot be hidden.", refused.Error!.Message);
        Assert.All(_store.ReadClasses().Value.Classes, c => Assert.True(c.Used));

        Assert.True((await save.RunAsync(Principal, new ClassChanges(all.Where(id => id != all[1]).ToList(), []))).IsSuccess);
        Assert.Equal(["LKG"], _store.ReadClasses().Value.Classes.Where(c => !c.Used).Select(c => c.Name));
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'class_level' AND action = 'EDIT';"));
    }

    [Fact]
    public async Task A_subject_that_students_chose_stays_in_the_class()
    {
        var (eleven, _, _) = ElevenAndStreams();
        var save = new SaveSubjectsAction(_store);
        var one = _store.ReadClasses().Value.Classes[0].Id;
        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            one, null, [new NewSubject("Drawing", null, true)], [new StudiedSubject("Drawing", true)]))).IsSuccess);
        _pc.Execute("INSERT INTO student_subject (enrolment_id, class_subject_id, created_at, created_by) "
            + "SELECT 1, id, '2026-12-25T09:00:00Z', 1 FROM class_subject;");

        var refused = await save.RunAsync(Principal, new SubjectChanges(one, null, [], []));

        Assert.Equal("Drawing cannot be removed from this class: it already has students or marks.", refused.Error!.Message);
        Assert.Single(_store.ReadSubjects(one, null).Value.Studied);
        Assert.Empty(_store.ReadSubjects(eleven, null).Value.Studied);
    }

    [Fact]
    public async Task Without_a_school_year_classes_can_be_ticked_but_not_given_sections()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        var setup = _store.ReadClasses().Value;
        var all = setup.Classes.Select(c => c.Id).ToList();
        var save = new SaveClassesAction(_store);

        Assert.Null(setup.Year);
        Assert.True((await save.RunAsync(Principal, new ClassChanges(all.Where(id => id != all[^1]).ToList(), []))).IsSuccess);
        var refused = await save.RunAsync(Principal, new ClassChanges(all, [new SectionRow(all[0], null, "Z")]));
        Assert.Equal("The school year is not set up yet.", refused.Error!.Message);
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.Accountant)]
    [InlineData(Role.Teacher)]
    public async Task Only_the_principal_may_see_or_change_them(Role role)
    {
        var user = new CurrentUser(1, "Someone", role);

        Assert.False((await new ReadClassesAction(_store).RunAsync(user)).IsSuccess);
        Assert.False((await new SaveClassesAction(_store).RunAsync(user, new ClassChanges([], []))).IsSuccess);
        Assert.False((await new ReadSubjectsAction(_store).RunAsync(user, null, null)).IsSuccess);
        Assert.False((await new SaveSubjectsAction(_store).RunAsync(user, new SubjectChanges(null, null, [], []))).IsSuccess);
        Assert.All(_store.ReadClasses().Value.Classes, c => Assert.True(c.Used));
    }

    // BUG-097 (RULE-44).
    [Theory]
    [InlineData("Social  Science", "Social Science")]
    [InlineData("Hindi\u200B", "Hindi")]
    [InlineData("\u0958\u0932\u092E", "\u0915\u093C\u0932\u092E")]
    public async Task Typed_names_are_cleaned(string typed, string clean)
    {
        var saved = await new SaveSubjectsAction(_store).RunAsync(
            Principal, new SubjectChanges(null, null, [new NewSubject(typed, typed, false)], []));

        Assert.True(saved.IsSuccess);
        var subject = Assert.Single(_store.ReadSubjects(null, null).Value.Subjects);
        Assert.Equal((clean, clean), (subject.Name, subject.HindiName));
    }

    // BUG-107.
    [Fact]
    public async Task Only_students_of_now_keep_a_class_and_only_this_year_is_shown()
    {
        var (eleven, science, _) = ElevenAndStreams();
        var all = _store.ReadClasses().Value.Classes.Select(c => c.Id).ToList();
        var classes = new SaveClassesAction(_store);
        Assert.True((await classes.RunAsync(Principal, new ClassChanges(all, [new SectionRow(eleven, science, "Z")]))).IsSuccess);
        Assert.True((await new SaveSubjectsAction(_store).RunAsync(Principal, new SubjectChanges(
            eleven, science, [new NewSubject("Physics", null, false)], [new StudiedSubject("Physics", false)]))).IsSuccess);

        // The one student of Nursery leaves, so it can be hidden.
        _pc.Execute("UPDATE enrolment SET left_on = joined_on;");
        Assert.True((await classes.RunAsync(Principal, new ClassChanges(all.Skip(1).ToList(), []))).IsSuccess);

        // Next year starts with sections and subjects of its own.
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute("INSERT INTO academic_year (label, start_date, end_date, is_current, created_at, created_by) "
            + "VALUES ('2040-41', '2040-04-01', '2041-03-31', 1, '2026-12-25T09:00:00Z', 1);");
        Assert.Empty(_store.ReadClasses().Value.Sections);
        Assert.Empty(_store.ReadSubjects(eleven, science).Value.Studied);
    }

    [Fact]
    public async Task Students_of_a_closed_year_do_not_keep_a_class()
    {
        _pc.Execute("UPDATE academic_year SET is_closed = 1;");
        var all = _store.ReadClasses().Value.Classes.Select(c => c.Id).ToList();

        Assert.True((await new SaveClassesAction(_store).RunAsync(Principal, new ClassChanges(all.Skip(1).ToList(), []))).IsSuccess);
    }

    [Fact]
    public async Task A_subject_with_an_exam_stays_and_an_unused_one_is_recorded_as_removed()
    {
        var one = _store.ReadClasses().Value.Classes[0].Id;
        var save = new SaveSubjectsAction(_store);
        Assert.True((await save.RunAsync(Principal, new SubjectChanges(
            one, null,
            [new NewSubject("Maths", null, false), new NewSubject("Music", "संगीत", true)],
            [new StudiedSubject("Maths", false), new StudiedSubject("Music", false)]))).IsSuccess);
        const string By = "'2026-12-25T09:00:00Z', 1";
        _pc.Execute($"INSERT INTO exam (id, academic_year_id, name, sort_order, created_at, created_by) VALUES (1, 1, 'Term 1', 1, {By});");
        _pc.Execute($"INSERT INTO exam_class (id, exam_id, class_level_id, share_percent, grade_scale_id, created_at, created_by) VALUES (1, 1, {one}, 100, 1, {By});");
        _pc.Execute("INSERT INTO exam_subject (exam_class_id, class_subject_id, max_marks_x100, pass_marks_x100, created_at, created_by) "
            + $"SELECT 1, c.id, 10000, 3300, {By} FROM class_subject c JOIN subject s ON s.id = c.subject_id WHERE s.name = 'Maths';");

        var refused = await save.RunAsync(Principal, new SubjectChanges(one, null, [], []));
        var removed = await save.RunAsync(Principal, new SubjectChanges(one, null, [], [new StudiedSubject("Maths", false)]));

        Assert.Equal("Maths cannot be removed from this class: it already has students or marks.", refused.Error!.Message);
        Assert.True(removed.IsSuccess, removed.Error?.Message);
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'class_subject' AND action = 'REMOVE';"));
        // BUG-109: the history has the Hindi name too.
        Assert.Equal(1, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'subject' AND new_json LIKE '%संगीत%';"));
    }

    private (long Eleven, long Science, long Commerce) ElevenAndStreams()
    {
        var setup = _store.ReadClasses().Value;

        return (
            setup.Classes.Single(c => c.Name == "Class 11").Id,
            setup.Streams.Single(s => s.Name == "Science").Id,
            setup.Streams.Single(s => s.Name == "Commerce").Id);
    }
}
