using System.Windows.Controls;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>TASK-067: the Certificates tab of a student's profile (UI-34), on made-up certificates.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> CertificatesTab(ThemeService themes)
    {
        (Role Role, bool Tab, bool Issues, bool Cancels)[] expected =
        [
            (Role.Principal, true, true, true),
            (Role.Admin, true, true, false),
            (Role.AdmissionClerk, true, true, false),
            (Role.Accountant, false, false, false),
            (Role.Receptionist, false, false, false),
            (Role.Teacher, false, false, false),
        ];

        foreach (var (role, tab, issues, cancels) in expected)
        {
            var paper = new Certificates();
            var (window, page) = Open(themes, new School(), role, parts: PartsWith(paper));
            OpenProfile(page, "Asha Rao");
            var shown = Named<SegmentedChoice>(page, "Tabs").Items.Cast<string>().Contains("Certificates");

            if (shown != tab)
            {
                yield return $"{role}: the Certificates tab is {(shown ? "shown" : "missing")}";
                window.Close();
                continue;
            }

            if (tab)
            {
                Choose(page, "Certificates");
                Until(() => SettingsCheck.Words(page).Contains("No certificates have been issued to this student."));
                var button = GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Issue a certificate"));

                if (button != issues)
                {
                    yield return $"{role}: Issue a certificate is {(button ? "shown" : "missing")}";
                }
            }

            if (role == Role.Principal)
            {
                foreach (var problem in PrincipalIssues(page, window, paper, cancels))
                {
                    yield return problem;
                }
            }

            window.Close();
        }
    }

    private static IEnumerable<string> PrincipalIssues(StudentsPage page, ShellWindow window, Certificates paper, bool cancels)
    {
        ShellCheck.Click(Named<Button>(page, "IssueCertificate"));
        Settle(window);
        var kinds = Named<ComboBox>(page, "CertificateKind").Items.Cast<object>().Select(item => item.ToString()).ToList();

        if (!kinds.SequenceEqual(["Transfer Certificate", "Bonafide certificate", "Character certificate"]))
        {
            yield return $"The kinds of certificate are {string.Join(", ", kinds)}";
        }

        Named<ComboBox>(page, "CertificateKind").SelectedItem = "Character certificate";
        Settle(window);
        Named<TextBox>(page, "CertificateConduct").Text = "Very good";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (!words.Contains("Certificate CHR/0001 was issued and sent to the printer.") || !words.Contains("CHR/0001")
            || paper.Printed.Count != 1 || paper.Printed[0].Duplicate)
        {
            yield return "An issued certificate is not shown and printed once as the original";
        }

        ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Print duplicate")));
        Until(() => paper.Printed.Count == 2);
        Settle(window);

        if (!paper.Printed[1].Duplicate || !SettingsCheck.Words(page).Contains("Duplicate of CHR/0001 was sent to the printer."))
        {
            yield return "Print duplicate does not print a duplicate";
        }

        ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Cancel")));
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(CertificateRules.NoCancelReason))
        {
            yield return "A certificate can be cancelled without a reason";
        }

        Named<TextBox>(page, "CancelCertificateReason").Text = "Wrong name";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);

        if (!cancels || !SettingsCheck.Words(page).Contains("Cancelled: Wrong name")
            || GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Print duplicate")))
        {
            yield return "A cancelled certificate is not shown as cancelled, or can still be printed";
        }
    }

    private static StudentParts PartsWith(Certificates certificates) => Parts(new School()) with { Certificates = certificates, CertificatePaper = certificates, Pc = certificates };

    /// <summary>The certificates in memory, the paper and this PC's printer.</summary>
    private sealed class Certificates : ICertificateStore, ICertificatePaper, IPcSettings
    {
        private readonly List<IssuedCertificate> _issued = [];

        public List<CertificatePrint> Printed { get; } = [];

        public PcSettings Read() => new("Office", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();

        public TestPrint Print(CertificatePrint certificate, string printer)
        {
            Printed.Add(certificate);
            return new(true, "Sent");
        }

        public Result<CertificateStudent> ReadStudent(long studentId, CurrentUser user) =>
            Result.Success(new CertificateStudent(studentId, 1, "Asha Rao", "1001", true, 0, null));

        public Result<SavedCertificate> Issue(IssueCertificate request, CurrentUser user)
        {
            var school = new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal");
            var person = new CertificatePerson("Asha Rao", null, "1001", "Class 1 A", "Mohan", new DateOnly(2016, 5, 1), new DateOnly(2026, 4, 1), "1 Road");
            var print = new CertificateSnapshot(
                $"CHR/{_issued.Count + 1:0000}", request.Kind, new DateOnly(2026, 12, 24), school, person, request.LeftOn, request.Reason, request.Conduct);
            _issued.Insert(0, new IssuedCertificate(_issued.Count + 1, request.StudentId, print, 0, null, false));
            return Result.Success(new SavedCertificate(_issued[0].Id, print));
        }

        public Result<IReadOnlyList<IssuedCertificate>> List(long? studentId, CurrentUser user) =>
            Result.Success<IReadOnlyList<IssuedCertificate>>([.. _issued]);

        public Result<byte[]?> Logo(long logoId) => Result.Success<byte[]?>(null);

        public Result Cancel(long certificateId, string reason, CurrentUser user)
        {
            var at = _issued.FindIndex(one => one.Id == certificateId);
            _issued[at] = _issued[at] with { IsCancelled = true, CancelReason = reason };
            return Result.Success();
        }
    }
}
