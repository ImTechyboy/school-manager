using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-068: who can be given an ID card, and what the card shows (REQ-57, UI-35).</summary>
public sealed class IdCardTests : FeeTests
{
    private static readonly CurrentUser Clerk = new(81, "Clerk", Role.AdmissionClerk);

    private readonly IIdCardStore _cards;

    public IdCardTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (81, 'clerk', 'Clerk', 'ADMISSION', 'x', {By});");
        _cards = _students;
    }

    [Fact]
    public async Task Students_with_no_photo_come_first_and_the_card_has_what_it_shows()
    {
        var plain = await Admit("2026-04-01");
        var withPhoto = await Admit("2026-04-01");
        _pc.Execute($"INSERT INTO attachment (id, kind, file_name, mime_type, sha256, content, created_at, created_by) VALUES (9001, 'PHOTO', 'photo.jpg', 'image/jpeg', 'x', x'FFD8FF', {By});");
        _pc.Execute($"UPDATE student SET photo_id = 9001 WHERE id = {withPhoto};");

        var listed = (await new ReadIdCardStudentsAction(_cards).RunAsync(Clerk, new StudentFilter())).Value;
        var ours = listed.Where(row => row.Id == plain || row.Id == withPhoto).ToList();

        Assert.Equal([plain, withPhoto], ours.Select(row => row.Id));
        Assert.Equal([false, true], ours.Select(row => row.HasPhoto));
        Assert.Equal(listed.Count, listed.OrderBy(row => row.HasPhoto).Count());
        Assert.Equal(listed.Where(row => !row.HasPhoto).Select(row => row.Id), listed.Take(listed.Count(row => !row.HasPhoto)).Select(row => row.Id));

        var sheet = _cards.Read([withPhoto, plain], Clerk).Value;

        Assert.Equal([withPhoto, plain], sheet.Cards.Select(card => card.Student.Id));
        Assert.Equal([(byte)0xFF, 0xD8, 0xFF], sheet.Cards[0].Photo!);
        Assert.Null(sheet.Cards[1].Photo);
        Assert.Equal(("Asha Rao", "Mohan", "9876500000"), (sheet.Cards[1].Student.Name, sheet.Cards[1].Student.Parent, sheet.Cards[1].Student.Phone));
        Assert.Equal("Sunrise School", sheet.School.Name);
        Assert.False(string.IsNullOrEmpty(sheet.Year));
    }

    [Fact]
    public async Task Only_those_who_may_print_can_print_and_a_student_must_be_chosen()
    {
        var student = await Admit("2026-04-01");
        var teacher = new CurrentUser(83, "Teacher", Role.Teacher);
        var paper = new Paper();
        var print = new PrintIdCardsAction(_cards, new Pc("Office"), paper);

        Assert.Equal("You are not allowed to do this.", (await new ReadIdCardStudentsAction(_cards).RunAsync(teacher, new StudentFilter())).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await print.RunAsync(teacher, [student])).Error!.Message);
        Assert.Equal(IdCardRules.NoStudent, (await print.RunAsync(Clerk, [])).Error!.Message);
        Assert.Equal(PrintReceiptAction.NoPrinter, (await new PrintIdCardsAction(_cards, new Pc(""), paper).RunAsync(Clerk, [student])).Value.Message);
        Assert.Empty(paper.Sheets);

        Assert.True((await print.RunAsync(Clerk, [student, student])).Value.Printed);
        Assert.Equal([student], paper.Sheets.Single().Cards.Select(card => card.Student.Id));
        Assert.Equal(1, IdCardRules.Pages(9));
        Assert.Equal(2, IdCardRules.Pages(10));
    }

    [Fact]
    public async Task The_look_is_read_and_saved_by_the_principal_only_and_the_card_has_the_house_and_address()
    {
        var store = new IdCardLookStore(_pc.Database, _clock);
        var read = new ReadIdCardLookAction(store);
        var save = new SaveIdCardLookAction(store);

        Assert.Equal(new IdCardLook(IdCardStyle.Band, 1, false), (await read.RunAsync(Clerk)).Value);
        Assert.Equal("You are not allowed to do this.", (await save.RunAsync(Clerk, new(IdCardStyle.Round, 3, true))).Error!.Message);
        Assert.Equal(IdCardLookRules.WrongColour, (await save.RunAsync(Principal, new(IdCardStyle.Round, 11, true))).Error!.Message);
        Assert.Equal(new IdCardLook(IdCardStyle.Band, 1, false), (await read.RunAsync(Principal)).Value);

        Assert.True((await save.RunAsync(Principal, new(IdCardStyle.Stripe, 7, true))).Value);
        Assert.Equal(new IdCardLook(IdCardStyle.Stripe, 7, true), (await read.RunAsync(Clerk)).Value);

        // The test page and preview of a certificate follow the Hindi names setting of the receipts (BUG-486).
        var certificates = new CertificateLookStore(_pc.Database, _clock);
        Assert.False(certificates.HindiNames().Value);
        _pc.Execute("UPDATE app_setting SET value = 'ON' WHERE key = 'print.receipt_hindi';");
        Assert.True(certificates.HindiNames().Value);

        var student = await Admit("2026-04-01");
        var sheet = _cards.Read([student], Clerk).Value;

        Assert.Equal(new IdCardLook(IdCardStyle.Stripe, 7, true), sheet.Look);
        Assert.Null(sheet.Cards[0].Student.House);
    }

    private sealed class Pc(string printer) : IPcSettings
    {
        public PcSettings Read() => new(printer, ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();
    }

    private sealed class Paper : IIdCardPaper
    {
        public List<IdCardSheet> Sheets { get; } = [];

        public TestPrint Print(IdCardSheet sheet, string printer)
        {
            Sheets.Add(sheet);
            return new(true, "Sent");
        }
    }
}
