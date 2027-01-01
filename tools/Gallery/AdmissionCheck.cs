using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI12_Admission;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>TEST-112, TEST-113 and the rest of UI-12. The fees themselves are checked in AdmissionPreviewTests.</summary>
internal static partial class StudentsCheck
{
    private const string NewName = "Kiran Patil";
    private const string NewPhone = "98765-00001";

    private static IEnumerable<string> Admissions(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(AdmissionLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(AdmissionLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(AdmissionLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(AdmitWithTheLeast(themes, folder));
        problems.AddRange(HouseAndCardAddress(themes));
        problems.AddRange(AdmitDuplicate(themes, folder));
        problems.AddRange(WrongBoxes(themes, folder));
        problems.AddRange(ClassAndFees(themes));
        problems.AddRange(LeaveAdmission(themes));
        problems.AddRange(WhoAdmits(themes));
        problems.AddRange(AdmissionHalfWidth(themes));
        return problems;
    }

    // Every card with nothing cut off, and Save always in the footer.
    private static IEnumerable<string> AdmissionLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, page, view) = OpenAdmission(themes, new School(), Role.AdmissionClerk, width, height, theme == AppTheme.Dark);
        var name = $"admission-{theme}-{width}";
        FillAdmission(page, "9876543210");
        Named<TextBox>(page, "MotherName").Text = "Lata Patil";
        Until(() => view.IsReady);
        Settle(window);
        var body = GalleryCheck.Elements(view).OfType<ScrollViewer>().First(scroll => scroll.ScrollableHeight > 0);

        foreach (var part in new[] { "top", "end" })
        {
            Settle(window);

            foreach (var problem in GalleryCheck.Cut(page))
            {
                yield return $"{name} {part}: {problem}";
            }

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                yield return $"{name} {part}: the whole page scrolls";
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
            body.ScrollToEnd();
        }

        if (page.MainButton is not { Content: "Save", IsVisible: true })
        {
            yield return $"{name}: Save is not in the footer";
        }

        Leave(window, view);
    }

    // TASK-087: the House list, and the address for the ID card that follows the full address until it is typed.
    private static IEnumerable<string> HouseAndCardAddress(ThemeService themes)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal, parts: Parts(school) with { Houses = new HouseList() });
        ShellCheck.Click(page.MainButton!);
        Until(() => page.Admission?.IsReady == true);
        Settle(window);
        var view = page.Admission!;
        FillAdmission(page, NewPhone);
        var address = Named<TextBox>(page, "Address");
        var card = Named<TextBox>(page, "IdCardAddress");
        var count = Named<TextBlock>(page, "IdCardAddressCount");
        address.Text = "House 214, Gandhi Nagar, Near Water Tank, Jaipur";

        if (card.Text != "House 214, Gandhi Nagar," || count.Text != "24 of 28" || card.MaxLength != 28)
        {
            yield return $"The ID card address does not follow the full address, cut at a word end with its count: {card.Text} {count.Text}";
        }

        card.Text = "Gandhi Nagar";
        address.Text = "7 Park Street, Ajmer";

        if (card.Text != "Gandhi Nagar" || count.Text != "12 of 28")
        {
            yield return "The ID card address is filled again after it was typed by hand";
        }

        // BUG-524: a card address that is wrong gets the keyboard, like an empty name.
        card.Text = string.Empty;
        ShellCheck.Click(page.MainButton!);
        Settle(window);

        if (!IsOn(window, card) || Named<CheckBox>(page, "IdCardAddressRight").Visibility == Visibility.Visible)
        {
            yield return "A wrong ID card address does not get the keyboard, or a new student is asked whether it is right";
        }

        card.Text = "Gandhi Nagar";
        var house = Named<ComboBox>(page, "HouseBox");

        if (house.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(["No house", "Ashoka", "Bose"]) is false)
        {
            yield return "The House list is not No house and then the houses of the school";
        }

