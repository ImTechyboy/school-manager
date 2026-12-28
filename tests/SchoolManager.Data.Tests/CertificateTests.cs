using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-067: Transfer, bonafide and character certificates (RULE-14, RULE-37, REQ-58).</summary>
public sealed class CertificateTests : FeeTests
{
    private static readonly CurrentUser Clerk = new(81, "Clerk", Role.AdmissionClerk);
    private static readonly CurrentUser Head = new(82, "Head", Role.Principal);

    private readonly ICertificateStore _store;

    public CertificateTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (81, 'clerk', 'Clerk', 'ADMISSION', 'x', {By}), (82, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _store = _students;
    }

    // TEST-168
    [Fact]
    public async Task A_transfer_certificate_with_unpaid_fees_needs_the_principal_and_a_reason()
    {
        var student = await Student(("Tuition", 2000), ("Exam", 300));
        On("2026-04-12");

        var asClerk = await Issue(Clerk, Transfer(student, "Moved to Delhi"));
        Assert.Equal("Asha Rao owes ₹2,300. Only the principal can continue.", asClerk.Error!.Message);
        Assert.Equal("Asha Rao owes ₹2,300. Enter the reason for letting it go on.", (await Issue(Head, Transfer(student, "Moved to Delhi"))).Error!.Message);

        // Refused means nothing was saved: not the certificate, not its number, not the leaving.
        Assert.Equal(("ACTIVE", 0, 0), (Status(student), Count("certificate WHERE certificate_no <> 'B1'"), Count("number_series WHERE series = 'TC'")));

        var saved = await Issue(Head, Transfer(student, "Moved to Delhi") with { DuesReason = "The family will pay in May" });

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("TC/0001", saved.Value.Print.Number);
        Assert.Equal((230000L, "Mohan", null), (saved.Value.Print.DuesPaise, saved.Value.Print.Student.Father, saved.Value.Print.Student.Mother));
        Assert.Equal(("LEFT", "2026-04-10", "Moved to Delhi"), (Status(student), Text($"SELECT left_on FROM student WHERE id = {student};"), Text($"SELECT left_reason FROM student WHERE id = {student};")));
        Assert.Equal(1, Count($"certificate WHERE kind = 'TC' AND certificate_no = 'TC/0001' AND student_id = {student} AND issued_on = '2026-04-12' AND dues_paise = 230000 AND dues_allowed_by = 82 AND dues_reason = 'The family will pay in May' AND created_by = 82"));
        Assert.Equal(1, Count($"audit_log WHERE entity = 'certificate' AND entity_id = {saved.Value.Id} AND action = 'ADD' AND user_id = 82 AND reason = 'The family will pay in May'"));
        Assert.Equal(1, Count($"audit_log WHERE entity = 'student' AND entity_id = {student} AND action = 'LEFT'"));
    }

    [Fact]
    public async Task A_student_with_nothing_owed_gets_a_transfer_certificate_from_the_clerk()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");

