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

    // TEST-170 (TASK-089): class by class for an outside printer, by the principal and an admin only, one history row for each class and no name in it.
    [Fact]
    public async Task The_cards_are_saved_class_by_class_for_a_printer_and_each_class_is_in_the_history_without_a_name()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (82, 'admin2', 'Admin', 'ADMIN', 'x', {By});");
        var admin = new CurrentUser(82, "Admin", Role.Admin);
        var first = await Admit("2026-04-01", 11);
        var second = await Admit("2026-04-01", 11);
        var third = await Admit("2026-04-01", 12);
        _pc.Execute($"UPDATE student SET id_card_address_check = 0; UPDATE student SET id_card_address_check = 1 WHERE id = {second};");
        var houses = new HouseStore(_pc.Database, _clock);
        Assert.True((await new AddHouseAction(houses).RunAsync(Principal, "Ashoka", HouseColour.Red)).IsSuccess);
        _pc.Execute($"UPDATE student SET house_id = {houses.Read().Value.Single().Id} WHERE id = {third};");
        var pdf = new Pdf();
        var export = new ExportIdCardsAction(_cards, pdf, new Fit(second));
        var folder = Path.Combine(Path.GetTempPath(), "cards for the printer");
        Task<Result<IdCardExport>> Run(CurrentUser user, IdCardExportRequest request, IProgress<IdCardExportProgress>? progress = null) => export.RunAsync(user, request, progress, TestContext.Current.CancellationToken);
        long Rows() => _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'id_card_export';");

        // Only the principal and an admin: a clerk may print, but may not save for a printer. Nothing is written for a refusal.
        Assert.Equal(ExportIdCardsAction.OnlyPrincipalOrAdmin, (await Run(Clerk, new(folder, IdCardPageType.Sheet))).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await Run(new CurrentUser(83, "Teacher", Role.Teacher), new(folder, IdCardPageType.Sheet))).Error!.Message);
        Assert.Equal(ExportIdCardsAction.NoFolder, (await Run(Principal, new(" ", IdCardPageType.Sheet))).Error!.Message);
        Assert.Equal(ExportIdCardsAction.NoFullFolder, (await Run(Principal, new("cards", IdCardPageType.Sheet))).Error!.Message);
        Assert.Equal(ExportIdCardsAction.NoCards, (await Run(Principal, new(folder, IdCardPageType.Sheet, House: "Nobody"))).Error!.Message);
        Assert.Empty(pdf.Saved);
        Assert.Equal(0, Rows());

        // The whole school: one file for each class, in the order of the list, and the student whose address nobody checked is named for a warning.
        var seen = new List<IdCardExportProgress>();
        var whole = (await Run(Principal, new(folder, IdCardPageType.Sheet), new Direct(seen))).Value;
        var classes = whole.Files.Select(file => file.ClassName).ToList();

        Assert.Equal(3, classes.Count);
        Assert.Equal(new[] { 2, 1, 1 }, whole.Files.Select(file => file.Cards).OrderDescending());
        Assert.Equal(classes.Select(name => $"{name} - ID cards.pdf"), whole.Files.Select(file => file.FileName));
        Assert.Equal(whole.Files.Select(file => Path.Combine(folder, file.FileName)), pdf.Saved.Select(one => one.Path));
        Assert.All(pdf.Saved, one => Assert.Equal(IdCardPageType.Sheet, one.Type));
        Assert.Equal([second], whole.Flagged.Select(student => student.Id));

        // A student whose line does not fit in the saved look is named too, and the cards with no photo are counted (BUG-543, BUG-551).
        Assert.Equal([second], whole.DoNotFit!.Select(student => student.Id));
        Assert.Equal(whole.Files.Sum(file => file.Cards), whole.NoPhoto);
        Assert.False(whole.Cancelled);
        Assert.Null(whole.Problem);
        Assert.Equal([(0, 3), (1, 3), (2, 3), (3, 3)], seen.Select(step => (step.Done, step.Total)));

        // One row in the history for each class: the class and the number of cards. No student's name and no parent's name.
        Assert.Equal(3, Rows());
        Assert.Equal(3, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'id_card_export' AND action = 'EXPORT' AND user_name = 'System' AND new_json LIKE '%\"cards\"%' AND new_json LIKE '%\"className\"%';"));
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'id_card_export' AND (new_json LIKE '%Asha%' OR new_json LIKE '%Mohan%' OR new_json LIKE '%Rao%');"));
        Assert.DoesNotContain(whole.Files, file => file.FileName.Contains("Asha", StringComparison.Ordinal));
        Assert.Subset(pdf.Saved.SelectMany(one => one.Sheet.Cards).Select(card => card.Student.Id).ToHashSet(), new[] { first, second, third }.ToHashSet());

        // An admin saves one class with a card on each page, and a house is saved class by class too. The house has its own file names, and
        // a file that is already in the folder is never replaced (BUG-541).
        foreach (var one in pdf.Saved)
        {
            pdf.There.Add(one.Path);
        }

        var before = pdf.Saved.Select(one => one.Path).ToList();
        pdf.Saved.Clear();
        var section = (await Run(admin, new(folder, IdCardPageType.Card, SectionId: 12))).Value;
        Assert.Equal([$"{section.Files[0].ClassName} - ID cards (single cards).pdf"], section.Files.Select(file => file.FileName));
        Assert.Equal(IdCardPageType.Card, pdf.Saved.Single().Type);
        var house = (await Run(Principal, new(folder, IdCardPageType.Sheet, House: "ashoka"))).Value;
        Assert.Equal([1], house.Files.Select(file => file.Cards));
        Assert.Equal($"{house.Files[0].ClassName} - ashoka house - ID cards.pdf", house.Files[0].FileName);
        Assert.DoesNotContain(Path.Combine(folder, house.Files[0].FileName), before);

        // The same export again does not replace the files of the first one: the names get a number.
        var again = (await Run(Principal, new(folder, IdCardPageType.Sheet))).Value;
        Assert.All(again.Files, file => Assert.EndsWith(" - ID cards (2).pdf", file.FileName, StringComparison.Ordinal));
        Assert.Empty(again.Files.Select(file => Path.Combine(folder, file.FileName)).Intersect(before));
        Assert.Equal(8, Rows());

        // Stopped by the person: what was done stays, and nothing more is written. A folder that cannot be written to stops the rest.
        var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        pdf.Saved.Clear();
        var stopped = (await export.RunAsync(Principal, new(folder, IdCardPageType.Sheet), null, stop.Token)).Value;
        Assert.True(stopped.Cancelled);
        Assert.Empty(stopped.Files);
        Assert.Equal(8, Rows());

        // A folder that stops the export half way keeps the first file, says so and says why (BUG-549). With no file made, it is an error.
        pdf.Saved.Clear();
        pdf.There.Clear();
        pdf.FailAfter = 1;
        var half = await Run(Principal, new(folder, IdCardPageType.Sheet));
        Assert.True(half.IsSuccess, half.Error?.Message);
        Assert.Single(half.Value.Files);
        Assert.Equal("The file could not be saved in this folder. Choose another folder.", half.Value.Problem);
        Assert.Equal(9, Rows());

        pdf.FailAfter = 0;
        Assert.Equal("The file could not be saved in this folder. Choose another folder.", (await Run(Principal, new(folder, IdCardPageType.Sheet))).Error!.Message);
        Assert.Equal(9, Rows());
    }

    [Fact]
    public void A_file_name_has_the_class_and_no_letter_a_file_may_not_have_and_two_classes_never_share_one()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Assert.Equal("Class 8 B - ID cards.pdf", ExportIdCardsAction.FileName("Class 8 B", IdCardPageType.Sheet, used));
        Assert.Equal("Class 8-B - ID cards.pdf", ExportIdCardsAction.FileName("Class 8/B", IdCardPageType.Sheet, used));
        Assert.Equal("Class 8-B - ID cards (2).pdf", ExportIdCardsAction.FileName("Class 8:B", IdCardPageType.Sheet, used));
        Assert.Equal("Class - ID cards (single cards).pdf", ExportIdCardsAction.FileName("  ", IdCardPageType.Card, used));
    }

    private sealed class Fit(long notFitting) : IIdCardFit
    {
        public IReadOnlySet<long> DoNotFit(IReadOnlyList<IdCardStudent> students, IdCardLook look, bool hindi) =>
            students.Where(student => student.Id == notFitting).Select(student => student.Id).ToHashSet();
    }

    private sealed class Direct(List<IdCardExportProgress> seen) : IProgress<IdCardExportProgress>
    {
        public void Report(IdCardExportProgress value) => seen.Add(value);
    }

    private sealed class Pdf : IIdCardPdf
    {
        public List<(IdCardSheet Sheet, IdCardPageType Type, string Path)> Saved { get; } = [];

        public int? FailAfter { get; set; }

        public HashSet<string> There { get; } = [];

        public bool Exists(string path) => There.Contains(path);

        public Result Save(IdCardSheet sheet, IdCardPageType pageType, string path)
        {
            if (FailAfter is { } after && Saved.Count >= after)
            {
                return Result.Failure(new AppError(AppErrorKind.Outside, "The file could not be saved in this folder. Choose another folder."));
            }

            Saved.Add((sheet, pageType, path));

            return Result.Success();
        }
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
