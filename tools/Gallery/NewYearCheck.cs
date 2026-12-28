using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI45_NewYear;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-066: UI-45, "New school year" on Settings. Writes 2 pictures.</summary>
internal static class NewYearCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Steps(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"new-year-{theme}";
        var (window, page, _, _) = Open(themes, new Year(), theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[]
        {
            "The school works in 2026-27 now (1 Apr 2026 to 31 Mar 2027).", "1. Dates of the new year", "2. Classes and sections",
            "3. Fee amounts", "4. Moving up", "5. Check", "6. Start", "Class 8 A: 28 move up, 2 stay, 0 pass out, 1 with no decision",
            "• 1 student has no moving-up decision: Class 8 A (1). Decide on the Results page.",
        })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
        }

        if (page.MainButton is not { IsEnabled: false })
        {
            yield return $"{name}: the start button is on while a student has no decision";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // Each step is saved by its own button. When nothing stops it, the last step starts the year, after asking and after a backup.
    private static IEnumerable<string> Steps(ThemeService themes)
    {
        var year = new Year();
        var asked = 0;
        var (window, page, parts, _) = Open(themes, year, false, ask: () =>
        {
            asked++;
            return true;
        });

        // A date that is not the first of a month is refused in words.
        Named<DatePicker>(page, "YearFrom").SelectedDate = new DateTime(2027, 4, 2);
        ShellCheck.Click(Named<Button>(page, "SaveYearDates"));
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);

        if (page.Problem != SaveNewYearDatesAction.NotFirstDay || year.Next is not null)
        {
            yield return $"Steps: dates that do not start on the first of a month were saved or not explained (\"{page.Problem}\")";
        }

        Named<DatePicker>(page, "YearFrom").SelectedDate = new DateTime(2027, 4, 1);
        Named<Button>(page, "SaveYearDates").Focus();
        ShellCheck.Click(Named<Button>(page, "SaveYearDates"));
        SettingsCheck.Until(() => year.Next is not null);
        SettingsCheck.Until(() => page.Message == "Saved.");
        Settle(window);
        Settle(window);

        if (System.Windows.Input.FocusManager.GetFocusedElement(window) != Named<Button>(page, "SaveYearDates"))
        {
            yield return "Steps: after Save the keyboard is not on the button that was pressed";
        }

        // Copy the classes and the fee amounts. Each button is on only while there is something to copy.
        var classes = Named<Button>(page, "CopyYearClasses");
        var fees = Named<Button>(page, "CopyYearFees");

        if (!classes.IsEnabled || !fees.IsEnabled || page.MainButton!.IsEnabled)
        {
            yield return "Steps: the copy buttons are not on, or Start is on, before the copies are made";
        }

        ShellCheck.Click(classes);
        SettingsCheck.Until(() => year.SectionsToCopy == 0);
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "CopyYearFees"));
        SettingsCheck.Until(() => year.FeePlansToCopy == 0);
        Settle(window);

        if (Named<Button>(page, "CopyYearClasses").IsEnabled || Named<Button>(page, "CopyYearFees").IsEnabled)
        {
            yield return "Steps: a copy button stays on after everything was copied";
        }

        // The student with no decision stops the year, and the check says so.
        if (page.MainButton!.IsEnabled || page.Status != NewYearSection.NotReady)
        {
            yield return "Steps: Start is on while a student has no decision";
        }

        year.Decided = true;
        ShellCheck.Click(Named<Button>(page, "AddYearSection"));
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);

        if (page.Problem != "Choose the class for the new section.")
        {
            yield return $"Steps: Add section without a class says \"{page.Problem}\"";
        }

        ((ComboBox)Named<ComboBox>(page, "YearClass")).SelectedIndex = 0;
        Named<TextBox>(page, "YearSectionName").Text = "C";
        ShellCheck.Click(Named<Button>(page, "AddYearSection"));
        SettingsCheck.Until(() => year.Added == "Class 8 C");
        SettingsCheck.Until(() => page.IsReady && page.Message.StartsWith("Added", StringComparison.Ordinal));
        Settle(window);

        if (!page.MainButton!.IsEnabled)
        {
            yield return "Steps: Start is off when every step is done";
        }

        ShellCheck.Click(page.MainButton!);
        SettingsCheck.Until(() => year.Started);
        SettingsCheck.Until(() => page.Message.Contains("has started", StringComparison.Ordinal));
        Settle(window);

        if (asked != 1 || parts.Made != 1 || page.Message != "The school year 2027-28 has started. 28 students moved up, 2 stay in their class, 0 passed out. 90 fees were made.")
        {
            yield return $"Steps: starting asked {asked} times, made {parts.Made} backups and said \"{page.Message}\"";
        }

        window.Close();
    }

    private static (Window Window, NewYearSection Page, Backups Backups, Year Year) Open(ThemeService themes, Year year, bool dark, Func<bool>? ask = null)
    {
        var backups = new Backups();
        var page = new NewYearSection(
            new NewYearParts(year, backups)
            {
                BackupFolder = () => Task.FromResult<string?>("D:\\Backups"),
                AskToStart = (_, _) => ask?.Invoke() ?? true,
            },
            new CurrentUser(1, "Test user", Role.Principal));
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, dark, at => at == PageId.Home ? page : null);
        SettingsCheck.Until(() => page.IsReady);
        Settle(window);
        return (window, page, backups, year);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private sealed class Backups : IBackups
    {
        public int Made { get; private set; }

        public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user)
        {
            Made++;
            return Result.Success(new BackupInfo(folder + "\\x.smbak", 1, "00"));
        }

        public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user) => throw new NotSupportedException();

        public Result Restore(IOpenedBackup backup, CurrentUser user) => throw new NotSupportedException();
    }

    // Stands in for the store: the same school, step by step, kept in memory.
    private sealed class Year : INewYearStore
    {
        private static readonly NewYearDates Now = new("2026-27", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31));

        public NewYearDates? Next { get; private set; }

        public int SectionsToCopy { get; private set; } = 3;

        public int FeePlansToCopy { get; private set; } = 6;

        public bool Decided { get; set; }

        public bool Started { get; private set; }

        public string? Added { get; private set; }

        public Result<NewYearState> Read()
        {
            var sections = SectionsToCopy == 0 ? new List<string> { "Class 8 A", "Class 9 A" } : [];

            if (Added is not null)
            {
                sections.Add(Added);
            }

            var problems = new List<string>();

            if (Next is null)
            {
                problems.Add("Save the dates of the new year first.");
            }

            if (!Decided)
            {
                problems.Add("1 student has no moving-up decision: Class 8 A (1). Decide on the Results page.");
            }

            return Result.Success(new NewYearState(
                Now, Next, SectionsToCopy, SectionsToCopy * 4, FeePlansToCopy,
                [new NewYearClass(8, null, "Class 8"), new NewYearClass(9, null, "Class 9")], sections,
                [new NewYearMove("Class 8 A", 28, 2, 0, Decided ? 0 : 1), new NewYearMove("Class 9 A", 30, 0, 0, 0)], problems));
        }

        public Result SaveDates(NewYearDates dates, CurrentUser user)
        {
            Next = dates;
            return Result.Success();
        }

        public Result<int> CopyClasses(CurrentUser user)
        {
            var made = SectionsToCopy;
            SectionsToCopy = 0;
            return Result.Success(made);
        }

        public Result AddSection(long classId, long? streamId, string name, CurrentUser user)
        {
            Added = $"Class {classId} {name.Trim()}";
            return Result.Success();
        }

        public Result<int> CopyFees(CurrentUser user)
        {
            var made = FeePlansToCopy;
            FeePlansToCopy = 0;
            return Result.Success(made);
        }

        public Result<NewYearStarted> Start(CurrentUser user)
        {
            Started = true;
            return Result.Success(new NewYearStarted(28, 2, 0, 90));
        }
    }
}