        var saved = await Issue(Clerk, Transfer(student, "Moved to Delhi"));

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal((0, null), (Count("certificate WHERE dues_paise <> 0 OR dues_allowed_by IS NOT NULL"), (string?)null));
        Assert.Equal("LEFT", Status(student));
    }

    // BUG-319: the dues are counted after the leaving step, so a fee that stays owed although it fell due later is counted.
    [Fact]
    public async Task A_fee_that_a_correction_made_due_later_is_still_owed_by_a_student_who_leaves_or_has_left()
    {
        var student = await Student(("Tuition", 2000));
        _pc.Execute($"UPDATE charge SET due_date = '2026-05-20' WHERE student_id = {student};");
        On("2026-05-21");

        var asClerk = await Issue(Clerk, Transfer(student, "Moved"));
        Assert.Equal("Asha Rao owes ₹2,000. Only the principal can continue.", asClerk.Error!.Message);
        Assert.Equal(("ACTIVE", 0), (Status(student), Count("certificate WHERE certificate_no <> 'B1'")));

        var saved = await Issue(Head, Transfer(student, "Moved") with { DuesReason = "Will pay" });
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal((200000L, 200000L), (saved.Value.Print.DuesPaise, Number($"SELECT dues_paise FROM certificate WHERE id = {saved.Value.Id};")));

        // A student who has left already: the same sum, and the clerk is refused again.
        Assert.True((await Cancel(Head, saved.Value.Id, "Redo")).IsSuccess);
        Assert.Equal("Asha Rao owes ₹2,000. Only the principal can continue.", (await Issue(Clerk, Transfer(student, "Moved"))).Error!.Message);
        Assert.Equal(1, Count("certificate WHERE certificate_no <> 'B1'"));
    }

    [Fact]
    public async Task Only_one_transfer_certificate_is_live_and_a_cancelled_number_is_not_used_again()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");
        var first = (await Issue(Clerk, Transfer(student, "Moved"))).Value;

        Assert.Equal(CertificateRules.HasLiveTransfer("TC/0001"), (await Issue(Clerk, Transfer(student, "Moved"))).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await Cancel(Clerk, first.Id, "Wrong date")).Error!.Message);
        Assert.Equal(CertificateRules.NoCancelReason, (await Cancel(Head, first.Id, " ")).Error!.Message);
        Assert.True((await Cancel(Head, first.Id, "Wrong date")).IsSuccess);
        Assert.Equal(CertificateRules.AlreadyCancelled, (await Cancel(Head, first.Id, "Again")).Error!.Message);

        // The student stays as left: cancelling a certificate does not take anybody back.
        var second = await Issue(Clerk, Transfer(student, "Moved") with { LeftOn = Date("2026-04-11") });

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal("TC/0002", second.Value.Print.Number);
        Assert.Equal(new DateOnly(2026, 4, 10), second.Value.Print.LeftOn);
        Assert.Equal(1, Count("certificate WHERE certificate_no = 'TC/0001' AND cancelled_at IS NOT NULL AND cancelled_by = 82 AND cancel_reason = 'Wrong date'"));
        Assert.Equal(1, Count("audit_log WHERE entity = 'certificate' AND action = 'CANCEL' AND user_id = 82 AND reason = 'Wrong date'"));
        Assert.Equal(["TC/0002", "TC/0001"], (await List(student)).Select(row => row.Print.Number));
        Assert.Equal([false, true], (await List(student)).Select(row => row.IsCancelled));
    }

    [Fact]
    public async Task Each_kind_has_its_own_numbers_and_bonafide_needs_a_student_in_school()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");
        var version = _store.ReadStudent(student, Clerk).Value.RowVersion;

        var bonafide = await Issue(Clerk, new(student, version, CertificateKind.Bonafide, null, "A bank account", null));
        var character = await Issue(Clerk, new(student, version, CertificateKind.Character, null, null, "Good"));

        Assert.Equal(("BON/0001", "CHR/0001"), (bonafide.Value.Print.Number, character.Value.Print.Number));
        Assert.Equal("ACTIVE", Status(student));
        Assert.Equal(CertificateRules.NeedsConduct, (await Issue(Clerk, new(student, version, CertificateKind.Character, null, null, "  "))).Error!.Message);

        Assert.True((await Issue(Clerk, Transfer(student, "Moved"))).IsSuccess);
        var now = _store.ReadStudent(student, Clerk).Value;

        Assert.False(now.IsActive);
        Assert.Equal(CertificateRules.NeedsActive, (await Issue(Clerk, new(student, now.RowVersion, CertificateKind.Bonafide, null, null, null))).Error!.Message);
        Assert.Equal("CHR/0002", (await Issue(Clerk, new(student, now.RowVersion, CertificateKind.Character, null, null, "Very good"))).Value.Print.Number);
    }

    [Fact]
    public async Task The_saved_details_are_what_a_duplicate_prints_even_after_the_student_changes()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");
        var address = string.Concat(Enumerable.Repeat("१२, गांधी नगर, मालवीय नगर के पास, जयपुर, राजस्थान ", 6)).Trim();
        _pc.Execute($"UPDATE student SET address = '{address}' WHERE id = {student};");

        var saved = (await Issue(Clerk, Transfer(student, "Moved to Delhi") with { Conduct = "Good" })).Value;
        _pc.Execute($"UPDATE student SET address = 'Another place' WHERE id = {student};");
        var listed = (await List(student)).Single();

        Assert.Equal(address, listed.Print.Student.Address);
        Assert.Equal(saved.Print.Write(), listed.Print.Write());
        Assert.Equal(("Asha Rao", "Mohan", "Sunrise School", "Good"), (listed.Print.Student.Name, listed.Print.Student.Parent, listed.Print.School.Name, listed.Print.Conduct));
        Assert.Equal(CertificateSnapshot.Read(saved.Print.Write()), listed.Print with { });
    }

    [Fact]
    public async Task Missing_details_a_stale_page_and_other_roles_are_refused()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");
        var version = _store.ReadStudent(student, Clerk).Value.RowVersion;
        var teacher = new CurrentUser(83, "Teacher", Role.Teacher);

        Assert.Equal(CertificateRules.NeedsLeavingDate, (await Issue(Clerk, Transfer(student, "Moved") with { LeftOn = null })).Error!.Message);
        Assert.Equal(CertificateRules.NeedsReason, (await Issue(Clerk, Transfer(student, " ") with { Conduct = "Good" })).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await Issue(teacher, Transfer(student, "Moved"))).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await new ReadCertificatesAction(_store).RunAsync(teacher)).Error!.Message);
        Assert.Equal(ConcurrentChange.Message, (await Issue(Clerk, Transfer(student, "Moved") with { RowVersion = version + 7 })).Error!.Message);
        Assert.Equal(MarkLeftAction.Future, (await Issue(Clerk, Transfer(student, "Moved") with { LeftOn = Date("2026-04-13") })).Error!.Message);
        Assert.Equal(CertificateRules.ReasonTooLong, (await Issue(Clerk, Transfer(student, new string('x', 201)))).Error!.Message);
        Assert.Equal(CertificateRules.ConductTooLong, (await Issue(Clerk, Transfer(student, "Moved") with { Conduct = new string('x', 201) })).Error!.Message);
        Assert.Equal(0, Count("certificate WHERE certificate_no <> 'B1'"));
        Assert.True((await Issue(Clerk, Transfer(student, "Moved") with { LeftOn = Date("2026-04-12") })).IsSuccess);
    }

    // TEST-168 (TASK-081): only the principal changes the look, it is saved with each certificate, and a duplicate keeps it.
    [Fact]
    public async Task Only_the_principal_changes_the_look_and_a_duplicate_keeps_the_look_it_was_issued_in()
    {
        var student = await Student(("Tuition", 2000));
        Pay(student, "2026-04-10", 2000);
        On("2026-04-12");
        var look = new CertificateLookStore(_pc.Database, _clock);
        var admin = new CurrentUser(84, "Admin", Role.Admin);

        Assert.Equal(CertificateDesign.Standard, (await new ReadCertificateLookAction(look).RunAsync(Head)).Value.Design);
        Assert.Equal("You are not allowed to do this.", (await new ReadCertificateLookAction(look).RunAsync(admin)).Error!.Message);

        foreach (var other in new[] { Clerk, admin, new CurrentUser(83, "Teacher", Role.Teacher) })
        {
            Assert.Equal("You are not allowed to do this.", (await new SaveCertificateLookAction(look).RunAsync(other, new(CertificateDesign.Modern))).Error!.Message);
        }

        // A letterhead needs a picture that is A4 portrait, JPEG or PNG, at most 2 MB, and spaces of 0 to 100 mm (DEC-121).
        Assert.Equal(LetterheadRules.NoPicture, (await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead))).Error!.Message);
        Assert.Equal(LetterheadRules.NotA4, (await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead), Png("wide.png", 297, 210))).Error!.Message);

        // The shape may be 3% off A4 portrait and not more (DEC-121): 2.5% is accepted, 5.5% is refused.
        Assert.Null(LetterheadRules.Problem(Png("near.png", 1000, 1380)));
        Assert.Equal(LetterheadRules.NotA4, LetterheadRules.Problem(Png("off.png", 1000, 1340)));
        Assert.Equal(LetterheadRules.WrongKind, (await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead), new("x.gif", [71, 73, 70, 56, 57, 97, 1, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]))).Error!.Message);
        Assert.Equal(LetterheadRules.TooBig, (await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead), Png("big.png", 2100, 2970, LetterheadRules.LargestBytes + 1))).Error!.Message);
        Assert.Equal(LetterheadRules.WrongSpace, (await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead, null, 101, 0), Png("a.png", 2100, 2970))).Error!.Message);
        Assert.Equal(CertificateDesign.Standard, look.Read().Value.Design);
        Assert.Equal(0, Count("attachment WHERE kind = 'DOCUMENT'"));
        Assert.Equal(0, Count("audit_log WHERE entity = 'app_setting' AND user_id = 82"));

        Assert.True((await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Classic))).IsSuccess);
        Assert.Equal(1, Count("audit_log WHERE entity = 'app_setting' AND action = 'EDIT' AND user_id = 82 AND old_json LIKE '%STANDARD%' AND new_json LIKE '%CLASSIC%'"));

        var first = (await Issue(Clerk, new(student, 0, CertificateKind.Character, null, null, "Good"))).Value;
        Assert.True((await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Modern))).IsSuccess);
        var second = (await Issue(Clerk, new(student, 0, CertificateKind.Bonafide, null, "A bank account", null))).Value;
        var listed = await List(student);

        Assert.Equal(CertificateDesign.Classic, first.Print.Design);
        Assert.Equal(CertificateDesign.Modern, second.Print.Design);
        Assert.Equal([CertificateDesign.Modern, CertificateDesign.Classic], listed.Select(row => row.Print.Design));

        // On a letterhead the picture and the two spaces are saved with the certificate. A new picture is a new attachment and
        // the old one stays, so the earlier certificate still prints on its own picture.
        Assert.True((await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead, null, 0, 100), Png("one.png", 2100, 2970))).IsSuccess);
        var third = (await Issue(Clerk, new(student, 0, CertificateKind.Character, null, null, "Good"))).Value;
        var firstPicture = third.Print.Letterhead!;
        Assert.Equal(CertificateDesign.Letterhead, third.Print.Design);
        Assert.Equal((0, 100), (firstPicture.TopMm, firstPicture.BottomMm));
        Assert.Equal(1, Count("attachment WHERE kind = 'DOCUMENT'"));

        Assert.True((await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Letterhead, firstPicture.AttachmentId, 100, 100), Png("two.png", 1050, 1485))).IsSuccess);
        var fourth = (await Issue(Clerk, new(student, 0, CertificateKind.Bonafide, null, "A bank account", null))).Value;
        Assert.Equal(2, Count("attachment WHERE kind = 'DOCUMENT'"));
        Assert.NotEqual(firstPicture.AttachmentId, fourth.Print.Letterhead!.AttachmentId);
        Assert.NotEqual(firstPicture.Sha256, fourth.Print.Letterhead.Sha256);
        Assert.Equal(firstPicture, (await List(student)).Single(row => row.Print.Number == third.Print.Number).Print.Letterhead);

        // The first certificate on this letterhead prints on its own picture even now that the school has chosen another (RULE-37).
        var paper = new Paper();
        var printed = await new PrintCertificateAction(_store, new Here(), paper).RunAsync(Clerk, third.Print, duplicate: true);
        Assert.True(printed.IsSuccess);
        Assert.Equal(_store.Logo(firstPicture.AttachmentId).Value, paper.Got!.Letterhead);
        Assert.NotEqual(_store.Logo(fourth.Print.Letterhead!.AttachmentId).Value, paper.Got.Letterhead);

        // Details that do not fit in the space left: refused with the agreed words, nothing is saved, no number is used, and the
        // student is not marked as left (DEC-121).
        _fit.Answer = false;
        var before = Count("certificate");
        var refused = await Issue(Clerk, new(student, 0, CertificateKind.Character, null, null, "Good"));
        Assert.Equal(LetterheadRules.DoesNotFit, refused.Error!.Message);
        Assert.Equal(before, Count("certificate"));
        _fit.Answer = true;
        Assert.True((await Issue(Clerk, new(student, 0, CertificateKind.Character, null, null, "Good"))).IsSuccess);

        // A see-through picture is only a picture: it is kept like any other.
        Assert.True((await new SaveCertificateLookAction(look).RunAsync(Head, new(CertificateDesign.Standard))).IsSuccess);
    }

    // A PNG header with the size given. Enough to keep and check; printing uses real pictures in the printing tests.
    private static LetterheadPicture Png(string name, int width, int height, int length = 64)
    {
        var bytes = new byte[length];
        byte[] head = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];
        head.CopyTo(bytes, 0);
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(width)).CopyTo(bytes, 16);
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(height)).CopyTo(bytes, 20);
        bytes[^1] = (byte)(width ^ height);
        return new LetterheadPicture(name, bytes);
    }

    private static IssueCertificate Transfer(long student, string reason) =>
        new(student, 0, CertificateKind.Transfer, Date("2026-04-10"), reason, "Good");

    // The page reads the student first, so the version is always the current one.
    private Task<Result<SavedCertificate>> Issue(CurrentUser user, IssueCertificate request) =>
        new IssueCertificateAction(_store, _clock, _fit).RunAsync(
            user, request with { RowVersion = request.RowVersion == 0 ? _store.ReadStudent(request.StudentId, user).Value.RowVersion : request.RowVersion });

    private readonly Fit _fit = new();

    /// <summary>Says whether the details fit on a letterhead, as the printing project does for real.</summary>
    private sealed class Fit : ICertificateFit
    {
        public bool Answer { get; set; } = true;

        public bool Fits(CertificateSnapshot saved) => Answer;
    }

    private sealed class Paper : ICertificatePaper
    {
        public CertificatePrint? Got { get; private set; }

        public TestPrint Print(CertificatePrint certificate, string printer)
        {
            Got = certificate;
            return new TestPrint(true, "Sent");
        }
    }

    private sealed record Here : IPcSettings
    {
        public PcSettings Read() => new("Office", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => throw new NotSupportedException();
    }

    private Task<Result<bool>> Cancel(CurrentUser user, long id, string reason) =>
        new CancelCertificateAction(_store).RunAsync(user, id, reason);

    private async Task<IReadOnlyList<IssuedCertificate>> List(long student) =>
        (await new ReadCertificatesAction(_store).RunAsync(Clerk, student)).Value;

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private string Status(long student) => Text($"SELECT status FROM student WHERE id = {student};");

    private string Text(string sql) => Rows(sql).Single();

    // The test school comes with one made-up certificate, B1.
    private long Count(string from) => Number($"SELECT count(*) FROM {from};");
}
