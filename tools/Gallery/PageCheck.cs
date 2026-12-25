using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-015: the list and report patterns, the drawer and the two pop-ups.</summary>
internal static class PageCheck
{
    private const long MemoryTargetMegabytes = 350;

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            themes.Apply(theme);
            problems.AddRange(ListStates(folder, theme));
            problems.AddRange(DrawerAndTable(folder, theme));
            problems.AddRange(HeadingKeys(folder, theme));
            problems.AddRange(Report(folder, theme));
            problems.AddRange(PopUps(folder, theme));
        }

        themes.Apply(AppTheme.Light);
        problems.AddRange(RowButtons());
        problems.AddRange(ManyRows());
        return problems;
    }

    // TEST-045: every state says the words of UI_GUIDE.md section 7.
    private static IEnumerable<string> ListStates(string folder, AppTheme theme)
    {
        var page = Page(Samples.Rows(120));
        page.CanExport = true;
        page.EmptyText = "No students yet";
        page.LoadingText = "Loading students...";
        var add = new StackPanel { Orientation = Orientation.Horizontal };
        add.Children.Add(Button("Add student", "MainButton"));
        add.Children.Add(Button("Import from Excel", "SecondButton"));
        page.EmptyActions = add;
        var window = Host(page);

        var states = new (ListState State, string[] Words)[]
        {
            (ListState.Rows, ["Excel", "Print", "Previous", "1 to 50 of 120", "Next", "Total"]),
            (ListState.Empty, ["No students yet", "Add student", "Import from Excel"]),
            (ListState.NoMatch, ["Nothing matches these filters", "Clear filters"]),
            (ListState.Error, ["The list could not be loaded. Your data is safe. Try again.", "Try again"]),
            (ListState.Loading, ["Loading students..."]),
        };

        foreach (var (state, words) in states)
        {
            page.State = state;
            window.UpdateLayout();

            if (state == ListState.Loading)
            {
                if (Words(page).Contains("Loading students..."))
                {
                    yield return "The loading line shows before 0.3 seconds";
                }

                Pump(TimeSpan.FromMilliseconds(600));
            }

            var shown = Words(page);

            foreach (var word in words.Where(w => !shown.Contains(w)))
            {
                yield return $"{theme} {state}: \"{word}\" is not shown";
            }

            if (state != ListState.Rows && (shown.Contains("Excel") || shown.Contains("Next")))
            {
                yield return $"{theme} {state}: the pager or the export buttons still show";
            }

            if (state != ListState.Rows && shown.Contains("Name"))
            {
                yield return $"{theme} {state}: the table still shows";
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"pages-{theme}-list-{state}.png"));

            foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
            {
                yield return $"{theme} {state}: {problem}";
            }
        }

        window.Close();
    }

    private static IEnumerable<string> DrawerAndTable(string folder, AppTheme theme)
    {
        var rows = Samples.Rows(120);
        var page = Page(rows);
        var table = (ListTable)page.Table!;
        var name = new TextBox { Text = "Asha Verma" };
        name.SetResourceReference(FrameworkElement.StyleProperty, "InputBox");
        var drawer = new Drawer
        {
            Title = "Asha Verma",
            Content = new FieldLabel { Label = "Student name", Content = name },
            Buttons = Button("Save", "MainButton"),
        };
        var root = new Grid();
        root.Children.Add(page);
        root.Children.Add(drawer);
        var window = Host(root);

        // The heading sorts the whole list: the highest fee of all 120 comes first.
        var heading = GalleryCheck.Elements(table).OfType<DataGridColumnHeader>().Single(h => Equals(h.Content, "Fee"));
        // A heading offers no automation "invoke", so the click itself is called.
        var click = typeof(DataGridColumnHeader).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        click.Invoke(heading, null);
        click.Invoke(heading, null);
        Pump(TimeSpan.FromMilliseconds(100));

        if (((SampleRow)rows.Rows[0]).Number != 120 || ((SampleRow)table.Items[0]!).Number != 120)
        {
            yield return "Sorting by the Fee heading did not sort the whole list";
        }

        if (!Words(table).Contains(IndianFormat.Rupees(rows.Totals["Fee"])))
        {
            yield return "The total row does not show the total of all pages";
        }

        // BUG-053: other rows on show do not take the sort arrow away.
        rows.Page = 2;

        if (table.Columns[2].SortDirection != ListSortDirection.Descending)
        {
            yield return "The sort arrow is lost on page 2";
        }

        rows.Page = 1;

        object? opened = null;
        table.RowOpened += (_, row) =>
        {
            opened = row;
            drawer.IsOpen = true;
        };
        table.SelectedIndex = 0;
        table.UpdateLayout();
        var first = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(0);
        first.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Press(first, Key.Enter, preview: true);
        Pump(TimeSpan.FromMilliseconds(100));

        if (opened is null)
        {
            yield return "Enter does not open a row";
        }

        if (Math.Abs(drawer.ActualWidth - 430) > 0.5)
        {
            yield return $"The drawer is {drawer.ActualWidth:0} wide";
        }

        if (!name.IsKeyboardFocused)
        {
            yield return $"{theme}: the drawer does not take the cursor to its first box but to {Keyboard.FocusedElement}";
        }

        // The chosen row keeps the theme's colour for chosen things, also while the drawer has the cursor.
        var text = GalleryCheck.Elements(first).OfType<TextBlock>().First();

        if (text.Foreground != System.Windows.Application.Current.FindResource("OnSelected"))
        {
            yield return $"{theme}: the chosen row's text is not in OnSelected";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"pages-{theme}-drawer.png"));

        foreach (var problem in GalleryCheck.Cut(drawer))
        {
            yield return $"{theme} drawer: {problem}";
        }

        var asked = 0;
        var leave = false;
        drawer.AskToLeave = _ =>
        {
            asked++;
            return leave;
        };
        drawer.HasChanges = true;

        if (!UnsavedWork.In(window))
        {
            yield return "Unsaved work in the drawer is not noticed";
        }

        Press(name, Key.Escape);

        if (asked != 1 || !drawer.IsOpen)
        {
            yield return "Esc on a changed drawer did not ask and keep it open";
        }

        leave = true;
        Press(name, Key.Escape);

        if (asked != 2 || drawer.IsOpen || UnsavedWork.In(window))
        {
            yield return "Leave did not close the drawer";
        }

        drawer.IsOpen = true;
        Press(name, Key.Escape);

        if (asked != 2 || drawer.IsOpen)
        {
            yield return "Esc did not close an unchanged drawer at once";
        }

        first = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(0);
        first.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Press((UIElement)Keyboard.FocusedElement, Key.Tab, preview: true);

        if (table.IsKeyboardFocusWithin || Keyboard.FocusedElement is not ButtonBase)
        {
            yield return $"Tab from the table went to {Keyboard.FocusedElement?.GetType().Name}";
        }

        // BUG-063: a drawer taken off the screen no longer takes Esc.
        drawer.IsOpen = true;
        drawer.HasChanges = true;
        Pump(TimeSpan.FromMilliseconds(100));
        root.Children.Remove(drawer);
        Pump(TimeSpan.FromMilliseconds(100));
        var before = asked;
        Press(window, Key.Escape);

        if (asked != before)
        {
            yield return "A drawer that is off the screen still takes Esc";
        }

        window.Close();
    }

    // TEST-220: the headings are one Tab stop before the rows, and sort from the keyboard (DEC-38).
    private static IEnumerable<string> HeadingKeys(string folder, AppTheme theme)
    {
        var rows = Samples.Rows(120);
        var table = Table(rows);
        table.Height = 300;
        var before = Button("Before", "SecondButton");
        var after = Button("After", "SecondButton");
        var root = new StackPanel();
        root.Children.Add(before);
        root.Children.Add(table);
        root.Children.Add(after);
        var window = Host(root);
        var next = new TraversalRequest(FocusNavigationDirection.Next);
        var previous = new TraversalRequest(FocusNavigationDirection.Previous);

        before.Focus();
        before.MoveFocus(next);

        if (Heading() != "Name")
        {
            yield return $"{theme}: Tab into the table went to {Focused()}, not to the first heading";
            window.Close();
            yield break;
        }

        Key_(Key.Right);

        if (Heading() != "Class")
        {
            yield return $"{theme}: Right from the first heading went to {Focused()}";
        }

        Key_(Key.Enter);

        if (table.Columns[1].SortDirection != ListSortDirection.Ascending || !((SampleRow)table.Items[0]!).Class.StartsWith("1 ", StringComparison.Ordinal))
        {
            yield return $"{theme}: Enter on a heading did not sort upwards";
        }

        Key_(Key.Space);

        if (table.Columns[1].SortDirection != ListSortDirection.Descending || Heading() != "Class")
        {
            yield return $"{theme}: Space on a heading did not sort the other way and keep the cursor";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"pages-{theme}-heading.png"));
        window.UpdateLayout();
        yield return "TOTALS " + string.Join(", ", GalleryCheck.Elements(table).OfType<TextBlock>()
            .Where(t => t.FontWeight == FontWeights.SemiBold && t.Parent is StackPanel)
            .Select(t => $"'{t.Text}' w={t.Width:0} actual={t.ActualWidth:0}")) + " columns " + string.Join("/", table.Columns.Select(c => c.ActualWidth.ToString("0")));
        Key_(Key.Left);
        Key_(Key.Left);

        if (Heading() != "Name")
        {
            yield return $"{theme}: Left stops at {Focused()}";
        }

        Key_(Key.Right);
        Key_(Key.Tab);

        if (Keyboard.FocusedElement is not DataGridCell)
        {
            yield return $"{theme}: Tab from a heading went to {Focused()}, not to the rows";
        }

        ((UIElement)Keyboard.FocusedElement!).MoveFocus(previous);

        if (Heading() is null)
        {
            yield return $"{theme}: Shift+Tab from the rows went to {Focused()}, not to the headings";
        }

        Key_(Key.Tab);
        Key_(Key.Tab);

        if (!after.IsKeyboardFocused)
        {
            yield return $"{theme}: Tab from the rows went to {Focused()}, not past the table";
        }

        after.MoveFocus(previous);

        if (Keyboard.FocusedElement is not DataGridCell)
        {
            yield return $"{theme}: Shift+Tab into the table went to {Focused()}, not to the rows";
        }

        before.Focus();
        before.MoveFocus(next);

        if (Heading() is null)
        {
            yield return $"{theme}: the second Tab into the table went to {Focused()}, not to the headings";
        }

        window.Close();

        string? Heading() => (Keyboard.FocusedElement as DataGridColumnHeader)?.Content as string;
        static string Focused() => Keyboard.FocusedElement is DataGridColumnHeader h
            ? $"heading '{h.Content}' column {h.Column?.Header ?? "none"} hit {h.IsHitTestVisible} sort {h.CanUserSort} name '{h.Name}'"
            : Keyboard.FocusedElement?.ToString() ?? "nothing";
        static void Key_(Key key) => Press((UIElement)Keyboard.FocusedElement!, key, preview: true);
    }

    // BUG-055: a button inside a row is reached with Tab, and Enter presses it and does not open the row.
    private static IEnumerable<string> RowButtons()
    {
        var page = Page(Samples.Rows(120)); // More than one page, so there is a button to Tab to.
        var table = (ListTable)page.Table!;
        var factory = new FrameworkElementFactory(typeof(Button));
        factory.SetValue(ContentControl.ContentProperty, "Collect");
        factory.SetValue(FrameworkElement.HeightProperty, 32.0);
        factory.SetResourceReference(FrameworkElement.StyleProperty, "SecondButton");
        table.Columns.Add(new DataGridTemplateColumn
        {
            CellTemplate = new DataTemplate { VisualTree = factory },
            Width = new DataGridLength(1, DataGridLengthUnitType.Star),
        });
        var window = Host(page);
        var opened = 0;
        var pressed = 0;
        table.RowOpened += (_, _) => opened++;
        table.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is Button { Content: "Collect" })
            {
                pressed++;
            }
        }));

        table.SelectedIndex = 0;
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromIndex(0);
        row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Press((UIElement)Keyboard.FocusedElement, Key.Tab, preview: true);

        if (Keyboard.FocusedElement is not Button { Content: "Collect" } button)
        {
            yield return $"Tab from a row did not reach its button but {Keyboard.FocusedElement?.GetType().Name}";
        }
        else
        {
            Press(button, Key.Enter, preview: true);
            Press(button, Key.Enter);

            if (pressed != 1 || opened != 0)
            {
                yield return $"Enter on a row's button pressed it {pressed} times and opened the row {opened} times";
            }

            Press(button, Key.Tab, preview: true);

            if (table.IsKeyboardFocusWithin)
            {
                yield return "Tab from a row's last button stays inside the table";
            }
        }

        window.Close();
    }

    private static IEnumerable<string> Report(string folder, AppTheme theme)
    {
        var choices = new FieldLabel { Label = "Month", Content = new DatePicker { SelectedDate = Sample.Date } };
        ((DatePicker)choices.Content).SetResourceReference(FrameworkElement.StyleProperty, "DateBox");
        var preview = new TextBlock { Text = "Sunrise Public School", Margin = new Thickness(24), FontSize = 16 };
        var page = new ReportPage { Choices = choices, Preview = preview, CanExport = true };
        var window = Host(page);
        var shown = Words(page);

        foreach (var word in new[] { "Month", "Sunrise Public School", "Print", "PDF", "Excel" }.Where(w => !shown.Contains(w)))
        {
            yield return $"{theme} report: \"{word}\" is not shown";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"pages-{theme}-report.png"));

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
        {
            yield return $"{theme} report: {problem}";
        }

        window.Close();
    }

    private static IEnumerable<string> PopUps(string folder, AppTheme theme)
    {
        var confirm = new ConfirmBox("Leave without saving?", string.Empty, "Leave", "Keep editing");
        var approval = new ApprovalBox(new PrincipalApproval(new Passwords()));

        foreach (var (box, name) in new (Window, string)[] { (confirm, "confirm"), (approval, "approval") })
        {
            box.WindowStartupLocation = WindowStartupLocation.Manual;
            box.Left = -20000;
            box.Top = -20000;
            box.Show();
            box.UpdateLayout();
        }

        // BUG-059: Enter in Reason leads to Approve, and the first empty box gets the cursor.
        var reason = (TextBox)approval.FindName("Reason");
        var approve = (Button)approval.FindName("Approve");
        reason.Focus();
        Press(reason, Key.Enter, preview: true);

        if (!approve.IsKeyboardFocused)
        {
            yield return $"Enter in Reason moved to {Keyboard.FocusedElement}, not to Approve";
        }

        var log = new List<string>();
        var clock = Stopwatch.StartNew();
        void Note(string what) => log.Add($"{clock.ElapsedMilliseconds}:{what}");
        approval.Activated += (_, _) => Note("activated");
        approval.Deactivated += (_, _) => Note("deactivated");
        confirm.Activated += (_, _) => Note("confirm activated");
        approval.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
            Note($"focus {(e.OldFocus as FrameworkElement)?.Name} -> {(e.NewFocus as FrameworkElement)?.Name}")), true);
        approval.AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
            Note($"lost {(e.OldFocus as FrameworkElement)?.Name} -> {e.NewFocus?.GetType().Name ?? "null"}")), true);

        for (var again = 0; again < 40; again++)
        {
            reason.Focus();
            Press(reason, Key.Enter, preview: true);
        foreach (var (username, password, box) in new[] { ("", "secret-123", "Username"), ("principal", "", "Password") })
        {
            Type(approval, username);
            ((PasswordBox)approval.FindName("Password")).Password = password;
            reason.Text = string.Empty;
            Note($"case {box}, active {approval.IsActive}, focus {(Keyboard.FocusedElement as FrameworkElement)?.Name}");
            Wait(approval.TryApproveAsync());
            Note("done");

            if (!((UIElement)approval.FindName(box)).IsKeyboardFocused)
            {
                var was = $"{Keyboard.FocusedElement}, active {approval.IsActive}, confirm active {confirm.IsActive}";
                var took = ((UIElement)approval.FindName(box)).Focus();
                yield return $"With {box} empty the cursor went to {was}; a second Focus gave {took} and {Keyboard.FocusedElement}. LOG {again} {string.Join(" | ", log.TakeLast(30))}";
            }
        }

        }

        // BUG-061: a password check that fails does not leave Approve off.
        var broken = new ApprovalBox(new PrincipalApproval(new BrokenPasswords()))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
        };
        broken.Show();
        Type(broken, "principal");
        var failing = broken.TryApproveAsync();
        Wait(failing);

        if (!failing.IsFaulted || failing.Exception is null || !((Button)broken.FindName("Approve")).IsEnabled)
        {
            yield return "A failed password check left Approve off, or hid the error";
        }

        broken.Close();

        foreach (var (user, accepted) in new[] { ("clerk", false), ("admin", false), ("principal", true) })
        {
            Type(approval, user);
            var check = approval.TryApproveAsync();
            Wait(check);

            if (check.Result != accepted)
            {
                yield return $"The approval box gave {check.Result} to the {user}";
            }

            if (user == "admin")
            {
                approval.UpdateLayout();
                GalleryCheck.Save(approval, 1, Path.Combine(folder, $"pages-{theme}-approval.png"));
            }
        }

        if (approval.Approval?.By.Role != Role.Principal)
        {
            yield return "The approval box does not say who approved";
        }

        GalleryCheck.Save(confirm, 1, Path.Combine(folder, $"pages-{theme}-confirm.png"));

        foreach (var box in new Window[] { confirm, approval })
        {
            foreach (var problem in GalleryCheck.Cut((FrameworkElement)box.Content))
            {
                yield return $"{theme} pop-up: {problem}";
            }

            box.Close();
        }
    }

    // The acceptance line of TASK-015: 5,000 rows scroll smoothly, within the memory target.
    private static IEnumerable<string> ManyRows()
    {
        var page = Page(Samples.Rows(5000, pageSize: 5000));
        var table = (ListTable)page.Table!;
        var window = Host(page);

        var time = Stopwatch.StartNew();
        const int Steps = 100;

        for (var step = 1; step <= Steps; step++)
        {
            table.ScrollIntoView(table.Items[(step * 5000 / Steps) - 1]);
            table.UpdateLayout();
        }

        time.Stop();
        var drawn = GalleryCheck.Elements(table).OfType<DataGridRow>().Count();

        if (drawn > 100)
        {
            yield return $"{drawn} rows are drawn, so rows out of view are not left out";
        }

        // A generous limit: one screenful must not take long, even on a busy test machine.
        if (time.ElapsedMilliseconds / Steps > 100)
        {
            yield return $"Each scroll step took {time.ElapsedMilliseconds / Steps} ms";
        }

        using var me = Process.GetCurrentProcess();
        var megabytes = me.WorkingSet64 / (1024 * 1024);

        if (megabytes > MemoryTargetMegabytes)
        {
            yield return $"Memory in use with 5,000 rows is {megabytes} MB";
        }

        window.Close();
    }

    private static ListPage Page(PagedRows<SampleRow> rows) => new() { Table = Table(rows), Source = rows };

    private static ListTable Table(PagedRows<SampleRow> rows)
    {
        var table = new ListTable { Source = rows };
        table.Columns.Add(Column("Name", nameof(SampleRow.Name), "CellText", "ColumnHeading", 2));
        table.Columns.Add(Column("Class", nameof(SampleRow.Class), "CellText", "ColumnHeading", 1));
        table.Columns.Add(Column("Fee", nameof(SampleRow.FeeText), "CellNumber", "NumberHeading", 1, "Fee"));
        return table;
    }

    private static DataGridTextColumn Column(
        string heading, string property, string cell, string header, int share, string? sort = null) => new()
    {
        Header = heading,
        Binding = new Binding(property),
        SortMemberPath = sort ?? property,
        ElementStyle = (Style)System.Windows.Application.Current.FindResource(cell),
        HeaderStyle = (Style)System.Windows.Application.Current.FindResource(header),
        Width = new DataGridLength(share, DataGridLengthUnitType.Star),
    };

    private static Button Button(string text, string style)
    {
        var button = new Button { Content = text, Margin = new Thickness(4, 0, 4, 0) };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        return button;
    }

    // Shown far off the screen, at a size that fits inside the smallest window.
    private static Window Host(UIElement content)
    {
        var page = new Border { Padding = new Thickness(16), Child = content };
        page.SetResourceReference(Border.BackgroundProperty, "Background");
        var window = new Window
        {
            Content = page,
            Width = 1080,
            Height = 560,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            UseLayoutRounding = true,
        };
        window.Show();
        window.UpdateLayout();
        Pump(TimeSpan.FromMilliseconds(50));
        return window;
    }

    private static HashSet<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text).ToHashSet();

    private static void Press(UIElement on, Key key, bool preview = false) =>
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, key)
        {
            RoutedEvent = preview ? Keyboard.PreviewKeyDownEvent : Keyboard.KeyDownEvent,
        });

    private static void Type(ApprovalBox box, string user)
    {
        ((TextBox)box.FindName("Username")).Text = user;
        ((PasswordBox)box.FindName("Password")).Password = "secret-123";
        ((TextBox)box.FindName("Reason")).Text = "Late fine waived";
    }

    // Lets the screen's own work run, such as timers and what comes after an await.
    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Wait(Task task)
    {
        for (var tries = 0; !task.IsCompleted && tries < 100; tries++)
        {
            Pump(TimeSpan.FromMilliseconds(20));
        }
    }

    private sealed class BrokenPasswords : IPasswordCheck
    {
        public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel) =>
            throw new InvalidOperationException("The check broke.");
    }

    private sealed class Passwords : IPasswordCheck
    {
        public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel)
        {
            var role = username switch
            {
                "principal" => Role.Principal,
                "admin" => Role.Admin,
                _ => Role.Accountant,
            };

            return Task.FromResult(Result.Success(new CurrentUser(2, username, role)));
        }
    }
}

/// <summary>A made-up line of a student list.</summary>
internal sealed record SampleRow(int Number)
{
    public string Name => Number % 7 == 0 ? "Venkata Satyanarayana Subrahmanyam Chandrasekhara Rao Vishwanathan" : $"Student {Number}";

    public string Class => $"{(Number % 10) + 1} {(Number % 2 == 0 ? "A" : "B")}";

    public Money Fee => Money.FromRupees(Number * 100);

    public string FeeText => IndianFormat.Rupees(Fee);
}

internal static class Samples
{
    public static PagedRows<SampleRow> Rows(int count, int pageSize = PagedRows<SampleRow>.StandardPageSize) =>
        new PagedRows<SampleRow>(Enumerable.Range(1, count).Select(i => new SampleRow(i)), pageSize)
            .SortBy(nameof(SampleRow.Name), row => row.Name)
            .SortBy(nameof(SampleRow.Class), row => row.Class)
            .SortBy("Fee", row => row.Fee)
            .TotalOf("Fee", row => row.Fee);
}
