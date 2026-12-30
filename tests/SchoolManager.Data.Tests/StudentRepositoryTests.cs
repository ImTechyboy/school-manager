using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-064, TEST-065 and the rules of TASK-024.</summary>
public sealed class StudentRepositoryTests : IDisposable
{
    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
    private static readonly byte[] Pdf = "%PDF-1.7 small"u8.ToArray();
    private static readonly DateOnly Born = new(2016, 2, 29);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly StudentRepository _store;
    private readonly Shrinker _photos = new();
    private readonly FixedClock _clock = new(new DateOnly(2026, 8, 10));
    private readonly long _section;
    private readonly long _optional;
    private readonly long _required;

    public StudentRepositoryTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute("UPDATE app_setting SET value = '2026-04-01' WHERE key = 'fees.start_date';");
        _pc.Execute(
            """
            INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by)
            SELECT y.id, l.id, 'Q', '2026-08-10T00:00:00Z', 1 FROM academic_year y, class_level l
            WHERE y.is_current = 1 AND l.name = 'Class 5';
            """);
        _pc.Execute(
            """
            INSERT INTO subject (name, kind, created_at, created_by) VALUES
                ('Sanskrit', 'MAIN', '2026-08-10T00:00:00Z', 1), ('Science Q', 'MAIN', '2026-08-10T00:00:00Z', 1);
            INSERT INTO class_subject
                (academic_year_id, class_level_id, subject_id, is_optional, sort_order, created_at, created_by)
            SELECT c.academic_year_id, c.class_level_id, s.id, s.name = 'Sanskrit', s.id, c.created_at, 1
            FROM class_section c, subject s WHERE c.name = 'Q' AND s.name IN ('Sanskrit', 'Science Q');
            """);
        _section = Number("SELECT id FROM class_section WHERE name = 'Q';");
        _optional = Number(
            "SELECT c.id FROM class_subject c JOIN subject s ON s.id = c.subject_id WHERE s.name = 'Sanskrit';");
        _required = Number(
            "SELECT c.id FROM class_subject c JOIN subject s ON s.id = c.subject_id WHERE s.name = 'Science Q';");
        _store = new StudentRepository(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    // TEST-064
    [Fact]
    public async Task Twins_with_one_phone_and_birth_date_are_warned_about_and_can_still_be_saved()
    {
        await Admit(New("Ravi Kumar"));

        // The same birth date and phone, another first name: not a duplicate, but suggested as a brother.
        var suggested = await new FindDuplicates(_store).SiblingsAsync(Principal, ["9876500000"]);
        Assert.Contains(suggested.Value, one => one.Name == "Ravi Kumar");
        var twin = await Admit(New("Ram Kumar"));
        Assert.NotNull(twin.StudentId);
        Assert.Empty(twin.Duplicates);

        // Twins with one first name are.
        var warned = await Admit(New("ravi  Prasad"));
        Assert.Null(warned.StudentId);
        Assert.Equal([DuplicateReason.SamePhoneAndFirstName], Assert.Single(warned.Duplicates).Reasons);
        Assert.Equal(2, Number("SELECT count(*) FROM student WHERE full_name IN ('Ravi Kumar', 'Ram Kumar', 'ravi Prasad');"));

        var saved = await Admit(New("ravi  Prasad"), continueAnyway: true);
        Assert.NotNull(saved.StudentId);
    }

    [Fact]
    public async Task The_same_name_and_birth_date_is_a_possible_duplicate()
    {
        var first = await Admit(New("Meena", phone: "9000000001"));

        var warned = await Admit(New(" MEENA ", phone: "9000000002"));

        var found = Assert.Single(warned.Duplicates);
        Assert.Equal([DuplicateReason.SameNameAndBirthDate], found.Reasons);
        Assert.Equal((first.StudentId!.Value, "Class 5 Q"), (found.Student.Id, found.Student.ClassName));
    }

    // TEST-065
    [Fact]
    public async Task The_same_SRN_or_APAAR_ID_is_refused_with_a_plain_message()
    {
        await Admit(New("Anil", phone: "9000000001", srn: "AB123"));

        var refused = await Action().RunAsync(Principal, New("Sunil", phone: "9000000002", srn: " ab123 "), continueAnyway: true);

        Assert.Equal("Another student already has this SRN or APAAR ID.", refused.Error?.Message);
        Assert.Equal(1, Number("SELECT count(*) FROM student WHERE srn_apaar_id IS NOT NULL;"));
    }

    [Fact]
    public async Task An_admission_saves_the_student_parents_enrolment_subject_files_and_history()
    {
        var admission = New("Asha  Devi", phone: "+91 98765 43210") with
        {
            OptionalSubjectIds = [_optional],
            Photo = [9, 9, 9],
            Documents = [new DocumentFile("Birth certificate", @"C:\Users\x\birth.pdf", Pdf)],
        };
        admission = admission with { Student = admission.Student with { NameHindi = "आशा" } };

        var saved = await Admit(admission);

        Assert.Equal("0001", saved.AdmissionNo);
        Assert.Equal("asha devi आशा 0001 9876543210", Text("SELECT search_text FROM student WHERE admission_no = '0001';"));
        Assert.Equal("2026-08-10|1", Text("SELECT joined_on || '|' || is_new_admission FROM enrolment ORDER BY id DESC LIMIT 1;"));
        Assert.Equal("birth.pdf", Text("SELECT file_name FROM attachment WHERE kind = 'DOCUMENT';"));
        var record = _store.Read(saved.StudentId!.Value).Value;
        Assert.True(record.HasPhoto);
        Assert.Equal(["Birth certificate"], record.Documents);
        Assert.Equal([_optional], record.OptionalSubjectIds);
        var parent = Assert.Single(record.Parents);
        Assert.True(parent.IsMain);
        Assert.Equal("9876543210", parent.Phone);
        Assert.Equal(
            ["student", "guardian", "enrolment"],
            Rows("SELECT entity FROM audit_log WHERE action = 'ADD' AND entity IN ('student','guardian','enrolment') ORDER BY id DESC LIMIT 3;")
                .AsEnumerable().Reverse());

        // With two sections in the class, each student is stored in, and read back from, the section that was chosen (TEST-247).
        _pc.Execute(
            """
            INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by)
            SELECT y.id, l.id, 'R', '2026-08-10T00:00:00Z', 1 FROM academic_year y, class_level l
            WHERE y.is_current = 1 AND l.name = 'Class 5';
            """);
        var other = Number("SELECT id FROM class_section WHERE name = 'R';");
        var second = await Admit(New("Bina Devi", phone: "+91 91234 56780") with { ClassSectionId = other });
        Assert.Equal(
            [_section, other],
            [record.ClassSectionId, _store.Read(second.StudentId!.Value).Value.ClassSectionId]);
        Assert.Equal(
            [_section, other],
            Rows("SELECT class_section_id FROM enrolment WHERE student_id IN (@a, @b) ORDER BY id;".Replace("@a", record.Id.ToString()).Replace("@b", second.StudentId!.Value.ToString()))
                .AsEnumerable().Select(long.Parse));
    }

    [Fact]
    public async Task An_admission_number_that_is_taken_is_skipped_and_never_used_again()
    {
        await Admit(New("One", phone: "9000000001"));
        _pc.Execute("UPDATE student SET admission_no = '0002' WHERE admission_no = '0001';");

        var next = await Admit(New("Two", phone: "9000000002"));

        Assert.Equal("0003", next.AdmissionNo);
    }

    [Fact]
    public async Task A_student_admitted_in_an_earlier_year_joins_on_the_first_day_of_this_one()
    {
        var admission = New("Old Student");
        admission = admission with { Student = admission.Student with { AdmissionDate = new DateOnly(2022, 6, 1) } };

        await Admit(admission);

        Assert.Equal("2026-04-01|0", Text("SELECT joined_on || '|' || is_new_admission FROM enrolment ORDER BY id DESC LIMIT 1;"));
    }

    [Theory]
    [InlineData("name", "Enter the student's name.")]
    [InlineData("future", "Date of birth cannot be in the future.")]
    [InlineData("phone", "Enter a 10-digit phone number.")]
    [InlineData("parent", "Enter one parent's name and phone number.")]
    [InlineData("class", "Choose a class and section.")]
    [InlineData("subject", "Choose optional subjects of this class.")]
    [InlineData("big", "This file is larger than 2 MB.")]
    [InlineData("type", "Only JPG, PNG or PDF files can be added.")]
    [InlineData("cardlong", "The address for the ID card can have 28 characters at most.")]
    [InlineData("cardempty", "Enter the address for the ID card.")]
    [InlineData("cardletters", "Use English or Hindi letters. Other letters cannot be printed.")]
    [InlineData("house", "Choose a house of the school.")]
    public async Task What_is_missing_or_wrong_is_refused_and_nothing_is_saved(string wrong, string message)
    {
        var good = New("Kiran");
        var admission = wrong switch
        {
            "name" => good with { Student = good.Student with { FullName = " \u200B " } },
            "future" => good with { Student = good.Student with { DateOfBirth = new DateOnly(2026, 8, 11) } },
            "phone" => New("Kiran", phone: "12345"),
            "parent" => good with { Parents = [] },
            "class" => good with { ClassSectionId = 999_999 },
            "subject" => good with { OptionalSubjectIds = [_required] },
            "cardlong" => good with { Student = good.Student with { Address = "12 Main Road", IdCardAddress = new string('A', 29), IdCardAddressByHand = true } },
            "cardempty" => good with { Student = good.Student with { Address = "12 Main Road", IdCardAddress = " ", IdCardAddressByHand = true } },
            "cardletters" => good with { Student = good.Student with { IdCardAddress = "\u4E2D", IdCardAddressByHand = true } },
            "house" => good with { Student = good.Student with { HouseId = 999 } },
            "big" => good with { Documents = [new DocumentFile("Paper", "a.pdf", [.. Pdf, .. new byte[2 * 1024 * 1024]])] },
            _ => good with { Documents = [new DocumentFile("Paper", "a.pdf", [1, 2, 3])] },
        };
        var before = Number("SELECT count(*) FROM student;");

        var result = await Action().RunAsync(Principal, admission);

        Assert.Equal(message, result.Error?.Message);
        Assert.Equal(before, Number("SELECT count(*) FROM student;"));
        Assert.Equal(0, Number("SELECT count(*) FROM number_series WHERE series = 'ADMISSION' AND next_number > 1;"));
    }

    [Fact]
    public async Task Confirmed_brothers_and_sisters_share_one_family()
    {
        var first = await Admit(New("Anu", phone: "9000000001"));
        var finder = new FindDuplicates(_store);

        var suggested = await finder.SiblingsAsync(Principal, ["+91 90000 00001", "", null]);
        var second = await Admit(New("Binu", phone: "9000000001") with { SiblingIds = [first.StudentId!.Value] });
        var third = await Admit(New("Cinu", phone: "9000000001") with { SiblingIds = [second.StudentId!.Value] });

        Assert.Equal(first.StudentId, Assert.Single(suggested.Value).Id);
        Assert.Equal(1, Number("SELECT count(DISTINCT family_id) FROM student WHERE full_name IN ('Anu','Binu','Cinu');"));
        Assert.Equal(2, _store.Read(third.StudentId!.Value).Value.Siblings.Count);
    }

    [Fact]
    public async Task Students_of_two_families_are_not_merged()
    {
        var a = await Admit(New("A", phone: "9000000001"));
        await Admit(New("B", phone: "9000000002") with { SiblingIds = [a.StudentId!.Value] });
        var c = await Admit(New("C", phone: "9000000003"));
        var d = await Admit(New("D", phone: "9000000004") with { SiblingIds = [c.StudentId!.Value] });

        var refused = await Action().RunAsync(
            Principal, New("E", phone: "9000000005") with { SiblingIds = [a.StudentId!.Value, d.StudentId!.Value] });

        Assert.Equal("These students are already in different families, so they cannot be linked.", refused.Error?.Message);
        Assert.Equal(0, Number("SELECT count(*) FROM student WHERE full_name = 'E';"));
    }

    // The acceptance criterion: old and new values for every edit.
    [Fact]
    public async Task An_edit_keeps_old_and_new_values_and_updates_the_search_text()
    {
        var id = (await Admit(New("Asha", phone: "9000000001"))).StudentId!.Value;
        var record = (await Editor().ReadAsync(Principal, id)).Value;
        var change = new StudentChange(
            id, record.RowVersion,
            record.Student with { FullName = "Asha Rani", Address = "12 Main Road" },
            [record.Parents[0] with { Phone = "9000000009", IsMain = false }, new ParentDetails(ParentRelation.Mother, "Sita", "9000000008", IsMain: true)],
            OptionalSubjectIds: [_optional]);

        var saved = await Editor().RunAsync(Principal, change);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(
            """{"name":"Asha","address":"","idCardAddress":""}|{"name":"Asha Rani","address":"12 Main Road","idCardAddress":"12 Main Road"}""",
            Text("SELECT old_json || '|' || new_json FROM audit_log WHERE action = 'EDIT' AND entity = 'student';"));
        Assert.Equal(
            """{"phone":"9000000001","mainContact":true}|{"phone":"9000000009","mainContact":false}""",
            Text("SELECT old_json || '|' || new_json FROM audit_log WHERE action = 'EDIT' AND entity = 'guardian';"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE action = 'EDIT' AND entity = 'student_subject';"));
        Assert.Equal("asha rani 0001 9000000009 9000000008", Text("SELECT search_text FROM student WHERE admission_no = '0001';"));
        var after = _store.Read(id).Value;
        Assert.Equal(record.RowVersion + 1, after.RowVersion);
        Assert.Equal("Sita", Assert.Single(after.Parents, parent => parent.IsMain).Name);

        // The same version again is out of date.
        var late = await Editor().RunAsync(Principal, change);
        Assert.Equal("Someone else changed this. Reload and try again.", late.Error?.Message);
    }

    [Fact]
    public async Task Saving_without_a_change_writes_nothing()
    {
        var id = (await Admit(New("Asha") with { OptionalSubjectIds = [_optional] })).StudentId!.Value;
        var record = _store.Read(id).Value;
        var rows = Number("SELECT count(*) FROM audit_log;");

        var saved = await Editor().RunAsync(
            Principal, new StudentChange(id, record.RowVersion, record.Student, record.Parents, record.OptionalSubjectIds));

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(rows, Number("SELECT count(*) FROM audit_log;"));
        Assert.Equal(record.RowVersion, _store.Read(id).Value.RowVersion);
    }

    [Fact]
    public async Task A_saved_parent_cannot_be_removed_and_a_corrected_admission_date_moves_the_joining_day()
    {
        var id = (await Admit(New("Asha"))).StudentId!.Value;
        var record = _store.Read(id).Value;

        var removed = await Editor().RunAsync(
            Principal,
            new StudentChange(id, record.RowVersion, record.Student, [new ParentDetails(ParentRelation.Mother, "Sita", "9000000002")]));
        var moved = await Editor().RunAsync(
            Principal,
            new StudentChange(
                id, record.RowVersion, record.Student with { AdmissionDate = new DateOnly(2025, 5, 1) }, record.Parents));

        Assert.Equal("A saved parent cannot be removed.", removed.Error?.Message);
        Assert.True(moved.IsSuccess, moved.Error?.Message);
        Assert.Equal("2026-04-01|0", Text("SELECT joined_on || '|' || is_new_admission FROM enrolment ORDER BY id DESC LIMIT 1;"));
    }

    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Admin, true)]
    [InlineData(Role.AdmissionClerk, true)]
    [InlineData(Role.Accountant, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_the_roles_of_the_table_can_admit(Role role, bool allowed)
    {
        var user = new CurrentUser(1, "System", role);

        var result = await Action().RunAsync(user, New("Asha"));

        Assert.Equal(allowed, result.IsSuccess);
    }

    // BUG-086
    [Fact]
    public async Task A_student_already_in_a_family_can_get_one_more_brother_or_sister()
    {
        var a = await Saved("Anu", "9000000001");
        var b = await Saved("Binu", "9000000001");
        var c = await Saved("Cinu", "9000000001");

        Assert.True((await Change(a, one => one with { SiblingIds = [b] })).IsSuccess);
        Assert.True((await Change(a, one => one with { SiblingIds = [b, c] })).IsSuccess);

        Assert.Equal(2, _store.Read(a).Value.Siblings.Count);
    }

    // BUG-088
    [Theory]
    [InlineData("0987654321")]
    [InlineData("+91 0987654321")]
    [InlineData("0000000000")]
    public void A_leading_0_is_never_one_of_the_10_digits(string typed) =>
        Assert.False(SchoolManager.Domain.Students.PhoneNumber.TryDigits(typed, out _));

    // BUG-090
    [Theory]
    [InlineData("2062-08-10")]
    [InlineData("2027-04-01")]
    [InlineData("2010-01-01")]
    public async Task An_impossible_admission_date_is_refused(string typed)
    {
        var day = DateOnly.ParseExact(typed, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var id = await Saved("Anu", "9000000001");
        var next = New("Binu", phone: "9000000002");

        Assert.False((await Action().RunAsync(Principal, next with { Student = next.Student with { AdmissionDate = day } })).IsSuccess);
        Assert.False((await Change(id, one => one with { Student = one.Student with { AdmissionDate = day } })).IsSuccess);
    }

    // BUG-092
    [Fact]
    public async Task The_joining_day_never_moves_past_the_leaving_day()
    {
        var id = await Saved("Anu", "9000000001");
        _pc.Execute($"UPDATE student SET status = 'LEFT', left_on = '2026-09-01' WHERE id = {id};");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-09-01' WHERE student_id = {id};");

        Assert.False((await Change(id, one => one with { Student = one.Student with { AdmissionDate = new DateOnly(2026, 10, 1) } })).IsSuccess);
    }
    // Helpers for the tests from QA
    private async Task<long> Saved(string name, string phone) =>
        (await Admit(New(name, phone: phone), continueAnyway: true)).StudentId!.Value;

    private async Task<Result> Change(long id, Func<StudentChange, StudentChange> change)
    {
        var saved = _store.Read(id).Value;
        return await Editor().RunAsync(Principal, change(new StudentChange(id, saved.RowVersion, saved.Student, saved.Parents)));
    }

    // BUG-094
    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Admin, true)]
    [InlineData(Role.AdmissionClerk, true)]
    [InlineData(Role.Accountant, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_the_roles_of_the_table_can_edit(Role role, bool allowed)
    {
        var id = await Saved("Anu", "9000000001");
        var saved = _store.Read(id).Value;
        var change = new StudentChange(id, saved.RowVersion, saved.Student with { Address = "New" }, saved.Parents);

        Assert.Equal(allowed, (await Editor().RunAsync(new CurrentUser(1, "System", role), change)).IsSuccess);
    }

    [Fact]
    public async Task An_edited_phone_is_cleaned_and_a_wrong_one_is_refused()
    {
        var id = await Saved("Anu", "9000000001");

        Assert.False((await Change(id, one => one with { Parents = [one.Parents[0] with { Phone = "123" }] })).IsSuccess);
        Assert.True((await Change(id, one => one with { Parents = [one.Parents[0] with { Phone = "+91 90000 00007" }] })).IsSuccess);
        Assert.Equal("9000000007", _store.Read(id).Value.Parents[0].Phone);
    }

    [Theory]
    [InlineData("9000000002", "\u0930\u093E\u092E \u0932\u093E\u0932")]
    [InlineData("9000000001", "\u0930\u093E\u092E \u0938\u093F\u0902\u0939")]
    public async Task The_Hindi_name_alone_can_show_a_possible_duplicate(string phone, string hindi)
    {
        var first = New("Ram Lal", phone: "9000000001");
        await Admit(first with { Student = first.Student with { NameHindi = "\u0930\u093E\u092E \u0932\u093E\u0932" } });
        var second = New("Another Spelling", phone: phone);

        var warned = await Admit(second with { Student = second.Student with { NameHindi = hindi } });

        Assert.Single(warned.Duplicates);
    }

    [Fact]
    public async Task A_linked_brother_or_sister_gets_a_history_row_and_a_new_version()
    {
        var a = await Saved("Anu", "9000000001");
        var b = await Saved("Binu", "9000000001");
        var before = _store.Read(b).Value.RowVersion;

        await Change(a, one => one with { SiblingIds = [b] });

        Assert.Equal(before + 1, _store.Read(b).Value.RowVersion);
        Assert.Contains("familyId", Text(
            $"SELECT new_json FROM audit_log WHERE action = 'LINK' AND entity = 'student' AND entity_id = {b};"), StringComparison.Ordinal);
        Assert.DoesNotContain("null", Text(
            $"SELECT new_json FROM audit_log WHERE action = 'LINK' AND entity = 'student' AND entity_id = {b};"), StringComparison.Ordinal);
    }

    // DEC-50
    [Fact]
    public async Task The_main_contact_needs_a_phone_on_admission_and_after_every_edit()
    {
        ParentDetails[] parents =
        [
            new(ParentRelation.Father, "Mohan", "9000000001"),
            new(ParentRelation.Mother, "Sita", null, IsMain: true),
        ];

        var refused = await Action().RunAsync(Principal, New("Anu") with { Parents = parents });
        var id = await Saved("Anu", "9000000001");
        var cleared = await Change(id, one => one with
        {
            Parents = [one.Parents[0] with { Phone = null }, new ParentDetails(ParentRelation.Mother, "Sita", "9000000002")],
        });
        var moved = await Change(id, one => one with
        {
            Parents = [one.Parents[0] with { IsMain = false }, new ParentDetails(ParentRelation.Mother, "Sita", null, IsMain: true)],
        });

        Assert.Equal("The main contact needs a phone number.", refused.Error?.Message);
        Assert.Equal("The main contact needs a phone number.", cleared.Error?.Message);
        Assert.Equal("The main contact needs a phone number.", moved.Error?.Message);
        Assert.Equal("9000000001", _store.Read(id).Value.Parents[0].Phone);
    }

    // TEST-233
    [Fact]
    public async Task A_phone_with_two_zeros_in_front_is_refused_and_file_names_are_saved_clean()
    {
        var before = Number("SELECT count(*) FROM student;");
        var refused = await Action().RunAsync(Principal, New("Asha", phone: "00987654321"));
        Assert.Equal(StudentMessages.WrongPhone, refused.Error?.Message);
        Assert.Equal(before, Number("SELECT count(*) FROM student;"));

        const string typed = "  birth \u200B  certificate.pdf ";
        var saved = await Admit(New("Asha") with { Documents = [new DocumentFile("Birth", @"C:\papers\" + typed, Pdf)] });
        var record = _store.Read(saved.StudentId!.Value).Value;
        var edited = await Editor().RunAsync(
            Principal,
            new StudentChange(
                record.Id, record.RowVersion, record.Student, record.Parents, NewDocuments: [new DocumentFile("Again", typed, Pdf)]));

        Assert.True(edited.IsSuccess, edited.Error?.Message);
        Assert.Equal(
            ["birth certificate.pdf", "birth certificate.pdf"],
            Rows("SELECT file_name FROM attachment WHERE kind = 'DOCUMENT' ORDER BY id;"));
    }

    // DEC-71
    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Admin, true)]
    [InlineData(Role.AdmissionClerk, true)]
    [InlineData(Role.Accountant, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Whoever_may_admit_sees_the_fees_of_the_class_before_saving(Role role, bool allowed)
    {
        var shown = await new PreviewAdmissionAction(_store).RunAsync(
            new CurrentUser(1, "System", role), new AdmissionPlan(null, null, null, []));

        Assert.Equal(allowed, shown.IsSuccess);
    }

    // TASK-087 (DEC-125): the card address follows the full address until a user types it; houses are kept.
    [Fact]
    public async Task The_card_address_is_a_cut_copy_until_typed_by_hand_and_a_house_stays_on_its_students()
    {
        const string long_ = "House 214, Gandhi Nagar, Near Water Tank, Jaipur";
        var houses = new HouseStore(_pc.Database, _clock);
        var asked = await new AddHouseAction(houses).RunAsync(Principal, "Ashoka", HouseColour.Red);
        Assert.True(asked.IsSuccess, asked.Error?.Message);
        Assert.Equal(HouseRules.NameTaken, (await new AddHouseAction(houses).RunAsync(Principal, " ashoka ", HouseColour.Blue)).Error?.Message);
        Assert.Equal(HouseRules.LongName, (await new AddHouseAction(houses).RunAsync(Principal, new string('A', 31), HouseColour.Blue)).Error?.Message);
        Assert.False((await new AddHouseAction(houses).RunAsync(new CurrentUser(2, "Clerk", Role.AdmissionClerk), "Bose", HouseColour.Green)).IsSuccess);
        var ashoka = houses.Read().Value.Single();

        // A new student: the copy is cut at the end of a word within 28 characters, and the full address is never changed.
        var first = await Admit(New("Asha") with { Student = New("Asha").Student with { Address = long_, HouseId = ashoka.Id } });
        Assert.Equal("House 214, Gandhi Nagar,|0|0", Text($"SELECT id_card_address || '|' || id_card_address_by_hand || '|' || id_card_address_check FROM student WHERE id = {first.StudentId};"));
        Assert.Equal(long_, Text($"SELECT address FROM student WHERE id = {first.StudentId};"));
        Assert.Equal("Ashoka", Text($"SELECT json_extract(new_json, '$.house') FROM audit_log WHERE action = 'ADD' AND entity = 'student' AND entity_id = {first.StudentId};"));

        // The full address changes: the copy follows it, while nobody has typed it.
        var record = _store.Read(first.StudentId!.Value).Value;
        Assert.Equal(1, houses.Read().Value.Single().Students);
        Assert.True((await Editor().RunAsync(Principal, new StudentChange(record.Id, record.RowVersion, record.Student with { Address = "7 Park Street, Ajmer" }, record.Parents))).IsSuccess);
        Assert.Equal("7 Park Street, Ajmer", Text($"SELECT id_card_address FROM student WHERE id = {record.Id};"));

        // Typed by hand: it stays, and a new full address only asks for a check.
        record = _store.Read(record.Id).Value;
        Assert.True((await Editor().RunAsync(Principal, new StudentChange(record.Id, record.RowVersion, record.Student with { IdCardAddress = "Park St, Ajmer", IdCardAddressByHand = true }, record.Parents))).IsSuccess);
        Assert.Equal("Park St, Ajmer|1|0", Text($"SELECT id_card_address || '|' || id_card_address_by_hand || '|' || id_card_address_check FROM student WHERE id = {record.Id};"));
        record = _store.Read(record.Id).Value;
        Assert.True((await Editor().RunAsync(Principal, new StudentChange(record.Id, record.RowVersion, record.Student with { Address = "9 Lake Road, Udaipur", IdCardAddressByHand = false }, record.Parents))).IsSuccess);
        Assert.Equal("Park St, Ajmer|1|1", Text($"SELECT id_card_address || '|' || id_card_address_by_hand || '|' || id_card_address_check FROM student WHERE id = {record.Id};"));
        Assert.True(_store.Read(record.Id).Value.Student.IdCardAddressCheck);

        // BUG-528: "This address is right" sends the text as typed by hand, and the check mark goes.
        record = _store.Read(record.Id).Value;
        Assert.True((await Editor().RunAsync(Principal, new StudentChange(record.Id, record.RowVersion, record.Student with { IdCardAddressByHand = true }, record.Parents))).IsSuccess);
        Assert.Equal("Park St, Ajmer|1|0", Text($"SELECT id_card_address || '|' || id_card_address_by_hand || '|' || id_card_address_check FROM student WHERE id = {record.Id};"));
        Assert.False(_store.Read(record.Id).Value.Student.IdCardAddressCheck);

        // A house in use can be made inactive: its students keep it, a new student cannot get it, and it is never deleted.
        var off = await new SetHouseActiveAction(houses).RunAsync(Principal, ashoka.Id, ashoka.Version, false);
        Assert.True(off.IsSuccess, off.Error?.Message);
        record = _store.Read(record.Id).Value;
        Assert.Equal(ashoka.Id, record.Student.HouseId);
        Assert.True((await Editor().RunAsync(Principal, new StudentChange(record.Id, record.RowVersion, record.Student with { Category = "General" }, record.Parents))).IsSuccess);
        Assert.Equal(new HouseChoice(ashoka.Id, "Ashoka", HouseColour.Red, false), houses.Choices(ashoka.Id).Value.Single());
        Assert.Empty(houses.Choices(null).Value);
        Assert.Equal(StudentMessages.NoHouse, (await Action().RunAsync(Principal, New("Rita") with { Student = New("Rita").Student with { HouseId = ashoka.Id } })).Error?.Message);

        // Hindi counts as characters, not bytes: 28 at most.
        var hindi = await Admit(New("Sita") with { Student = New("Sita").Student with { Address = "मकान नंबर 12 गांधी नगर जयपुर राजस्थान भारत" } });
        Assert.InRange(IdCardAddress.Length(Text($"SELECT id_card_address FROM student WHERE id = {hindi.StudentId};")), 1, IdCardAddress.Longest);

        // An address with no space in its first 28 characters is cut at 28, and no address is saved empty with the check flag.
        var solid = await Admit(New("Mira") with { Student = New("Mira").Student with { Address = new string('B', 40) } });
        Assert.Equal(new string('B', 28), Text($"SELECT id_card_address FROM student WHERE id = {solid.StudentId};"));
        var none = await Admit(New("Zoya"));
        Assert.Equal("|0|1", Text($"SELECT id_card_address || '|' || id_card_address_by_hand || '|' || id_card_address_check FROM student WHERE id = {none.StudentId};"));
    }

    private static Admission NewFor(long section, string name, string phone, string? srn) => new(
        new StudentDetails(name, null, Born, Gender.Female, new DateOnly(2026, 8, 10), SrnApaarId: srn),
        [new ParentDetails(ParentRelation.Father, "Mohan", phone)],
        section);

    private Admission New(string name, string phone = "9876500000", string? srn = null) =>
        NewFor(_section, name, phone, srn);

    private AdmitStudentAction Action() => new(_store, _photos, _clock);

    private EditStudentAction Editor() => new(_store, _photos, _clock);

    private async Task<AdmitOutcome> Admit(Admission admission, bool continueAnyway = false)
    {
        var result = await Action().RunAsync(Principal, admission, continueAnyway);

        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    private long Number(string sql)
    {
        using var connection = _pc.Database.Open();
        return connection.ExecuteScalar<long>(sql);
    }

    private string Text(string sql) => Rows(sql).Single();

    private List<string> Rows(string sql)
    {
        using var connection = _pc.Database.Open();
        return connection.Query<string>(sql).ToList();
    }

    private sealed class FixedClock(DateOnly today) : IClock
    {
        public DateTimeOffset UtcNow => new(today.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);

        public DateOnly Today => today;
    }

    private sealed class Shrinker : IPhotoShrinker
    {
        public Result<byte[]> Shrink(byte[] photo) => Result.Success(Jpeg);
    }
}
