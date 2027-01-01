using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI37_Staff;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-052: UI-37, Staff, on made-up staff. Writes 4 pictures.</summary>
internal static class StaffCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Empty(themes));
        problems.AddRange(HalfWidth(themes));
        problems.AddRange(WithLogin(themes));
        problems.AddRange(BankReadFails(themes));
        problems.AddRange(LeaveAsks(themes));
        problems.AddRange(Hidden(themes));
        problems.AddRange(SalaryFlow(themes));
        problems.AddRange(AdvanceFlow(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The list, and the drawer of one staff member beside it, with nothing cut off.
    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var (window, page, _) = Open(themes, new Office(), Role.Principal, 1366, 720, theme == AppTheme.Dark);
        var name = $"staff-{theme}";
        var words = Words(page);

        foreach (var word in new[] { "Sunita Verma", "S0001", "Teacher", "Rakesh Kumar", "Working", "Left" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the list does not show {word}";
            }
        }

        var scroll = (ScrollViewer)window.FindName("PageScroll");

        if (scroll.ScrollableHeight > 0.5)
        {
            yield return $"{name}: the page scrolls by {scroll.ScrollableHeight:0}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-list.png"));
        OpenRow(page, "Sunita Verma");

        if (!page.Tabs.IsVisible || page.Tabs.Items.Count != 4)
        {
            yield return $"{name}: the drawer of a staff member has no Details, Leave, Salary and Advances tabs";
        }

        page.Tabs.SelectedIndex = 1;
        Settle(window);

        if (page.NameBox.IsVisible || page.SaveButton.IsVisible)
        {
            yield return $"{name}: the Leave tab still shows the details and Save";
        }

        page.Tabs.SelectedIndex = 0;
        Settle(window);
        var bottom = page.SaveButton.TranslatePoint(new Point(page.SaveButton.ActualWidth, page.SaveButton.ActualHeight), scroll);

        if (bottom.Y > scroll.ActualHeight || bottom.X > scroll.ActualWidth)
        {
            yield return $"{name}: the drawer's Save is out of view";
        }

        if (!page.Fields["bankName"].IsVisible || page.Fields["account"].Content is not TextBox { Text: "123456789012" })
        {
            yield return $"{name}: the principal does not see the bank numbers";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-drawer.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        // BUG-680: with the Payslips tab there are five buttons, which were cut off at the right of the drawer.
        if (!page.Tabs.Items.Contains("Payslips"))
        {
            page.Tabs.Items.Add("Payslips");
            Settle(window);
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name} with five tabs: {problem}";
        }

        // Right goes through every button, also on two lines (BUG-678).
        page.Tabs.SelectedIndex = 0;
        Settle(window);
        var press = new Func<UIElement, Key, bool>((target, key) =>
        {
            var arrow = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent };
            target.RaiseEvent(arrow);
            return arrow.Handled;
        });

        for (var i = 0; i < 4; i++)
        {
            if (page.Tabs.ItemContainerGenerator.ContainerFromIndex(page.Tabs.SelectedIndex) is UIElement on && !press(on, Key.Right))
            {
                yield return $"{name}: Right was not used on the tabs";
            }
        }

        if (page.Tabs.SelectedItem?.ToString() != "Payslips")
        {
            yield return $"{name}: four presses of Right reach {page.Tabs.SelectedItem}, not Payslips";
        }

        // BUG-689: a width such as 66.4 divided into a room of 199.2 gives 2.9999, which must still be three on one line.
        var rounding = new SegmentPanel();

        for (var i = 0; i < 3; i++)
        {
            rounding.Children.Add(new Border { Width = 66.4, Height = 40 });
        }

        rounding.Measure(new Size(200, 100));
        rounding.Arrange(new Rect(0, 0, 199.2, 100));

        if (rounding.Children.Cast<FrameworkElement>().Select(one => one.TranslatePoint(default, rounding).Y).Distinct().Count() != 1)
        {
            yield return $"{name}: three buttons of 66.4 in a room of 199.2 are on more than one line";
        }

        // BUG-680: five buttons in a room of 480 or 490 shrink to their text and are not cut; two lines have a gap between them (BUG-682).
        foreach (var room in new[] { 480.0, 490.0, 440.0 })
        {
            var row = new SegmentedChoice { HorizontalAlignment = HorizontalAlignment.Left };

            foreach (var tab in new[] { "Details", "Leave", "Salary", "Advances", "Payslips" })
            {
                row.Items.Add(tab);
            }

            var host = new Border { Width = room, Child = row };
            var small = new Window { Width = 700, Height = 300, Left = -20000, Top = -20000, ShowInTaskbar = false, Content = host };
            small.Show();
            small.UpdateLayout();

            foreach (var problem in GalleryCheck.Cut(host))
            {
                yield return $"{name} in a room of {room}: {problem}";
            }

            var tops = row.Items.Cast<object>().Select(one => ((FrameworkElement)row.ItemContainerGenerator.ContainerFromItem(one)).TranslatePoint(default, host).Y)
                .Distinct().Order().ToList();

            if (row.ActualWidth > room + 0.5 || (tops.Count == 2 && tops[1] - tops[0] < 40 + 4))
            {
                yield return $"{name} in a room of {room}: the row is {row.ActualWidth:0} wide, or its lines touch";
            }

            small.Close();
        }

        window.Close();
    }

    // Nothing typed: every message, and the cursor in the first box.
    private static IEnumerable<string> Empty(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Office(), Role.Principal);
        ShellCheck.Click(page.NewButton!);
        Until(() => page.Side.IsOpen);
        Settle(window);
        ShellCheck.Click(page.SaveButton);
        Until(() => page.Fields["name"].ShownError.Length > 0 || page.Problem.Text.Length > 0);
        Settle(window);

        if (page.Fields["name"].ShownError != StaffRules.NoName || FocusManager.GetFocusedElement(window) != page.NameBox)
        {
            yield return "Saving an empty staff member does not show what is missing and put the cursor in the name";
        }

        window.Close();
    }

    // BUG-245: the staff member and the login are saved together, once, with one number.
    private static IEnumerable<string> WithLogin(ThemeService themes)
    {
        var office = new Office();
        var (window, page, _) = Open(themes, office, Role.Admin);
        ShellCheck.Click(page.NewButton!);
        Until(() => page.Side.IsOpen);
        page.NameBox.Text = "Meena Joshi";
        page.JobBox.Text = "Clerk";
        var logins = page.LoginBox.Items.Cast<object>().Select(item => item.ToString()!).ToList();

        if (logins.Any(login => login.Contains("principal", StringComparison.Ordinal)))
        {
            yield return "An admin is offered the principal's login";
        }

        // The admin sees only the logins the admin may manage (BUG-251). Take the first one that is offered.
        var offered = page.LoginBox.Items.Cast<object>().Skip(1).FirstOrDefault();

        if (offered is null)
        {
            yield return $"An admin is offered no login to link ({string.Join(", ", logins)})";
            window.Close();
            yield break;
        }

        var username = offered.ToString()![(offered.ToString()!.LastIndexOf('(') + 1)..].TrimEnd(')');
        page.LoginBox.SelectedItem = offered;
        ShellCheck.Click(page.SaveButton);
        Until(() => !page.Side.IsOpen);
        Settle(window);

        if (office.Staff.Count != 3 || office.Issued != 1 || office.Users.List().Single(user => user.Username == username).StaffId != 3)
        {
            yield return $"Add with a login saved {office.Staff.Count - 2} staff members, used {office.Issued} numbers and did not link the login";
        }

        window.Close();
    }

    // BUG-249: if the bank numbers cannot be read, the drawer does not open, so a save cannot erase them.
    private static IEnumerable<string> BankReadFails(ThemeService themes)
    {
        var office = new Office();
        var (window, page, _) = Open(themes, office, Role.Principal);
        Until(() => page.StaffTable!.Items.Count > 0);
        office.FailNext = true;
        OpenRow(page, "Sunita Verma", waitForDrawer: false);
        Until(() => page.PageProblem.Text.Length > 0);

        if (page.Side.IsOpen)
        {
            yield return "The drawer opens although the bank numbers could not be read";
        }

        window.Close();
    }

    // BUG-253: Mark as left asks first when something typed is not saved.
    private static IEnumerable<string> LeaveAsks(ThemeService themes)
    {
        var office = new Office();
        var (window, page, _) = Open(themes, office, Role.Principal);
        OpenRow(page, "Sunita Verma");
        page.PhoneBox.Text = "9812345678";
        var asked = 0;
        page.Side.AskToLeave = _ =>
        {
            asked++;
            return false;
        };
        page.Ask = (_, _, _, _) => true;
        ShellCheck.Click(page.LeaveButton);
        Settle(window);
        ShellCheck.Click(page.ConfirmLeaveButton);
        Settle(window);

        if (asked != 1 || !page.Side.IsOpen || office.Staff[0].LeftOn is not null)
        {
            yield return "Mark as left does not ask before throwing away what was typed";
        }

        window.Close();
    }

    // BUG-251: an accountant sees staff, but no logins and no Add staff.
    private static IEnumerable<string> Hidden(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Office(), Role.Accountant);

        if (page.NewButton!.IsEnabled)
        {
            yield return "The accountant can press Add staff";
        }

        OpenRow(page, "Sunita Verma");

        if (page.SaveButton.IsVisible || !page.Fields["bankName"].IsVisible)
        {
            yield return "The accountant does not see the bank numbers read-only";
        }

        window.Close();
    }

    // TASK-073: the Salary tab (UI-37) and the Salary parts (UI-38). The principal changes, the accountant views, the admin sees neither.
    private static IEnumerable<string> SalaryFlow(ThemeService themes)
    {
        var office = new Office();
        var (window, page, _) = Open(themes, office, Role.Principal);
        OpenRow(page, "Sunita Verma");
        page.Tabs.SelectedItem = "Salary";
        Settle(window);
        var tab = page.SalaryTab;

        if (!tab.IsVisible || page.NameBox.IsVisible || page.SaveButton.IsVisible || !tab.SaveButton.IsVisible)
        {
            yield return "The Salary tab does not replace the details and Save, or has no Save salary for the principal";
        }

        if (tab.Boxes.Count != 3 || tab.Boxes.Any(box => box is MoneyBox { Amount: not null } money && money.Amount.Value.Paise != 0)
            || tab.Boxes[2].Text != "0")
        {
            yield return $"A first salary does not start with every box at 0 ({tab.Boxes.Count} boxes)";
        }

        tab.Boxes[0].Text = "20,000";
        tab.Boxes[2].Text = "12.5";
        ShellCheck.Click(tab.SaveButton);
        Until(() => office.SalaryStore.Saved.Count == 1 && Words(page).Any(one => one.Contains("The salary was saved", StringComparison.Ordinal)));
        Settle(window);
        var saved = office.SalaryStore.Saved.Single();

        if (saved.Lines.Single(line => line.PartId == 1).AmountPaise != 2_000_000 || saved.Lines.Single(line => line.PartId == 3).PercentBp != 1250)
        {
            yield return "The salary is not saved with the amounts and the share that were typed";
        }

        if (tab.Table.Items.Count != 1 || page.Side.HasChanges)
        {
            yield return "After saving, the salary is not in the list, or the drawer still says that something is not saved";
        }

        if (Words(page).Any(one => one.Contains("No salary has been set", StringComparison.Ordinal)))
        {
            yield return "\"No salary has been set\" stays after the first salary is saved";
        }

        // BUG-594: typed amounts are not thrown away without a question.
        tab.AskToLeave = _ => false;
        ((MoneyBox)tab.Boxes[0]).Text = "30,000";
        ShellCheck.Click(tab.NewButton);
        Settle(window);

        if (((MoneyBox)tab.Boxes[0]).Amount?.Paise != 3_000_000 || !page.Side.HasChanges)
        {
            yield return "A typed amount is thrown away by New salary without a question, or the drawer does not say that it is not saved";
        }

        tab.AskToLeave = _ => true;
        ShellCheck.Click(tab.NewButton);
        Settle(window);

        if (((MoneyBox)tab.Boxes[0]).Amount?.Paise != 2_000_000 || page.Side.HasChanges)
        {
            yield return "After leaving what was typed, the saved amounts are not back, or the drawer still says that something is not saved";
        }

        // A salary that starts on the same day is replaced only after a question.
        tab.AskToReplace = _ => false;
        ((MoneyBox)tab.Boxes[0]).Text = "25,000";
        ShellCheck.Click(tab.SaveButton);
        Settle(window);

        if (office.SalaryStore.Saved.Single().Lines.Single(line => line.PartId == 1).AmountPaise != 2_000_000)
        {
            yield return "A salary of the same day is replaced although the answer was to keep it";
        }

        tab.AskToReplace = _ => true;
        ((MoneyBox)tab.Boxes[0]).Text = "20,000";

        // BUG-606: after an empty day the keyboard is not on Save salary.
        tab.FromBox.SelectedDate = null;
        ShellCheck.Click(tab.SaveButton);
        Settle(window);

        if (tab.SaveButton.IsKeyboardFocused)
        {
            yield return "After an empty day the keyboard is on Save salary, not in the day box";
        }

        tab.FromBox.SelectedDate = DateTime.Today;

        tab.Boxes[2].Text = "abc";
        ShellCheck.Click(tab.SaveButton);
        Settle(window);

        if (office.SalaryStore.Saved.Count != 1 || !Words(page).Any(one => one.Contains("A share must be from 0 to 100", StringComparison.Ordinal)))
        {
            yield return "A share that is not a number is saved, or the box does not say what is wrong";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"salary tab: {problem}";
        }

        // BUG-693: another person is opened while a salary is being saved. Nothing of that save is shown in their tab, only their own.
        tab.Boxes[0].Text = "21,000";
        tab.Boxes[2].Text = "5";
        tab.FromBox.SelectedDate = DateTime.Today.AddDays(-30);

        using (var gate = new ManualResetEventSlim(false))
        {
            office.SalaryStore.SalaryHold = (1, 2, gate);
            ShellCheck.Click(tab.SaveButton);
            Until(() => office.SalaryStore.Saved.Count == 2);
            var other = tab.ShowAsync(2, true);
            Until(() => other.IsCompleted);
            gate.Set();
            Until(() => tab.SaveButton.IsEnabled);
            Settle(window);
            office.SalaryStore.SalaryHold = null;
        }

        if (tab.Table.Items.Count != 0 || Words(page).Any(one => one.Contains("The salary was saved", StringComparison.Ordinal)))
        {
            yield return "The end of a salary save shows its list or its words in the tab of another person who was opened meanwhile";
        }

        // UI-38: the parts. The principal adds one, and the table shows it.
        page.Tabs.SelectedIndex = 0;
        page.Side.IsOpen = false;
        Settle(window);
        page.PayrollTabs.SelectedIndex = 1;
        var setup = page.SalarySetup!;
        Until(() => setup.Table.Items.Count == 3);

        if (!setup.IsEditable || page.NewButton is not null)
        {
            yield return "Salary parts is not editable for the principal, or Add staff is still the main button";
        }

        setup.NameBox.Text = "Bonus";
        ShellCheck.Click(setup.AddButton);
        Until(() => setup.Table.Items.Count == 4);

        if (office.SalaryStore.Items.All(part => part.Name != "Bonus") || !Words(setup).Any(one => one.Contains("The part was added", StringComparison.Ordinal)))
        {
            yield return "A new salary part is not added, or the page does not say so";
        }

        if (setup.HasUnsavedWork)
        {
            yield return "Salary parts says that something is not saved after a part was added";
        }

        // BUG-594: a part that is typed is not thrown away by choosing another part without a question.
        setup.AskToLeave = _ => false;
        setup.NameBox.Text = "Typed part";
        setup.Table.SelectedIndex = 1;
        Settle(window);

        if (setup.NameBox.Text != "Typed part" || !setup.HasUnsavedWork || !UnsavedWork.In(page))
        {
            yield return "A typed salary part is lost by choosing another part, or leaving the page does not count it as unsaved";
        }

        setup.AskToLeave = _ => true;
        setup.NameBox.Text = string.Empty;

        // BUG-602: the absence rule of a part in saved salaries changes them all, so that is asked first. No keeps the part as it was.
        setup.Table.SelectedIndex = 1;
        Settle(window);
        var asked = 0;
        setup.AskToChangeAll = _ =>
        {
            asked++;
            return false;
        };
        setup.ReducesBox.IsChecked = !setup.ReducesBox.IsChecked;
        var reduced = office.SalaryStore.Items[1].ReducesWithAbsence;
        ShellCheck.Click(setup.SaveButton);
        Until(() => asked == 1 && Words(setup).Any(one => one.Contains("Nothing was changed", StringComparison.Ordinal)));

        if (office.SalaryStore.Items[1].ReducesWithAbsence != reduced)
        {
            yield return "The absence rule of a part in saved salaries is changed after the answer was to keep it";
        }

        setup.AskToChangeAll = _ =>
        {
            asked++;
            return true;
        };
        ShellCheck.Click(setup.SaveButton);
        Until(() => asked == 2 && office.SalaryStore.Items[1].ReducesWithAbsence != reduced);
        Settle(window);

        foreach (var problem in GalleryCheck.Cut(setup))
        {
            yield return $"salary parts: {problem}";
        }

        window.Close();

        var (viewWindow, viewPage, _) = Open(themes, new Office(), Role.Accountant);
        OpenRow(viewPage, "Sunita Verma");
        viewPage.Tabs.SelectedItem = "Salary";
        Settle(viewWindow);

        if (!viewPage.SalaryTab.IsVisible || viewPage.SalaryTab.SaveButton.IsVisible)
        {
            yield return "The accountant does not see the Salary tab read-only";
        }

        viewPage.Side.IsOpen = false;
        viewPage.PayrollTabs.SelectedIndex = 1;
        Until(() => viewPage.SalarySetup!.Table.Items.Count == 3);

        if (viewPage.SalarySetup!.IsEditable)
        {
            yield return "The accountant can change the salary parts";
        }

        viewWindow.Close();

        var (adminWindow, adminPage, _) = Open(themes, new Office(), Role.Admin);
        OpenRow(adminPage, "Sunita Verma");

        if (adminPage.Tabs.Items.Contains("Salary") || adminPage.SalarySetup is not null || adminPage.PayrollTabs.IsVisible)
        {
            yield return "The admin sees the Salary tab or the Salary parts";
        }

        adminWindow.Close();
    }

    // TASK-074: the Advances tab (UI-37). The principal gives and cancels, the accountant gives, the admin does not see it (DEC-136).
    private static IEnumerable<string> AdvanceFlow(ThemeService themes)
    {
        var office = new Office();
        var (window, page, _) = Open(themes, office, Role.Principal);
        OpenRow(page, "Sunita Verma");
        page.Tabs.SelectedItem = "Advances";
        Settle(window);
        var tab = page.AdvancesTab;

        if (!tab.IsVisible || page.NameBox.IsVisible || page.SaveButton.IsVisible || !tab.GiveButton.IsVisible || !tab.FormShown)
        {
            yield return "The Advances tab does not replace the details and Save, or has no Give advance for the principal";
        }

        tab.AmountBox.Text = "5,000";
        tab.MonthlyBox.Text = "6,000";
        ShellCheck.Click(tab.GiveButton);
        Settle(window);

        if (office.SalaryStore.Advances.Count != 0 || !Words(page).Any(one => one.Contains("cannot be more than the advance", StringComparison.Ordinal)))
        {
            yield return "An advance with a monthly recovery above the amount is saved, or the box does not say what is wrong";
        }

        tab.MonthlyBox.Text = "1,000";
        ShellCheck.Click(tab.GiveButton);
        // The words come before the list is read again and the form is turned on: wait for both, then look.
        Until(() => office.SalaryStore.Advances.Count == 1 && Words(page).Any(one => one.Contains("The advance was saved", StringComparison.Ordinal))
            && tab.Table.Items.Count == 1 && tab.AmountBox.IsEnabled);
        Settle(window);

        if (tab.Table.Items.Count != 1 || !tab.Owed.Text.Contains("5,000", StringComparison.Ordinal) || page.Side.HasChanges)
        {
            yield return "After giving an advance, it is not in the list with what is owed, or the drawer says that something is not saved";
        }

        // BUG-585: the form is on again after it saves, and the keyboard is in the first box, not on the button.
        if (!tab.AmountBox.IsEnabled || !tab.GiveButton.IsEnabled || tab.GiveButton.IsKeyboardFocused)
        {
            yield return "After giving an advance the form is still off, or the keyboard is on Give advance";
        }

        tab.Table.SelectedIndex = 0;
        tab.AskToCancel = () => true;
        ShellCheck.Click(tab.CancelButton);
        Settle(window);

        if (office.SalaryStore.Advances.Single().Cancelled || !Words(page).Any(one => one.Contains("Enter the reason", StringComparison.Ordinal)))
        {
            yield return "An advance is cancelled without a reason, or the box does not ask for one";
        }

        tab.ReasonBox.Text = "Given twice";
        ShellCheck.Click(tab.CancelButton);
        Until(() => office.SalaryStore.Advances.Single().Cancelled && Words(page).Any(one => one.Contains("The advance was cancelled", StringComparison.Ordinal))
            && tab.AmountBox.IsEnabled);

        // After the cancelling the keyboard is on the list, not on a button that is off.
        Settle(window);

        if (tab.CancelButton.IsKeyboardFocused || !tab.Table.IsKeyboardFocusWithin)
        {
            yield return "After cancelling an advance the keyboard is not on the list";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"advances tab: {problem}";
        }

        window.Close();

        // BUG-583: a slow answer for the person before does not fill the page of the person now shown.
        var slow = new Office();
        slow.SalaryStore.Advances.Add(new StaffAdvance(1, 1, new DateOnly(2026, 4, 1), 500_000, 100_000, PaymentMode.Cash, null, false, null, 0));
        var (slowWindow, slowPage, _) = Open(themes, slow, Role.Principal);
        OpenRow(slowPage, "Sunita Verma");
        slowPage.Tabs.SelectedItem = "Advances";
        Settle(slowWindow);

        using (var gate = new ManualResetEventSlim(false))
        {
            slow.SalaryStore.Hold = (1, gate);
            var late = slowPage.AdvancesTab.ShowAsync(1);
            var current = slowPage.AdvancesTab.ShowAsync(2);
            Until(() => current.IsCompleted);
            gate.Set();
            Until(() => late.IsCompleted);
            Settle(slowWindow);
            slow.SalaryStore.Hold = null;
        }

        if (slowPage.AdvancesTab.Table.Items.Count != 0 || slowPage.AdvancesTab.Owed.Text.Contains("5,000", StringComparison.Ordinal))
        {
            yield return "A slow answer for the person before fills the Advances tab of the person now shown";
        }

        slowWindow.Close();

        var (viewWindow, viewPage, _) = Open(themes, new Office(), Role.Accountant);
        OpenRow(viewPage, "Sunita Verma");
        viewPage.Tabs.SelectedItem = "Advances";
        Settle(viewWindow);

        if (!viewPage.AdvancesTab.IsVisible || !viewPage.AdvancesTab.FormShown || !viewPage.AdvancesTab.GiveButton.IsVisible || viewPage.AdvancesTab.CancelButton.IsVisible)
        {
            yield return "The accountant does not see the Advances tab with Give advance and without Cancel advance";
        }

        viewWindow.Close();

        var (adminWindow, adminPage, _) = Open(themes, new Office(), Role.Admin);
        OpenRow(adminPage, "Sunita Verma");

        if (adminPage.Tabs.Items.Contains("Advances"))
        {
            yield return "The admin sees the Advances tab";
        }

        adminWindow.Close();
    }

    // Issue 253 (DEC-155): the list and the Salary parts at half a screen and in the smallest window.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var office = new Office();
            office.AddLongOne();
            var user = new CurrentUser(2, "Test user", Role.Principal);
            var staff = new StaffPage(office, office, user);

            // The program always puts the staff page inside "Staff & Payroll", and the window asks that outer page (BUG-792).
            var outer = new StaffPayrollPage(staff, null);
            var window = ShellCheck.Open(themes, Role.Principal, width, height, false, at => at == PageId.Staff ? outer : null);
            window.AskToLeave = () => true;
            window.Go(PageId.Staff);
            Until(() => staff.List.State is ListState.Error
                || (staff.List.State is ListState.Rows or ListState.Empty && staff.StaffTable!.Items.Count == office.Staff.Count));
            Settle(window);

            for (var at = 0; at < staff.PayrollTabs.Items.Count; at++)
            {
                staff.PayrollTabs.SelectedIndex = at;
                Settle(window);

                foreach (var problem in HalfWidthProbe.Problems(window, outer, $"Staff, {staff.PayrollTabs.Items[at]}, at {width} wide"))
                {
                    yield return problem;
                }

                foreach (var problem in BrokenWords(outer, $"Staff, {staff.PayrollTabs.Items[at]}, at {width} wide"))
                {
                    yield return problem;
                }

                // The phone column is the contact column and stays in the smallest windows (BUG-798).
                if (staff.StaffTable is { IsVisible: true } list
                    && !list.Columns.Any(column => Equals(column.Header, "Phone") && column.Visibility == Visibility.Visible))
                {
                    yield return $"Staff, {staff.PayrollTabs.Items[at]}, at {width} wide: the Phone column is not shown";
                }
            }

            // The drawer of one person fits as well, and the page does not jump to 992 wide while it is open.
            OpenRow(staff, "Venkatanarasimha Rajashekharan Iyer");

            for (var at = 0; at < staff.Tabs.Items.Count; at++)
            {
                staff.Tabs.SelectedIndex = at;
                Settle(window);

                foreach (var problem in HalfWidthProbe.Problems(window, outer, $"Staff, a person opened, {staff.Tabs.Items[at]}, at {width} wide"))
                {
                    yield return problem;
                }
            }

            window.Close();
        }
    }

    // A word with no space in it (a phone number, "Deduction") that stands on two lines is broken in the middle: the column is too narrow for it.
    internal static IEnumerable<string> BrokenWords(FrameworkElement page, string where)
    {
        foreach (var text in GalleryCheck.Elements(page).OfType<TextBlock>()
            .Where(one => one.IsVisible && one.ActualWidth > 0 && one.TextWrapping != TextWrapping.NoWrap && one.Text.Length > 0 && !one.Text.Any(char.IsWhiteSpace))
            .Take(400))
        {
            var shown = text.ActualWidth;
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // The desired size holds the margin around the word; the word itself is what is measured.
            var needed = text.DesiredSize.Width - text.Margin.Left - text.Margin.Right;

            if (needed > shown + 0.5)
            {
                yield return $"{where}: the word \"{text.Text}\" is broken over two lines ({needed:0} needed, {shown:0} shown)";
            }
        }
    }

    private static (ShellWindow Window, StaffPage Page, Office Office) Open(
        ThemeService themes, Office office, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var user = new CurrentUser(role == Role.Principal ? 2 : role == Role.Admin ? 3 : 4, "Test user", role);
        var page = new StaffPage(office, office, user);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Staff ? page : null);
        window.AskToLeave = () => true;
        window.Go(PageId.Staff);
        // The list has all the staff, or says why not. The state alone can be Rows before the first read.
        Until(() => page.List.State is ListState.Error
            || (page.List.State is ListState.Rows or ListState.Empty && page.StaffTable!.Items.Count == office.Staff.Count));
        Settle(window);
        return (window, page, office);
    }

    private static void OpenRow(StaffPage page, string name, bool waitForDrawer = true)
    {
        var table = page.StaffTable!;
        Until(() => table.Items.Cast<StaffLine>().Any(row => row.Name == name));
        var line = table.Items.Cast<StaffLine>().Single(row => row.Name == name);
        table.SelectedItem = line;
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromItem(line);
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });

        if (waitForDrawer)
        {
            Until(() => page.Side.IsOpen);
        }
        else
        {
            Thread.Sleep(200);
        }

        Settle(Window.GetWindow(page)!);
    }

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Until(
        Func<bool> done, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string what = "",
        [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) =>
        SettingsCheck.Until(done, what, file, line);

    private static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    /// <summary>The salary parts and salaries in memory (TASK-073).</summary>
    internal sealed class SalaryStore : SchoolManager.Application.Payroll.ISalaries
    {
        public List<SalaryPart> Items { get; } =
        [
            new(1, "Basic", SalaryKind.Earning, false, true, true, true, 1),
            new(2, "HRA", SalaryKind.Earning, false, true, false, true, 1),
            new(3, "PF", SalaryKind.Deduction, true, false, false, true, 1),
        ];

        public List<StaffSalary> Saved { get; } = [];

        public IReadOnlyList<SalaryPart> Parts() => [.. Items];

        public SalaryPart? Part(long id) => Items.FirstOrDefault(part => part.Id == id);

        public long AddPart(SalaryPartInput part, long by, DateTimeOffset at)
        {
            var id = Items.Max(one => one.Id) + 1;
            Items.Add(new(id, part.Name, part.Kind, part.PercentOfBasic, part.ReducesWithAbsence, part.IsBasic, true, 1));

            return id;
        }

        public void ChangePart(long id, SalaryPartInput part, long by, DateTimeOffset at)
        {
            var index = Items.FindIndex(one => one.Id == id);
            Items[index] = Items[index] with
            {
                Name = part.Name, Kind = part.Kind, PercentOfBasic = part.PercentOfBasic, ReducesWithAbsence = part.ReducesWithAbsence,
                Version = Items[index].Version + 1,
            };
        }

        public void SetPartActive(long id, bool active, long by, DateTimeOffset at)
        {
            var index = Items.FindIndex(one => one.Id == id);
            Items[index] = Items[index] with { Active = active, Version = Items[index].Version + 1 };
        }

        public bool PartUsed(long id) => Saved.Any(one => one.Lines.Any(line => line.PartId == id));

        /// <summary>Makes the read of one person's salaries wait for the gate once this many are saved, to see a slow second read (BUG-693).</summary>
        public (long StaffId, int AfterCount, ManualResetEventSlim Gate)? SalaryHold { get; set; }

        public IReadOnlyList<StaffSalary> SalariesOf(long staffId)
        {
            if (SalaryHold is { } hold && hold.StaffId == staffId && Saved.Count >= hold.AfterCount)
            {
                hold.Gate.Wait(TimeSpan.FromSeconds(30));
            }

            return [.. Saved.Where(one => one.StaffId == staffId).OrderByDescending(one => one.From)];
        }

        public long? SalaryOn(long staffId, DateOnly from) => Saved.FirstOrDefault(one => one.StaffId == staffId && one.From == from)?.Id;

        public List<StaffAdvance> Advances { get; } = [];

        /// <summary>Makes the read of one person's advances wait until the gate is opened, to see a slow answer (BUG-583).</summary>
        public (long StaffId, ManualResetEventSlim Gate)? Hold { get; set; }

        public IReadOnlyList<StaffAdvance> AdvancesOf(long staffId)
        {
            if (Hold is { } hold && hold.StaffId == staffId)
            {
                hold.Gate.Wait(TimeSpan.FromSeconds(30));
            }

            return [.. Advances.Where(one => one.StaffId == staffId).OrderByDescending(one => one.Date)];
        }

        public StaffAdvance? Advance(long id) => Advances.FirstOrDefault(one => one.Id == id);

        public long AddAdvance(NewAdvance advance, long by, DateTimeOffset at)
        {
            var id = Advances.Count == 0 ? 1 : Advances.Max(one => one.Id) + 1;
            Advances.Add(new StaffAdvance(
                id, advance.StaffId, advance.Date, advance.AmountPaise, advance.MonthlyRecoveryPaise, advance.Mode, advance.Note, false, null, 0));

            return id;
        }

        public void CancelAdvance(long id, string reason, long by, DateTimeOffset at)
        {
            var index = Advances.FindIndex(one => one.Id == id);
            Advances[index] = Advances[index] with { Cancelled = true, CancelReason = reason };
        }

        public bool CashClosedFrom(DateOnly day) => false;

        public bool ClockWrong(DateTimeOffset now) => false;

        public long Save(long staffId, DateOnly from, IReadOnlyList<SalaryLine> lines, long by, DateTimeOffset at)
        {
            var id = SalaryOn(staffId, from) ?? (Saved.Count == 0 ? 1 : Saved.Max(one => one.Id) + 1);
            Saved.RemoveAll(one => one.Id == id);
            Saved.Add(new StaffSalary(id, staffId, from, lines, 1));

            return id;
        }
    }

    /// <summary>The staff and their logins in memory, with a real transaction in miniature: nothing stays unless it is committed.</summary>
    internal sealed class Office : IUnitOfWorkFactory, IUnitOfWork, IStaff, IHistory, IClock, INumberSeries
    {
        public SalaryStore SalaryStore { get; } = new();

        public SchoolManager.Application.Payroll.ISalaries Salaries => SalaryStore;

        private readonly UsersCheck.People _people = new();

    public UsersCheck.People People => _people;
        private List<StaffRow> _staff =
        [
            new(1, "S0001", new StaffDetails("Sunita Verma", null, "Teacher", "9876543210", "Main road", new DateOnly(1990, 4, 2), new DateOnly(2020, 4, 1)),
                null, 1, null, null, null, false),
            new(2, "S0002", new StaffDetails("Rakesh Kumar", null, "Driver", null, null, null, new DateOnly(2018, 6, 1)),
                new DateOnly(2026, 11, 30), 1, null, null, null, false),
        ];

        private bool _committed;

        public IReadOnlyList<StaffRow> Staff => _staff;

        /// <summary>A person with a long name and a long job, for the half-width check (names wrap, they are never cut with dots).</summary>
        public void AddLongOne() => _staff.Add(new StaffRow(3, "S0003",
            new StaffDetails("Venkatanarasimha Rajashekharan Iyer", null, "Physical education teacher", "9812345678", null, null, new DateOnly(2019, 7, 1)),
            null, 1, null, null, null, false));

        public bool Busy { get; private set; }

        public bool FailNext { get; set; }

        public INumberSeries Numbers => this;

        public int Issued { get; private set; }

        public IHistory History => this;

        public ISettings Settings { get; } = new MachinesCheck.LeaveSettings();

        public IUsers Users => _people;

        IStaff IUnitOfWork.Staff => this;

        SchoolManager.Application.Attendance.IAttendanceSetup IUnitOfWork.Attendance => new EmptyStaffSetup();

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work)
        {
            if (FailNext)
            {
                FailNext = false;
                return Result.Failure<T>(new AppError(AppErrorKind.Outside, "The data is busy. Please try again."));
            }

            var before = (_staff, Issued);
            _staff = [.. _staff];
            _committed = false;
            Busy = true;

            try
            {
                var result = work(this);

                if (!_committed)
                {
                    (_staff, Issued) = before;
                }

                return result;
            }
            finally
            {
                Busy = false;
            }
        }

        public void Commit() => _committed = true;

        public void Dispose()
        {
        }

        public IssuedNumber Next(string series, string scope)
        {
            Issued++;
            return new IssuedNumber(_staff.Count + 1, 4);
        }

        public void StartAfter(string series, string scope, long number)
        {
        }

        public long Add(CurrentUser user, HistoryEntry entry) => 1;

        public IReadOnlyList<StaffRow> List() => _staff.ToList();

        public StaffRow? Get(long id) => _staff.FirstOrDefault(row => row.Id == id);

        public StaffBank Bank(long id) => new("State Bank", "123456789012", "SBIN0001234", "ABCDE1234F", null, null);

        public long Add(string staffNo, StaffDetails details, StaffBank bank, long by, DateTimeOffset at)
        {
            _staff.Add(new StaffRow(_staff.Count + 1, staffNo, details, null, 1, null, null, null, false));
            return _staff.Count;
        }

        public void Change(long id, StaffDetails details, StaffBank? bank, long by, DateTimeOffset at) =>
            Put(id, row => row with { Details = details });

        public void SetLeft(long id, DateOnly leftOn, long by, DateTimeOffset at) => Put(id, row => row with { LeftOn = leftOn });

        public void Rejoin(long id, DateOnly joinedOn, long by, DateTimeOffset at) =>
            Put(id, row => row with { LeftOn = null, Details = row.Details with { JoinedOn = joinedOn } });

        public IReadOnlyList<LoginChoice> Logins() => _people.List()
            .Select(user => new LoginChoice(user.Id, user.Username, user.DisplayName, user.Role, user.StaffId)).ToList();

        private void Put(long id, Func<StaffRow, StaffRow> change)
        {
            var at = _staff.FindIndex(row => row.Id == id);
            _staff[at] = change(_staff[at]) with { Version = _staff[at].Version + 1 };
        }
    }
}
