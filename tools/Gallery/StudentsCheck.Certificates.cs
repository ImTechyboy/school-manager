using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Students;
using SchoolManager.Printing.Certificates;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI34_Certificates;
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

            // Issue 247: a Transfer Certificate with fees owed. Only the principal can go on, so for the others the button is off and the page says why.
            if (tab && issues && role != Role.Principal)
            {
                paper.Dues = 230_000;
                ShellCheck.Click(Named<Button>(page, "IssueCertificate"));
                Settle(window);
                Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind"));
                var save = Named<Button>(page, "SaveForm");
                Named<ComboBox>(page, "CertificateKind").SelectedItem = "Transfer Certificate";
                Settle(window);

                if (save.IsEnabled || !Says(page, "owes ₹2,300"))
                {
                    yield return $"{role}: Issue and print is on for a Transfer Certificate with fees owed, or nothing says why not";
                }

                Named<ComboBox>(page, "CertificateKind").SelectedItem = "Character certificate";
                Settle(window);

                if (!save.IsEnabled)
                {
                    yield return $"{role}: Issue and print stays off for a certificate that owes nothing";
                }

                // As it was opened, so the window closes without a question.
                Named<ComboBox>(page, "CertificateKind").SelectedItem = "Transfer Certificate";
                Settle(window);
                paper.Dues = 0;

                // BUG-738: fees fall due after the form was read, the clerk presses the button from the keyboard and is refused.
                // The keyboard must stay in the form, not fall to the page behind the panel.
                Named<Drawer>(page, "Side").IsOpen = false;
                Settle(window);
                ShellCheck.Click(Named<Button>(page, "IssueCertificate"));
                Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind"));
                var kind = Named<ComboBox>(page, "CertificateKind");
                kind.SelectedItem = "Transfer Certificate";
                Settle(window);
                Named<TextBox>(page, "CertificateReason").Text = "Moving to another town";
                Named<TextBox>(page, "CertificateConduct").Text = "Good";
                var again = Named<Button>(page, "SaveForm");
                paper.Refuse = "Asha Rao owes ₹2,300. Only the principal can continue.";
                again.Focus();
                Keyboard.Focus(again);
                ShellCheck.Click(again);
                Until(() => Says(page, "owes ₹2,300"));
                Settle(window);
                paper.Refuse = null;

                if (Keyboard.FocusedElement is not DependencyObject held || !InsideForm(held, kind))
                {
                    yield return $"{role}: after a refusal for fees the keyboard left the form: {Keyboard.FocusedElement?.GetType().Name ?? "nowhere"}";
                }

                // The form holds typed work, so the panel is closed here and the window closes without a question.
                Named<Drawer>(page, "Side").IsOpen = false;
                Settle(window);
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

    // True when the element is the form's own box or something inside the same form as it.
    private static bool InsideForm(DependencyObject held, DependencyObject kind)
    {
        var form = kind;

        while (form is not null && form is not StackPanel)
        {
            form = VisualTreeHelper.GetParent(form);
        }

        for (var at = held; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, form) || ReferenceEquals(at, kind))
            {
                return true;
            }
        }

        return false;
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

        if (!words.Contains("Certificate CHR/0001 was issued and sent to the printer.") || !words.Any(one => one.Contains("CHR/0001", StringComparison.Ordinal))
            || paper.Printed.Count != 1 || paper.Printed[0].Duplicate)
        {
            yield return "An issued certificate is not shown and printed once as the original";
        }

        ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Print duplicate")));
        // The printer has it before the page says so: wait for the words too, then read.
        Until(() => paper.Printed.Count == 2 && SettingsCheck.Words(page).Contains("Duplicate of CHR/0001 was sent to the printer."));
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

        // The list is read again after the cancel: wait for its new line before looking at it.
        if (cancels)
        {
            Until(() => Says(page, "Cancelled: Wrong name"));
        }

        Settle(window);

        if (!cancels || !Says(page, "Cancelled: Wrong name")
            || GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Print duplicate")))
        {
            yield return "A cancelled certificate is not shown as cancelled, or can still be printed";
        }
    }

    /// <summary>UI-34: the Certificates page of the menu. Issue a certificate for a found student, then print a duplicate and cancel it.</summary>
    private static IEnumerable<string> CertificatesPageCheck(ThemeService themes)
    {
        (Role Role, string[] Tabs)[] expected =
        [
            (Role.Principal, ["Issue", "Issued", "Look", "ID cards"]),
            (Role.Admin, ["Issue", "Issued", "ID cards"]),
            (Role.AdmissionClerk, ["Issue", "Issued", "ID cards"]),
        ];

        foreach (var (role, tabs) in expected)
        {
            GalleryCheck.Note($"Certificates page, {role}");
            var paper = new Certificates();
            var page = new CertificatesPage(PartsWith(paper), User(role));
            var window = ShellCheck.Open(themes, role, 1366, 720, false, at => at == PageId.Certificates ? page : null);
            window.Go(PageId.Certificates);
            Settle(window);
            var tabbed = Named<SegmentedChoice>(page, "CertificateTabs").Items.Cast<string>().ToList();

            if (!tabbed.SequenceEqual(tabs))
            {
                yield return $"{role}: the tabs of the Certificates page are {string.Join(", ", tabbed)}";
            }

            Named<TextBox>(page, "FindStudent").Text = "Asha";

            if (Named<TextBox>(page, "FindStudent").ActualWidth < 300)
            {
                yield return $"{role}: the search box is {Named<TextBox>(page, "FindStudent").ActualWidth:0} wide";
            }

            // Two presses show each student once (BUG-402).
            ShellCheck.Click(Named<Button>(page, "FindButton"));
            ShellCheck.Click(Named<Button>(page, "FindButton"));
            Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Choose")));
            Settle(window);

            if (GalleryCheck.Elements(page).OfType<Button>().Count(one => Equals(one.Content, "Choose")) != 1)
            {
                yield return $"{role}: the student is found more than once";
            }

            ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Choose")));
            Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind"));
            Named<ComboBox>(page, "CertificateKind").SelectedItem = "Character certificate";
            Settle(window);
            Named<TextBox>(page, "CertificateConduct").Text = "Very good";

            if (!Says(page, "Preview") || !Says(page, "Conduct: Very good"))
            {
                yield return $"{role}: the preview is missing or does not follow the form";
            }

            // Typed work is not lost without a question (BUG-396).
            page.AskToLeave = _ => false;
            ShellCheck.Click(Named<Button>(page, "BackFromForm"));
            Settle(window);
            var kept = GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "SaveForm");
            page.AskToLeave = _ => true;

            if (!kept)
            {
                yield return $"{role}: Back lost the typed work without asking";
            }

            // A refusal because of unpaid fees is seen, also by the clerk (BUG-394).
            paper.Refuse = "Asha Rao owes ₹2,300. Only the principal can continue.";
            ShellCheck.Click(Named<Button>(page, "SaveForm"));
            Until(() => Says(page, "owes ₹2,300"));
            paper.Refuse = null;
            ShellCheck.Click(Named<Button>(page, "SaveForm"));
            Until(() => SettingsCheck.Words(page).Contains("Certificate CHR/0001 was issued and sent to the printer."));

            if (paper.Printed.Count != 1 || paper.Printed[0].Duplicate)
            {
                yield return $"{role}: the certificate was not printed once as the original";
            }

            // A second certificate: Choose works again after the first form (BUG-416).
            Named<TextBox>(page, "FindStudent").Text = "Asha";
            ShellCheck.Click(Named<Button>(page, "FindButton"));
            Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Choose")));
            ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Choose")));
            Settle(window);

            // The form and its preview are built after the student is read, so wait for them before looking (a timing flake otherwise).
            Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind") && Says(page, "Class: "));

            if (!GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind")
                || !Says(page, "Class: "))
            {
                yield return $"{role}: Choose does not open the form a second time, or the preview has no class";
            }

            // Wait for each named part to be built before using it, as the other checks do: the form and the tabs are made on the first idle turn.
            Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "BackFromForm"));
            ShellCheck.Click(Named<Button>(page, "BackFromForm"));
            Settle(window);
            Until(() => GalleryCheck.Elements(page).OfType<SegmentedChoice>().Any(one => one.Name == "CertificateTabs"));
            Named<SegmentedChoice>(page, "CertificateTabs").SelectedItem = "Issued";
            Until(() => Says(page, "CHR/0001"));
            Settle(window);
            Until(() => GalleryCheck.Elements(page).OfType<TextBox>().Any(one => one.Name == "FindIssued"));
            Named<TextBox>(page, "FindIssued").Text = "ZZZ";

            if (!Says(page, "No certificate matches."))
            {
                yield return $"{role}: the search of the issued certificates finds what is not there";
            }

            Named<TextBox>(page, "FindIssued").Text = string.Empty;
            ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Print duplicate")));
            Until(() => paper.Printed.Count == 2 && Says(page, "Duplicate of "));
            Settle(window);

            if (!paper.Printed[1].Duplicate)
            {
                yield return $"{role}: Print duplicate does not print a duplicate";
            }

            // The list cannot be read: nothing false is said, and Try again works (BUG-422).
            if (role == Role.Principal)
            {
                paper.ListFails = true;
                Named<SegmentedChoice>(page, "CertificateTabs").SelectedItem = "Issue";
                Settle(window);
                Named<SegmentedChoice>(page, "CertificateTabs").SelectedItem = "Issued";
                Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "TryAgain"));
                Named<TextBox>(page, "FindIssued").Text = "C";

                if (Says(page, "No certificates have been issued yet."))
                {
                    yield return "An unread list says that no certificates were issued";
                }

                paper.ListFails = false;
                ShellCheck.Click(Named<Button>(page, "TryAgain"));
                Until(() => Says(page, "CHR/0001"));

                if (Says(page, "could not be read"))
                {
                    yield return "The message stays after Try again worked";
                }

                Named<TextBox>(page, "FindIssued").Text = string.Empty;
            }

            var cancel = GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Cancel"));

            if (cancel != (role == Role.Principal))
            {
                yield return $"{role}: Cancel is {(cancel ? "shown" : "missing")}";
            }

            if (role == Role.Principal)
            {
                ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Cancel")));
                Settle(window);
                Named<TextBox>(page, "CancelCertificateReason").Text = "Wrong name";
                ShellCheck.Click(Named<Button>(page, "SaveForm"));
                Until(() => Says(page, "Cancelled: Wrong name"));
            }

            if (role == Role.Principal)
            {
                foreach (var problem in LookFlow(page, window, paper))
                {
                    yield return problem;
                }
            }

            foreach (var problem in IdCardsFlow(page, window, paper, role))
            {
                yield return problem;
            }

            window.Close();
        }
    }

    // UI-34 Look tab (DEC-121): choose a design, see it, save it, and print a test page in it.
    private static IEnumerable<string> LookFlow(CertificatesPage page, ShellWindow window, Certificates paper)
    {
        // The look cannot be read at first: Try again reads it, and the keyboard goes to the chosen design (BUG-486, BUG-488).
        paper.LookFails = true;
        Named<SegmentedChoice>(page, "CertificateTabs").SelectedItem = "Look";
        Until(() => Says(page, "The data is busy") && GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "RetryLook" && one.IsVisible));
        paper.LookFails = false;
        ShellCheck.Click(Named<Button>(page, "RetryLook"));
        Until(() => GalleryCheck.Elements(page).OfType<RadioButton>().Any(one => one.Name == "LookClassic"));
        Until(() => ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, Named<RadioButton>(page, "LookStandard")));

        // The choices and the focus are there from the start, so wait for the read itself: the button goes and the problem goes.
        if (!Waits(() => !GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "RetryLook" && one.IsVisible)
            && !GalleryCheck.Elements(page).OfType<MessageBar>().Any(bar => bar.Text.Contains("The data is busy", StringComparison.Ordinal))))
        {
            yield return "The old problem stays after Try again read the look";
        }

        Settle(window);

        Until(() => GalleryCheck.Elements(page).OfType<Image>().Any(one => one.Source is not null && one.ActualWidth >= 400));
        Settle(window);

        if (!Named<RadioButton>(page, "LookStandard").IsChecked.GetValueOrDefault())
        {
            yield return "The saved look is not the one chosen";
        }

        Named<RadioButton>(page, "LookClassic").IsChecked = true;
        Settle(window);

        if (!UnsavedWork.In(page))
        {
            yield return "A chosen look that is not saved is not counted as unsaved work";
        }

        ShellCheck.Click(Named<Button>(page, "PrintTestPage"));
        Until(() => paper.Printed.Count > 0 && paper.Printed[^1].Saved.Number.EndsWith("SAMPLE", StringComparison.Ordinal) && Says(page, "A test page with made-up details was sent to the printer."));

        if (paper.Printed[^1].Saved.Design != CertificateDesign.Classic || !Says(page, "A test page with made-up details was sent to the printer."))
        {
            yield return "The test page does not print the chosen look with made-up details";
        }

        ShellCheck.Click(Named<Button>(page, "SaveLook"));
        Until(() => Says(page, "The look was saved"));
        Settle(window);

        if (paper.SavedLook.Design != CertificateDesign.Classic || UnsavedWork.In(page))
        {
            yield return "Save does not keep the chosen look";
        }

        // A message about the last save goes when another choice is made (BUG-482), and the choice shows the theme's text (BUG-476).
        Named<RadioButton>(page, "LookStandard").IsChecked = true;
        Settle(window);

        if (Says(page, "The look was saved"))
        {
            yield return "The message about the last save stays after another design is chosen";
        }

        if (Named<RadioButton>(page, "LookStandard").Style is null)
        {
            yield return "The choice of design has no style of the app, so it can be unreadable in the dark theme";
        }

        Named<RadioButton>(page, "LookClassic").IsChecked = true;
        Settle(window);

        foreach (var problem in SlowLookChecks(page, window, paper))
        {
            yield return problem;
        }

        Named<RadioButton>(page, "LookClassic").IsChecked = true;
        Settle(window);

        // The school's own letterhead: choose a picture, see the two spaces shaded grey, save, and print a test page.
        var look = GalleryCheck.Elements(page).OfType<LookView>().Single();
        var sample = CertificateLookRules.Sample(
            CertificateKind.Transfer, new(CertificateDesign.Standard), new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal"), null, null, hindi: false);
        var a4 = new CertificatePictures().Picture(sample, 40);
        look.PickPicture = () => new LetterheadPicture("letterhead.png", a4);
        ShellCheck.Click(Named<Button>(page, "ChoosePicture"));
        Until(() => Named<RadioButton>(page, "LookLetterhead").IsChecked.GetValueOrDefault());
        Until(() => GalleryCheck.Elements(page).OfType<System.Windows.Shapes.Rectangle>().Count() >= 2);
        Settle(window);

        if (!UnsavedWork.In(page))
        {
            yield return "A chosen letterhead picture that is not saved is not counted as unsaved work";
        }

        Named<TextBox>(page, "LetterheadTop").Text = "101";
        ShellCheck.Click(Named<Button>(page, "SaveLook"));
        Until(() => Says(page, "whole millimetres"));
        Named<TextBox>(page, "LetterheadTop").Text = "30";
        ShellCheck.Click(Named<Button>(page, "PrintTestPage"));
        Until(() => paper.Printed[^1].Saved.Design == CertificateDesign.Letterhead && Says(page, "A test page with made-up details was sent to the printer."));

        if (paper.Printed[^1].Letterhead is null || paper.Printed[^1].Saved.Letterhead?.TopMm != 30)
        {
            yield return "The test page does not print on the chosen letterhead with its spaces";
        }

        // Wait for the page to finish saving (its message), not only for the store: leaving the tab while the page still thinks
        // the look is unsaved would ask a question that nobody answers.
        ShellCheck.Click(Named<Button>(page, "SaveLook"));
        Until(() => Says(page, "The look was saved") && paper.SavedLook.Design == CertificateDesign.Letterhead);
        Settle(window);

        if (paper.SavedLook.TopMm != 30 || paper.SavedLook.LetterheadId is null || UnsavedWork.In(page))
        {
            yield return "Save does not keep the letterhead and its spaces";
        }
    }

    // UI-35: find students, those with no photo first, tick them and print once.
    private static IEnumerable<string> IdCardsFlow(CertificatesPage page, ShellWindow window, Certificates paper, Role role)
    {
        Named<SegmentedChoice>(page, "CertificateTabs").SelectedItem = "ID cards";
        Settle(window);
        var print = Named<Button>(page, "PrintIdCards");

        if (print.IsEnabled)
        {
            yield return $"{role}: Print cards is on before any student is chosen";
        }

        Named<TextBox>(page, "FindIdCards").Text = "Asha";
        ShellCheck.Click(Named<Button>(page, "ShowIdCards"));
        ShellCheck.Click(Named<Button>(page, "ShowIdCards"));
        Until(() => StudentBoxes(page).Any());
        Settle(window);
        var boxes = StudentBoxes(page).ToList();

        if (boxes.Count != 2 || !boxes[0].Content.ToString()!.Contains("No photo", StringComparison.Ordinal)
            || boxes[1].Content.ToString()!.Contains("No photo", StringComparison.Ordinal))
        {
            yield return $"{role}: the students are listed {boxes.Count} times, or the one with no photo is not first";
        }

        ShellCheck.Click(Named<Button>(page, "TickAll"));
        Settle(window);

        if (!print.IsEnabled || !Says(page, "2 chosen of 2  ·  1 page"))
        {
            yield return $"{role}: ticking all does not turn Print cards on or count the pages";
        }

        ShellCheck.Click(print);
        Until(() => paper.IdCardSheets.Count == 1 && Says(page, "2 cards were sent to the printer"));
        Settle(window);

        if (paper.IdCardSheets[0].Cards.Count != 2 || !Says(page, "2 cards were sent to the printer"))
        {
            yield return $"{role}: the ID cards were not printed once";
        }

        // A tick that changes makes the old message go (BUG-444), and the keyboard stays on the page after Show students (DEC-48).
        if (boxes.Any(one => one.IsChecked == true))
        {
            yield return $"{role}: the students stay ticked after a good print";
        }

        // After a good print nobody is ticked and Print cards is off: the keyboard goes to the first tick box (BUG-474, DEC-48).
        Until(() => ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, boxes[0]));

        boxes[0].IsChecked = true;
        Settle(window);

        if (Says(page, "were sent to the printer"))
        {
            yield return $"{role}: the message about the last print stays after a tick changes";
        }

        // Searching again keeps the students who are ticked (BUG-446). The button is off while the search reads, so wait for it to be on again.
        Until(() => Named<Button>(page, "ShowIdCards").IsEnabled);
        ShellCheck.Click(Named<Button>(page, "ShowIdCards"));
        Until(() => Named<Button>(page, "ShowIdCards").IsEnabled && StudentBoxes(page).Any());
        Settle(window);

        if (StudentBoxes(page).Count(one => one.IsChecked == true) != 1
            || StudentBoxes(page).Count() != 2)
        {
            yield return $"{role}: a new search drops the students who were ticked, or lists one twice";
        }

        // TASK-089: only the principal and an admin see Export for printer.
        var mayExport = role is Role.Principal or Role.Admin;
        var exports = GalleryCheck.Elements(page).OfType<Button>().Where(one => one.Name == "ExportIdCards").ToList();

        if (exports.Count != (mayExport ? 1 : 0))
        {
            yield return $"{role}: Export for printer is {(exports.Count == 1 ? "shown" : "missing")} for a role that {(mayExport ? "may" : "may not")} save cards for a printer";
        }

        if (mayExport && exports.Count == 1)
        {
            ShellCheck.Click(exports[0]);
            Until(() => Says(page, "Choose a folder to save the files in."));
            Named<TextBox>(page, "ExportIdCardFolder").Text = @"C:\Gallery\Cards";
            ShellCheck.Click(exports[0]);
            Until(() => paper.Exported.Count == 1);
            Until(() => Says(page, "1 file with 2 cards saved"));
            Settle(window);

            if (paper.Exported[0].Cards != 2 || paper.Exported[0].Type != IdCardPageType.Sheet || !Says(page, "Class 1 A - ID cards.pdf")
                || !Says(page, "Check the card address of 1 student") || !Says(page, "A line does not fit on the card of 1 student")
                || !Says(page, "1 card has an empty photo box"))
            {
                yield return $"{role}: the export is not written down once, does not name the file, or does not warn about the address, the line that does not fit and the empty photo box";
            }

            // The keyboard comes back to Export for printer after it ran (BUG-545, DEC-48).
            if (!Waits(() => ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, exports[0])))
            {
                yield return $"{role}: the keyboard is not on Export for printer after an export";
            }

        }
        foreach (var problem in IdCardLookChecks(page, window, paper, role))
        {
            yield return problem;
        }
    }

    // BUG-478 and BUG-480: a slow save and a slow picture. What was chosen when Save was pressed is what is saved, and the newest drawing wins.
    private static IEnumerable<string> SlowLookChecks(CertificatesPage page, ShellWindow window, Certificates paper)
    {
        Named<RadioButton>(page, "LookStandard").IsChecked = true;
        Settle(window);
        paper.HoldSave = new ManualResetEventSlim(false);
        ShellCheck.Click(Named<Button>(page, "SaveLook"));
        Until(() => paper.SaveWaiting);
        Named<RadioButton>(page, "LookModern").IsChecked = true;
        Settle(window);
        paper.HoldSave.Set();
        Until(() => Says(page, "The look was saved"));
        Settle(window);
        paper.HoldSave = null;

        if (paper.SavedLook.Design != CertificateDesign.Standard)
        {
            yield return "A choice made while the look saves is saved instead of the choice at the time of Save";
        }

        if (!UnsavedWork.In(page))
        {
            yield return "A design chosen while the look saved is counted as saved, but it is not";
        }

        // Classic draws slowly, then Modern is chosen at once: the picture stays the one of Modern.
        var shown = GalleryCheck.Elements(page).OfType<Image>().Single(one => one.Width == 420);
        paper.HoldClassic = new ManualResetEventSlim(false);
        var before = paper.DrawnCount;
        Named<RadioButton>(page, "LookClassic").IsChecked = true;
        Settle(window);

        // Classic is held, so the picture on the screen is the one from before. Modern is drawn on another thread: wait until the screen has
        // the new picture, not only until it was drawn.
        var previous = shown.Source;
        Named<RadioButton>(page, "LookModern").IsChecked = true;
        Until(() => paper.DrewSince(before, CertificateDesign.Modern) && !ReferenceEquals(shown.Source, previous));
        Settle(window);
        var modern = Pixels(shown);
        paper.HoldClassic.Set();
        Until(() => paper.DrewSince(before, CertificateDesign.Classic));
        Settle(window);
        Settle(window);
        paper.HoldClassic = null;

        if (!Pixels(shown).AsSpan().SequenceEqual(modern))
        {
            yield return "The preview shows a slow drawing of the design chosen before, not the design chosen last";
        }
    }

    private static byte[] Pixels(System.Windows.Controls.Image image)
    {
        var source = (System.Windows.Media.Imaging.BitmapSource)image.Source;
        var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var bytes = new byte[source.PixelWidth * source.PixelHeight * 4];
        converted.CopyPixels(bytes, source.PixelWidth * 4, 0);
        return bytes;
    }

    // UI-35 look panel: only the principal saves the look, a look that is not saved says so and is not printed, and Back restores it.
    private static IEnumerable<string> IdCardLookChecks(CertificatesPage page, ShellWindow window, Certificates paper, Role role)
    {
        var canSave = GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "SaveIdCardLook");

        if (canSave != (role == Role.Principal))
        {
            yield return $"{role}: Save look is {(canSave ? "there" : "missing")}";
        }

        // One student is ticked: the preview shows the card, and the student whose line does not fit is marked.
        if (!Waits(() => GalleryCheck.Elements(page).OfType<System.Windows.Controls.Image>().Any(one => one.Name == "IdCardPreview" && one.Source is not null)))
        {
            yield return $"{role}: the preview of the card does not appear when a student is ticked";
        }

        if (StudentBoxes(page).Count(one => one.Content.ToString()!.Contains("Does not fit", StringComparison.Ordinal)) != 1)
        {
            yield return $"{role}: the student whose line does not fit is not marked, or another is";
        }

        var style = Named<ComboBox>(page, "IdCardStyle");
        var printed = paper.IdCardSheets.Count;
        style.SelectedIndex = 1;
        Settle(window);

        if (!Says(page, "This look is not saved") || !GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name == "BackToSavedIdCardLook" && one.IsVisible))
        {
            yield return $"{role}: a look that is only tried does not say that it is not saved";
        }

        ShellCheck.Click(Named<Button>(page, "PrintIdCards"));
        Settle(window);

        if (paper.IdCardSheets.Count != printed || !Says(page, "is not saved, and the cards print in the saved look"))
        {
            yield return $"{role}: the cards are printed in the saved look without a word, or the refusal says nothing";
        }

        ShellCheck.Click(Named<Button>(page, "BackToSavedIdCardLook"));
        Settle(window);

        if (style.SelectedIndex != 0 || Says(page, "This look is not saved"))
        {
            yield return $"{role}: Back to the saved look does not bring the saved look back";
        }

        Until(() => ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, style));
    }

    // The tick boxes of the students: the box of the look ("Use house colours") is not one of them.
    private static IEnumerable<CheckBox> StudentBoxes(CertificatesPage page) =>
        GalleryCheck.Elements(page).OfType<CheckBox>().Where(one => one.Name != "IdCardUseHouses");

    private static bool Waits(Func<bool> done)
    {
        try
        {
            Until(done);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static bool Says(System.Windows.FrameworkElement page, string part) => SettingsCheck.Words(page).Any(one => one.Contains(part, StringComparison.Ordinal));

    private static StudentParts PartsWith(Certificates certificates) => Parts(new School()) with
    {
        Certificates = certificates, CertificatePaper = certificates, Pc = certificates, CertificateLook = certificates,
        CertificatePictures = certificates, IdCards = certificates, IdCardPaper = certificates, IdCardPdf = certificates,
        IdCardLooks = certificates, IdCardPreview = certificates, IdCardFit = certificates,
    };

    /// <summary>The certificates in memory, the paper and this PC's printer.</summary>
    private sealed class Certificates : ICertificateStore, ICertificatePaper, IPcSettings, ICertificateLookStore, ICertificatePictures, IIdCardStore, IIdCardPaper, IIdCardPdf, IIdCardLookStore, IIdCardPreview, IIdCardFit
    {
        public CertificateLook SavedLook { get; private set; } = new(CertificateDesign.Standard);

        public bool LookFails { get; set; }

        Result<CertificateLook> ICertificateLookStore.Read() =>
            LookFails ? Result.Failure<CertificateLook>(new AppError(AppErrorKind.Rule, "The data is busy. Please try again.")) : Result.Success(SavedLook);

        public ManualResetEventSlim? HoldSave { get; set; }

        public bool SaveWaiting { get; private set; }

        public ManualResetEventSlim? HoldClassic { get; set; }

        // Written on the thread that draws, read on the thread of the screen.
        private readonly List<CertificateDesign> _drawn = [];

        public int DrawnCount
        {
            get
            {
                lock (_drawn)
                {
                    return _drawn.Count;
                }
            }
        }

        public bool DrewSince(int before, CertificateDesign design)
        {
            lock (_drawn)
            {
                return _drawn.Skip(before).Contains(design);
            }
        }

        public Result Save(CertificateLook look, LetterheadPicture? picture, CurrentUser user)
        {
            if (HoldSave is { } hold)
            {
                SaveWaiting = true;
                hold.Wait(TimeSpan.FromSeconds(20));
                SaveWaiting = false;
            }

            SavedLook = picture is null ? look : look with { LetterheadId = 7 };
            return Result.Success();
        }

        public Result<SchoolSnapshot?> School() =>
            Result.Success<SchoolSnapshot?>(new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal"));

        public byte[] Picture(CertificatePrint certificate, int dotsPerInch)
        {
            var design = certificate.Saved.Design;

            if (design == CertificateDesign.Classic)
            {
                HoldClassic?.Wait(TimeSpan.FromSeconds(20));
            }

            var picture = new CertificatePictures().Picture(certificate, dotsPerInch);
            lock (_drawn)
            {
                _drawn.Add(design);
            }

            return picture;
        }

        public IdCardLook IdCardLook { get; private set; } = new(IdCardStyle.Band, 1, false);

        Result<IdCardLook> IIdCardLookStore.Read() => Result.Success(IdCardLook);

        public Result Save(IdCardLook look, CurrentUser user)
        {
            IdCardLook = look;
            return Result.Success();
        }

        public byte[] Picture(IdCardSheet sheet, int dotsPerInch) => new CertificatePictures().Picture(
            CertificateLookRules.Sample(
                CertificateKind.Transfer, new(CertificateDesign.Standard), new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal"), null, null, hindi: false),
            dotsPerInch);

        // The first student has a line that does not fit: UI-35 marks "Does not fit".
        public IReadOnlySet<long> DoNotFit(IReadOnlyList<IdCardStudent> students, IdCardLook look, bool hindi) => new HashSet<long> { 1 };

        public List<IdCardSheet> IdCardSheets { get; } = [];

        public Result<IReadOnlyList<IdCardStudent>> List(StudentFilter filter, CurrentUser user) =>
            Result.Success<IReadOnlyList<IdCardStudent>>(
            [
                new(1, "Asha Rao", null, "1001", "Class 1 A", "Mohan", "9876500000", false, AddressCheck: true),
                new(2, "Asha Verma", null, "1002", "Class 1 A", "Ravi", null, true),
            ]);

        public Result<IdCardSheet> Read(IReadOnlyList<long> studentIds, CurrentUser user) =>
            Result.Success(new IdCardSheet(
                new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal"), null, "2026-27", false,
                [.. studentIds.Select(id => new IdCardFace(new IdCardStudent(id, "Asha", null, "1", "Class 1 A", null, null, false), null))]));

        public List<(string Class, int Cards, IdCardPageType Type)> Exported { get; } = [];

        public Result RecordExport(CurrentUser user, string className, int cards, IdCardPageType pageType)
        {
            Exported.Add((className, cards, pageType));

            return Result.Success();
        }

        public Result Save(IdCardSheet sheet, IdCardPageType pageType, string path) => Result.Success();

        public bool Exists(string path) => false;


        public TestPrint Print(IdCardSheet sheet, string printer)
        {
            IdCardSheets.Add(sheet);
            return new(true, "Sent");
        }

        private readonly List<IssuedCertificate> _issued = [];

        public List<CertificatePrint> Printed { get; } = [];

        public string? Refuse { get; set; }

        public bool ListFails { get; set; }

        public PcSettings Read() => new("Office", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();

        public TestPrint Print(CertificatePrint certificate, string printer)
        {
            Printed.Add(certificate);
            return new(true, "Sent");
        }

        /// <summary>What the student owes, in paise (Issue 247).</summary>
        public long Dues { get; set; }

        public Result<CertificateStudent> ReadStudent(long studentId, CurrentUser user) =>
            Result.Success(new CertificateStudent(studentId, 1, "Asha Rao", "1001", true, Dues, null));

        public Result<SavedCertificate> Issue(IssueCertificate request, CurrentUser user)
        {
            if (Refuse is not null)
            {
                return Result.Failure<SavedCertificate>(new AppError(AppErrorKind.Rule, Refuse));
            }

            var school = new SchoolSnapshot("Gallery School", null, "1 Road", null, "0141", null, null, null, "Principal");
            var person = new CertificatePerson("Asha Rao", null, "1001", "Class 1 A", "Mohan", new DateOnly(2016, 5, 1), new DateOnly(2026, 4, 1), "1 Road");
            var print = new CertificateSnapshot(
                $"CHR/{_issued.Count + 1:0000}", request.Kind, new DateOnly(2026, 12, 24), school, person, request.LeftOn, request.Reason, request.Conduct);
            _issued.Insert(0, new IssuedCertificate(_issued.Count + 1, request.StudentId, print, 0, null, false));
            return Result.Success(new SavedCertificate(_issued[0].Id, print));
        }

        public Result<IReadOnlyList<IssuedCertificate>> List(long? studentId, CurrentUser user) =>
            ListFails
                ? Result.Failure<IReadOnlyList<IssuedCertificate>>(new AppError(AppErrorKind.Outside, "The certificates could not be read."))
                : Result.Success<IReadOnlyList<IssuedCertificate>>([.. _issued]);

        public Result<byte[]?> Logo(long logoId) => Result.Success<byte[]?>(null);

        public Result Cancel(long certificateId, string reason, CurrentUser user)
        {
            var at = _issued.FindIndex(one => one.Id == certificateId);
            _issued[at] = _issued[at] with { IsCancelled = true, CancelReason = reason };
            return Result.Success();
        }
    }

    // Issue 253: the Certificates page fits a window of half a screen on every tab: the search rows and the cards wrap, the issue form has its preview
    // under it, the look has its preview under the designs, and the ID cards page has its rows of boxes wrapped and the words of a student whole.
    private static IEnumerable<string> CertificatesHalfWidth(ThemeService themes, string folder)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            GalleryCheck.Note($"Certificates page at {width}");
            var paper = new Certificates();
            var page = new CertificatesPage(PartsWith(paper), User(Role.Principal));
            var window = ShellCheck.Open(themes, Role.Principal, width, height, false, at => at == PageId.Certificates ? page : null);
            window.Go(PageId.Certificates);
            Settle(window);
            var tabs = Named<SegmentedChoice>(page, "CertificateTabs");

            foreach (var tab in tabs.Items.Cast<string>().ToList())
            {
                tabs.SelectedItem = tab;
                Settle(window);

                if (tab == "Issue")
                {
                    // A found student, and the form with its preview.
                    Named<TextBox>(page, "FindStudent").Text = "Asha";
                    ShellCheck.Click(Named<Button>(page, "FindButton"));
                    Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(one => Equals(one.Content, "Choose")));
                    Settle(window);

                    foreach (var problem in CertificatesPageProblems(window, page, $"certificates Issue (found) {width}"))
                    {
                        yield return problem;
                    }

                    ShellCheck.Click(GalleryCheck.Elements(page).OfType<Button>().First(one => Equals(one.Content, "Choose")));
                    Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "CertificateKind"));
                    Named<ComboBox>(page, "CertificateKind").SelectedItem = "Character certificate";
                    Settle(window);
                    Named<TextBox>(page, "CertificateConduct").Text = "Very good";
                    Settle(window);

                    foreach (var problem in CertificatesPageProblems(window, page, $"certificates Issue (form) {width}"))
                    {
                        yield return problem;
                    }

                    if (width == 546)
                    {
                        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "certificates-half-issue-546.png"));
                    }

                    page.AskToLeave = _ => true;
                    ShellCheck.Click(Named<Button>(page, "BackFromForm"));
                    Settle(window);
                    continue;
                }

                if (tab == "Look")
                {
                    Until(() => GalleryCheck.Elements(page).OfType<LookView>().Any());
                }

                if (tab == "ID cards")
                {
                    Settle(window);
                    Named<TextBox>(page, "FindIdCards").Text = "Asha";
                    ShellCheck.Click(Named<Button>(page, "ShowIdCards"));
                    Until(() => StudentBoxes(page).Any());
                }

                Settle(window);

                foreach (var problem in CertificatesPageProblems(window, page, $"certificates {tab} {width}"))
                {
                    yield return problem;
                }
            }

            page.AskToLeave = _ => true;
            window.AskToLeave = () => true;
            window.Close();
        }
    }

    private static IEnumerable<string> CertificatesPageProblems(ShellWindow window, CertificatesPage page, string size)
    {
        foreach (var problem in HalfWidthProbe.Problems(window, page, size))
        {
            yield return problem;
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{size}: {problem}";
        }
    }
}