        Pick(house, "Bose");
        Until(() => view.IsReady);
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);
        Settle(window);

        if (school.Admitted?.Student is not { HouseId: 2, IdCardAddress: "Gandhi Nagar", IdCardAddressByHand: true, Address: "7 Park Street, Ajmer" })
        {
            yield return $"The house and the ID card address were not saved as chosen: {school.Admitted?.Student}";
        }

        Leave(window, view);
    }

    // TEST-112
    private static IEnumerable<string> AdmitWithTheLeast(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page, view) = OpenAdmission(themes, school, Role.Principal);

        if (!IsOn(window, Named<TextBox>(page, "FullName")) || Named<TextBox>(page, "AdmissionNo").Text != "2026/20"
            || Named<DatePicker>(page, "Admitted").SelectedDate != Today.ToDateTime(TimeOnly.MinValue) || page.HasUnsavedWork)
        {
            yield return "A new admission does not start with the cursor in the name, the next number and today";
        }

        FillAdmission(page, NewPhone);
        Until(() => view.IsReady);
        var words = SettingsCheck.Words(page);

        if (!words.Contains("₹4,000") || !words.Any(word => word.StartsWith("First due date: 24 Dec 2026", StringComparison.Ordinal))
            || !words.Contains("No other student has this phone number."))
        {
            yield return $"The fees of the year are not shown before saving: {string.Join(" / ", words)}";
        }

        // DEC-101: only an admission before the school's first month is told when fees start.
        const string Start = "Fees start from April 2026, the month this school began using the program. "
            + "Anything owed before that is entered as previous dues.";

        if (words.Contains(Start))
        {
            yield return "An admission of today is told that fees start from the school's first month";
        }

        var admitted = Named<DatePicker>(page, "Admitted");
        school.FeesStartLater = new DateOnly(2026, 4, 1);
        admitted.SelectedDate = new DateTime(2026, 3, 10);
        Until(() => SettingsCheck.Words(page).Contains(Start));

        if (!SettingsCheck.Words(page).Contains(Start))
        {
            yield return "An admission before the school's first month is not told when fees start";
        }

        // BUG-241: a date after the school year is refused, and takes the line away too.
        admitted.SelectedDate = new DateTime(2027, 4, 1);
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains(ImportCheck.AfterYear));
        words = SettingsCheck.Words(page);

        if (!words.Contains(ImportCheck.AfterYear) || words.Contains(Start))
        {
            yield return "The fees start line stays when a date after the school year is refused";
        }

        // BUG-237: in a later school year the year decides, and is named.
        school.FeesStartIsYear = true;
        admitted.SelectedDate = new DateTime(2026, 3, 11);
        const string Year = "Fees start from April 2026, the start of this school year. "
            + "Anything owed before that is entered as previous dues.";
        Until(() => SettingsCheck.Words(page).Contains(Year));

        if (!SettingsCheck.Words(page).Contains(Year))
        {
            yield return "A later school year is not named as the start of the fees";
        }

        // BUG-235: a class with streams empties the section, and the line goes at once.
        Pick(Named<ComboBox>(page, "ClassBox"), "Class 11");
        Until(() => view.IsReady && !SettingsCheck.Words(page).Contains(Year));

        if (SettingsCheck.Words(page).Contains(Year))
        {
            yield return "The fees start line stays while no section is chosen";
        }

        school.FeesStartIsYear = false;
        Pick(Named<ComboBox>(page, "ClassBox"), "Class 1");
        Pick(Named<ComboBox>(page, "SectionBox"), "A");

        school.FeesStartLater = null;
        admitted.SelectedDate = Today.ToDateTime(TimeOnly.MinValue);
        Until(() => view.IsReady && !SettingsCheck.Words(page).Contains(Start));

        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);
        Settle(window);
        var saved = school.Admitted;

        if (saved is not { Student: { FullName: NewName, Gender: Gender.Female }, ClassSectionId: 1, Photo: null }
            || saved.Student.DateOfBirth != new DateOnly(2018, 3, 5) || saved.Student.AdmissionDate != Today
            || saved.Parents is not [{ Name: "Mohan Patil", Phone: "9876500001", IsMain: true }])
        {
            yield return $"The admission was not saved as typed: {saved}";
        }

        words = SettingsCheck.Words(page);

        if (!words.Contains("Kiran Patil was admitted to Class 1 A.") || !words.Contains("2026/20") || page.MainButton is not null
            || page.HasUnsavedWork || !IsOn(window, Named<Button>(page, "OpenAdmitted")))
        {
            yield return "The success page does not say who was admitted";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "admission-done.png"));

        // Another one starts empty.
        ShellCheck.Click(Named<Button>(page, "AddAnother"));
        Until(() => view.IsReady);
        Settle(window);

        if (Named<TextBox>(page, "FullName").Text.Length > 0 || page.HasUnsavedWork || page.MainButton is not { Content: "Save", IsEnabled: true }
            || !IsOn(window, Named<TextBox>(page, "FullName")))
        {
            yield return "Add another does not start an empty admission";
        }

        FillAdmission(page, "9876500002", "Sonu Patil");
        Until(() => view.IsReady);
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "OpenAdmitted"));
        Until(() => page.Profile?.IsReady == true);
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("Sonu Patil") || page.MainButton is not { Content: "Edit" })
        {
            yield return "Open profile does not open the new student";
        }

        ShellCheck.Click(Named<Button>(page, "ToList"));
        Until(() => Names(page).Contains("Sonu Patil"));

        if (!Names(page).Contains(NewName) || !Names(page).Contains("Sonu Patil"))
        {
            yield return "The new students are not in the list";
        }

        window.Close();
    }

    // TEST-113
    private static IEnumerable<string> AdmitDuplicate(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page, view) = OpenAdmission(themes, school, Role.Admin, 1080, 560);
        FillAdmission(page, NewPhone, "asha rao", new DateTime(2016, 5, 1));

        // Pressed before the app has looked while typing.
        ShellCheck.Click(page.MainButton!);
        Until(() => IsWarned(page) && view.IsReady);
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (school.Admitted is not null || !words.Contains("This student may be in the app already")
            || !words.Any(word => word.StartsWith("Asha Rao, Class 1 A, admission no. 2026/1", StringComparison.Ordinal))
            || !IsOn(window, Named<Button>(page, "OpenDuplicate")))
        {
            yield return $"A possible duplicate is not shown before saving: {string.Join(" / ", words)}";
        }

        // BUG-161
        if (!words.Contains("₹4,000") || words.Contains("Choose a class and section to see the year's fees."))
        {
            yield return "The fees are not shown beside the warning after a fast Save";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"admission duplicate: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "admission-duplicate.png"));

        // Looking at the other student loses nothing.
        ShellCheck.Click(Named<Button>(page, "OpenDuplicate"));
        Until(() => page.Profile?.IsReady == true);
        Settle(window);

        if (page.Profile is null || !page.HasUnsavedWork || !SettingsCheck.Words(page).Contains("Back to new admission"))
        {
            yield return "Open does not show the other student, or forgets the admission";
        }

        ShellCheck.Click(Named<Button>(page, "ToList"));
        Until(() => page.Admission is not null && view.IsReady && IsWarned(page));
        Settle(window);

        if (page.Admission != view || Named<TextBox>(page, "FullName").Text != "asha rao" || page.MainButton is not { Content: "Save" }
            || !IsOn(window, Named<Button>(page, "OpenDuplicate")))
        {
            yield return "Back from the other student does not come back to the admission";
        }

        // Pressed while typing, it only puts the warning away, and Save does not ask about the same student again.
        ShellCheck.Click(Named<Button>(page, "ContinueAnyway"));
        Settle(window);

        if (school.Admitted is not null || IsWarned(page) || !IsOn(window, page.MainButton!))
        {
            yield return "Continue anyway while typing does not only put the warning away";
        }

        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);

        if (school.Admitted?.Student.FullName != "asha rao")
        {
            yield return "A student is not saved after Continue anyway";
        }

        // Pressed after Save, it saves.
        ShellCheck.Click(Named<Button>(page, "AddAnother"));
        Until(() => view.IsReady);
        FillAdmission(page, NewPhone, "Binu Shah", new DateTime(2016, 5, 1));
        ShellCheck.Click(page.MainButton!);
        Until(() => IsWarned(page) && view.IsReady);

        // BUG-159: a refusal without a box of its own.
        school.NoSetup = true;
        ShellCheck.Click(Named<Button>(page, "ContinueAnyway"));
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains("Finish setup first."));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("Finish setup first.") || !IsOn(window, page.MainButton!))
        {
            yield return "The keyboard is not on Save after a refusal that follows Continue anyway";
        }

        school.NoSetup = false;
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);

        if (view.Form is not null || school.Admitted?.Student.FullName != "Binu Shah")
        {
            yield return "Continue anyway after Save does not save";
        }

        Leave(window, view);
    }

    private static IEnumerable<string> WrongBoxes(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page, view) = OpenAdmission(themes, school, Role.Principal, 1080);
        ShellCheck.Click(page.MainButton!);
        Settle(window);
        var words = SettingsCheck.Words(page);
        string[] wanted =
        [
            StudentMessages.NoName, StudentMessages.NoBirthDate, StudentMessages.NoGender, StudentMessages.NoParent, "Choose the class.",
        ];

        if (wanted.Except(words).ToList() is { Count: > 0 } missing || !IsOn(window, Named<TextBox>(page, "FullName")))
        {
            yield return $"An empty admission does not say what is missing: {string.Join(", ", wanted.Except(words))}";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"admission errors: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "admission-errors.png"));

        // DEC-51: two zeros in front mean that a digit is missing.
        FillAdmission(page, "00987654321");
        Named<DatePicker>(page, "Born").SelectedDate = Today.AddDays(1).ToDateTime(TimeOnly.MinValue);
        ShellCheck.Click(page.MainButton!);
        Settle(window);
        words = SettingsCheck.Words(page);

        if (!words.Contains(StudentMessages.WrongPhone) || !words.Contains(StudentMessages.FutureBirthDate) || words.Contains(StudentMessages.NoName))
        {
            yield return "A wrong phone number and a birth date in the future are not refused";
        }

        // The main contact follows the phones, until the user chooses one without a phone.
        FillAdmission(page, string.Empty);
        Named<TextBox>(page, "MotherName").Text = "Lata";
        Named<TextBox>(page, "MotherPhone").Text = "9876500003";
        Settle(window);

        if (Named<RadioButton>(page, "MotherMain").IsChecked != true)
        {
            yield return "The only parent with a phone is not the main contact";
        }

        var father = Named<RadioButton>(page, "FatherMain");
        father.IsChecked = true;
        father.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ShellCheck.Click(page.MainButton!);
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(StudentMessages.NoMainPhone) || !IsOn(window, Named<TextBox>(page, "FatherPhone")))
        {
            yield return "A main contact without a phone is not refused";
        }

        // A refusal of the data is shown at its box, with everything still there.
        Named<TextBox>(page, "FatherPhone").Text = NewPhone;
        Named<TextBox>(page, "Srn").Text = "TAKEN";
        ShellCheck.Click(page.MainButton!);
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains("Another student already has this SRN or APAAR ID."));
        Settle(window);

        if (!IsOn(window, Named<TextBox>(page, "Srn")) || !view.Form!.IsEnabled || school.Admitted is not null)
        {
            yield return "An SRN that is taken is not shown at its box";
        }

        // A photo in another format.
        var file = Path.Combine(folder, "admission-photo.jpg");
        File.WriteAllText(file, "This is not a photo.");
        view.ChooseFile = _ => file;
        ShellCheck.Click(Named<Button>(page, "ChoosePhoto"));

        if (!SettingsCheck.Words(page).Contains("This file is not a photo the app can read."))
        {
            yield return "A photo in the wrong format is not refused";
        }

        File.WriteAllBytes(file, School.Picture);
        ShellCheck.Click(Named<Button>(page, "ChoosePhoto"));
        Named<TextBox>(page, "Srn").Text = "FREE";
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);
        File.Delete(file);

        if (school.Admitted is not { Photo.Length: > 0, Parents: [{ IsMain: true, Relation: ParentRelation.Father }, { IsMain: false }] })
        {
            yield return "The photo or the parents were not saved";
        }

        Leave(window, view);
    }

    private static IEnumerable<string> ClassAndFees(ThemeService themes)
    {
        var school = new School();
        var (window, page, view) = OpenAdmission(themes, school, Role.AdmissionClerk);
        var (classes, sections) = (Named<ComboBox>(page, "ClassBox"), Named<ComboBox>(page, "SectionBox"));

        // Not drawn before a class with streams is chosen.
        var streams = (ComboBox)LogicalTreeHelper.FindLogicalNode(view, "StreamBox");
        var words = SettingsCheck.Words(page);

        if (string.Join(", ", classes.Items.Cast<object>()) != "Class 1, Class 2, Class 11" || sections.IsEnabled || streams.IsVisible
            || !words.Any(word => word.Contains("no section yet: Class 3", StringComparison.Ordinal))
            || !words.Contains("Choose a class and section to see the year's fees."))
        {
            yield return "The class card does not start with the classes that have a section";
        }

        FillAdmission(page, "9876543210");
        Pick(classes, "Class 11");
        Settle(window);

        if (!streams.IsVisible || string.Join(", ", streams.Items.Cast<object>()) != "Science, Commerce" || sections.IsEnabled)
        {
            yield return "A class with streams does not ask for the stream first";
        }

        Pick(streams, "Commerce");
        Settle(window);
        var choices = string.Join(", ", sections.Items.Cast<object>());
        Pick(streams, "Science");
        Until(() => view.IsReady);
        Settle(window);

        if (choices != "A, B" || sections.SelectedItem?.ToString() != "A"
            || !SettingsCheck.Words(page).Any(word => word.StartsWith("No fees are set for this class yet.", StringComparison.Ordinal)))
        {
            yield return "The only section is not chosen, or a class without fees gives no warning";
        }

        // A brother or sister with the same phone makes the fees smaller.
        Pick(classes, "Class 1");
        Pick(sections, "B");
        Until(() => view.IsReady);
        Settle(window);

        // The wheel over a closed list does not change the choice (TEST-247): it is handled, and the page scrolls. Turned both ways, on the
        // last choice and on the first.
        foreach (var (choice, delta) in new[] { ("B", -120), ("B", 120), ("A", 120), ("A", -120) })
        {
            Pick(sections, choice);
            sections.Focus();
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            sections.RaiseEvent(wheel);
            Settle(window);

            if (sections.SelectedItem?.ToString() != choice || !wheel.Handled)
            {
                yield return $"The wheel ({delta}) over a closed section list on {choice} changed the section or was not passed to the page";
            }
        }

        // A section is never chosen for the user: changing the class and back leaves none chosen, and the one picked next is the one saved.
        Pick(classes, "Class 2");
        Settle(window);
        Pick(classes, "Class 1");
        Settle(window);

        if (sections.SelectedItem is not null || !sections.IsEnabled)
        {
            yield return "Changing the class and back chose a section by itself";
        }

        Pick(sections, "A");
        Pick(classes, "Class 2");
        Pick(classes, "Class 1");
        Pick(sections, "B");
        Pick(sections, "A");
        Until(() => view.IsReady);
        Settle(window);

        if (sections.SelectedItem?.ToString() != "A")
        {
            yield return "The section shown is not the section picked last";
        }

        // Back on B, as before, so that the next pick of A is a change.
        Pick(sections, "B");
        Until(() => view.IsReady);
        Settle(window);

        // The wheel over a text box, a date box, a table or plain text scrolls the page too (TEST-247).
        foreach (var problem in GalleryCheck.WheelProblems(page, "Admission"))
        {
            yield return problem;
        }

        var tick = GalleryCheck.Elements(Named<StackPanel>(page, "Siblings")).OfType<CheckBox>().First();
        var full = SettingsCheck.Words(page).Contains("₹4,000");
        tick.IsChecked = true;
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains("₹3,600"));

        if (!full || !SettingsCheck.Words(page).Contains("₹400 sibling discount is already taken off."))
        {
            yield return "Ticking a sister does not show the smaller fees";
        }

        // Without the data nothing is shown as if it were right, and it can be tried again.
        school.Fails = true;
        Pick(sections, "A");
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains("Try again"));
        var stale = SettingsCheck.Words(page).Contains("₹3,600");
        school.Fails = false;
        ShellCheck.Click(Button(page, "Try again"));
        Until(() => view.IsReady && SettingsCheck.Words(page).Contains("₹3,600"));

        if (stale || !SettingsCheck.Words(page).Contains("₹3,600"))
        {
            yield return "Fees that could not be read are not read again";
        }

        var subject = GalleryCheck.Elements(view.Form!).OfType<CheckBox>().First(box => Equals(box.Content, "Sanskrit"));
        subject.IsChecked = true;
        ShellCheck.Click(page.MainButton!);
        Until(() => view.Form is null);

        if (school.Admitted is not { ClassSectionId: 1, OptionalSubjectIds: [71], SiblingIds: [1] })
        {
            yield return "The section, the optional subject or the sister was not saved";
        }

        Leave(window, view);
    }

    // The acceptance of TASK-041: closing with unsaved work asks first.
    private static IEnumerable<string> LeaveAdmission(ThemeService themes)
    {
        var (window, page, view) = OpenAdmission(themes, new School(), Role.Principal);
        var asked = 0;
        var answer = false;

        bool Ask()
        {
            asked++;
            return answer;
        }

        view.AskToLeave = window.AskToLeave = Ask;
        ShellCheck.Click(Named<Button>(page, "ToList"));
        Settle(window);

        if (asked != 0 || page.Admission is not null)
        {
            yield return "Leaving an empty admission asks, or does not leave";
        }

        ShellCheck.Click(page.MainButton!);
        Until(() => page.Admission?.IsReady == true);
        view = page.Admission!;
        view.AskToLeave = Ask;
        Named<TextBox>(page, "FullName").Text = "Half typed";
        ShellCheck.Click(Named<Button>(page, "ToList"));
        window.Go(PageId.Home);
        window.Close();
        Settle(window);

        if (asked != 3 || page.Admission != view || !window.IsVisible)
        {
            yield return $"Leaving a half typed admission asked {asked} times instead of 3, or left anyway";
        }

        answer = true;
        ShellCheck.Click(Named<Button>(page, "ToList"));
        Settle(window);

        if (page.Admission is not null || page.HasUnsavedWork)
        {
            yield return "Leave does not leave the admission";
        }

        window.Close();
    }

    private static IEnumerable<string> WhoAdmits(ThemeService themes)
    {
        foreach (var role in new[] { Role.Accountant, Role.Receptionist, Role.Teacher })
        {
            var (window, page) = Open(themes, new School(), role);

            if (page.MainButton is not null || window.Shortcut(Key.N, ModifierKeys.Control))
            {
                yield return $"{role} can start a new admission";
            }

            window.Close();
        }

        // BUG-163: Ctrl+N starts one from the list, and does nothing on the form.
        var (keys, list) = Open(themes, new School(), Role.AdmissionClerk);

        if (!keys.Shortcut(Key.N, ModifierKeys.Control) || list.Admission is not { } started)
        {
            yield return "Ctrl+N does not start a new admission";
        }
        else
        {
            Until(() => started.IsReady);

            if (keys.Shortcut(Key.N, ModifierKeys.Control) || list.Admission != started)
            {
                yield return "Ctrl+N starts another admission from the form";
            }
        }

        keys.Close();

        // A school without students offers it in the middle of the page too.
        var (empty, students) = Open(themes, new School { IsEmpty = true }, Role.Admin, wait: "No students yet");
        ShellCheck.Click(Button(students, "Add student"));
        Until(() => students.Admission?.IsReady == true);

        if (students.Admission is null)
        {
            yield return "Add student does not start an admission";
        }

        empty.Close();
    }

    // Issue 253 (DEC-155): the admission form, filled in with a class and a section (so the fees are shown), in a window of half a screen and in the
    // smallest one: no sideways scroll bar, nothing past the right edge, nothing cut, no dots, no word broken. In a wide window (1366) the boxes
    // stand in 3 columns (4 for the parents), as before.
    private static IEnumerable<string> AdmissionHalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
        {
            var (window, page, view) = OpenAdmission(themes, new School(), Role.AdmissionClerk, width, height);
            FillAdmission(page, "9876543210");
            Named<TextBox>(page, "MotherName").Text = "Lata Patil";
            Until(() => view.IsReady);
            Settle(window);
            var where = $"Admission, at {width} wide";

            foreach (var problem in HalfWidthProbe.Problems(window, page, where))
            {
                yield return problem;
            }

            foreach (var problem in StaffCheck.BrokenWords(page, where))
            {
                yield return problem;
            }

            if (width == 1366)
            {
                var name = Named<TextBox>(page, "FullName");
                var born = Named<DatePicker>(page, "Born");
                var father = Named<TextBox>(page, "FatherName");
                var occupation = Named<TextBox>(page, "FatherOccupation");

                if (Math.Abs(name.TranslatePoint(default, page).Y - born.TranslatePoint(default, page).Y) > 2
                    || Math.Abs(father.TranslatePoint(default, page).Y - occupation.TranslatePoint(default, page).Y) > 2)
                {
                    yield return $"{where}: the boxes are not in 3 columns (4 for the parents), as before";
                }

                // BUG-846: the table of fees stands at the left, under its heading, not in the middle of the card.
                var heading = Below(page).OfType<TextBlock>().FirstOrDefault(text => text.Text == "What this class costs" && text.IsVisible);
                var tuition = Below(page).OfType<TextBlock>().FirstOrDefault(text => text.Text == "Tuition" && text.IsVisible);

                if (heading is null || tuition is null)
                {
                    yield return $"{where}: the fees are not shown (\"What this class costs\" or \"Tuition\" is missing)";
                }
                else if (Math.Abs(tuition.TranslatePoint(default, page).X - heading.TranslatePoint(default, page).X) > 2)
                {
                    yield return $"{where}: the table of fees does not start at the same place as its heading (BUG-846)";
                }
            }

            Leave(window, view);
        }
    }

    private static (ShellWindow Window, StudentsPage Page, AdmissionView View) OpenAdmission(
        ThemeService themes, School school, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var (window, page) = Open(themes, school, role, width, height, dark);
        ShellCheck.Click(page.MainButton!);
        Until(() => page.Admission?.IsReady == true);
        Settle(window);
        return (window, page, page.Admission!);
    }

    // Only what must be filled in.
    private static void FillAdmission(StudentsPage page, string phone, string name = NewName, DateTime? born = null)
    {
        Named<TextBox>(page, "FullName").Text = name;
        Named<DatePicker>(page, "Born").SelectedDate = born ?? new DateTime(2018, 3, 5);
        Named<ComboBox>(page, "GenderBox").SelectedItem = Gender.Female;
        Named<TextBox>(page, "FatherName").Text = "Mohan Patil";
        Named<TextBox>(page, "FatherPhone").Text = phone;
        Pick(Named<ComboBox>(page, "ClassBox"), "Class 1");
        Pick(Named<ComboBox>(page, "SectionBox"), "A");
    }

    // Not there at all in the moment that the page comes back.
    private static bool IsWarned(StudentsPage page) =>
        Below(page).OfType<Border>().FirstOrDefault(part => part.Name == "DuplicateWarning") is { IsVisible: true };

    // A window with unsaved work would ask, and nobody is there to answer.
    private static void Leave(ShellWindow window, AdmissionView view)
    {
        view.AskToLeave = window.AskToLeave = () => true;
        window.Close();
    }

    /// <summary>Two houses of the school, for the House list.</summary>
    private sealed class HouseList : IHouseStore
    {
        private static readonly HouseChoice[] All = [new(1, "Ashoka", HouseColour.Red, true), new(2, "Bose", HouseColour.Green, true)];

        public Result<IReadOnlyList<House>> Read() => throw new NotSupportedException();

        public Result<IReadOnlyList<HouseChoice>> Choices(long? alsoId) => Result.Success<IReadOnlyList<HouseChoice>>(All);

        public Result Add(string name, HouseColour colour, CurrentUser user) => throw new NotSupportedException();

        public Result Change(long id, long version, string name, HouseColour colour, CurrentUser user) => throw new NotSupportedException();

        public Result SetActive(long id, long version, bool active, CurrentUser user) => throw new NotSupportedException();
    }

    private sealed partial class School
    {
        public Admission? Admitted { get; private set; }

        public bool NoSetup { get; set; }

        public DateOnly? FeesStartLater { get; set; }

        public bool FeesStartIsYear { get; set; }

        // The data refuses a date after the school year, as it does when saving.
        public Result<AdmissionPreview> Preview(AdmissionPlan plan, CurrentUser user) => plan.AdmissionDate > new DateOnly(2027, 3, 31)
            ? Result.Failure<AdmissionPreview>(new AppError(AppErrorKind.Rule, ImportCheck.AfterYear))
            : Ready(() =>
        {
            var share = plan.SiblingIds.Count > 0 ? 90 : 100;
            var has = plan.ClassSectionId is > 0 and < 4;
            return new AdmissionPreview(
                NextNumber,
                has
                    ? Enumerable.Range(0, 4)
                        .Select(month => new PlannedCharge(
                            month == 0 ? "Admission" : "Tuition", month == 0 ? "2026-27" : new[] { "January", "February", "March" }[month - 1],
                            month == 0 ? Today : new DateOnly(2027, month, 10), Rupees(10 * share), Rupees(10 * (100 - share))))
                        .ToList()
                    : [],
                has, ["Class 3"]) { FeesStartLater = plan.ClassSectionId is null ? null : FeesStartLater, FeesStartIsYear = FeesStartIsYear };
        });

        public Result<AdmitOutcome> Admit(Admission admission, bool continueAnyway, CurrentUser user)
        {
            if (admission.Student.SrnApaarId == "TAKEN")
            {
                return Result.Failure<AdmitOutcome>(new AppError(AppErrorKind.Rule, "Another student already has this SRN or APAAR ID."));
            }

            var found = FindDuplicates(new DuplicateSearch(admission.Student.FullName, null, admission.Student.DateOfBirth, [], null)).Value;

            if (!continueAnyway && found.Count > 0)
            {
                return Result.Success(new AdmitOutcome(null, null, found));
            }

            if (NoSetup)
            {
                return Result.Failure<AdmitOutcome>(new AppError(AppErrorKind.Rule, "Finish setup first."));
            }

            Admitted = admission;
            var number = NextNumber;
            var id = Students.Count + 1;
            Students.Add(Person(id, number, admission.Student.FullName, null, (int)admission.ClassSectionId!, null) with
            {
                Student = admission.Student,
                Parents = admission.Parents,
            });
            return Result.Success(new AdmitOutcome(id, number, []));
        }

        public Result<IReadOnlyList<Duplicate>> FindDuplicates(DuplicateSearch search) => Ready<IReadOnlyList<Duplicate>>(() => Students
            .Where(one => string.Equals(one.Student.FullName, search.Name, StringComparison.OrdinalIgnoreCase)
                && one.Student.DateOfBirth == search.DateOfBirth)
            .Select(one => new Duplicate(Summary(one), [DuplicateReason.SameNameAndBirthDate]))
            .ToList());

        public Result<IReadOnlyList<StudentSummary>> FindByParentPhone(IReadOnlyList<string> phoneDigits, long? exceptStudentId) =>
            Ready<IReadOnlyList<StudentSummary>>(() => Students
                .Where(one => one.Parents.Any(parent => parent.Phone is { } phone && phoneDigits.Contains(phone))).Select(Summary).ToList());

        private string NextNumber => $"2026/{Students.Count + 16}";

        private static StudentSummary Summary(StudentProfile one) => new(
            one.Id, one.AdmissionNo, one.Student.FullName, one.Student.DateOfBirth!.Value, one.Place!.ClassName);
    }
}
