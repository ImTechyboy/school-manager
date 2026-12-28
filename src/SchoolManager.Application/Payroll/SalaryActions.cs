using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Payroll;

/// <summary>
/// The rules of the salary parts and of staff salaries (REQ-60, REQ-62, DEC-05, DEC-30). Every rate starts at 0 and is typed in by the
/// school: the app has no built-in PF, ESI or tax rates. Only the principal changes anything; the accountant views.
/// </summary>
public static class SalaryRules
{
    public const string OnlyPrincipal = "Only the principal can change salaries.";
    public const string NoName = "Enter the name of the part.";
    public const string LongName = "A name can have 40 letters at most.";
    public const string NameTaken = "There is already a part with this name.";
    public const string NotFoundPart = "This salary part was not found.";
    public const string BasicIsFixed = "Basic is a fixed earning. It cannot be a share of anything.";
    public const string BasicOnly = "There is already a Basic part. Only one part can be Basic.";
    public const string BasicStays = "Basic cannot be changed to something else, or switched off.";
    public const string ChangesSavedSalaries = "This part is in saved salaries. Changing what kind it is, or whether it reduces with absence, changes all of them, also the old ones.";
    public const string CalculationUsed = "This part is in saved salaries, so it cannot change between a fixed amount and a share of Basic. Add a new part instead.";
    public const string NotFoundStaff = "This staff member was not found.";
    public const string HasLeft = "This staff member has left. Their salary cannot be changed.";
    public const string NoDate = "Enter the day the salary starts.";
    public const string WrongDate = "This day is not right. Check the year.";
    public const string WrongAmount = "An amount must be 0 or more, and less than 1 crore rupees.";
    public const string WrongPercent = "A share must be from 0 to 100 percent, with two decimals at most.";
    public const string WrongLine = "This part is not in use, or it is in the list twice, or it has no amount.";
    public const string NoBasicWarning = "Basic is 0, so the parts that are a share of Basic come to 0.";
    public const string DeductionsWarning = "The deductions are more than the earnings. The net pay would be below 0.";

    private const long MostPaise = 10_000_000_00L - 1;
    private const int MostName = 40;

    public static Permission ViewPermission => new(Area.Salaries, Verb.View);

    public static bool MayChange(CurrentUser user) =>
        user.Role == Role.Principal && RolePermissions.For(user.Role, new Permission(Area.Salaries, Verb.Edit)) == Grant.Yes;

    internal static Result<T> Viewing<T>(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var check = RolePermissions.Check(user, ViewPermission);

        return check.IsSuccess && check.Value == Grant.Yes
            ? Result.Success<T>(default!)
            : Result.Failure<T>(check.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }

    /// <summary>Only the principal changes salaries, and the licence is checked as for any change.</summary>
    internal static Result<T> Changing<T>(CurrentUser user, Permission permission)
    {
        ArgumentNullException.ThrowIfNull(user);
        var check = RolePermissions.Check(user, permission);

        if (!check.IsSuccess || check.Value != Grant.Yes)
        {
            return Result.Failure<T>(check.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
        }

        return user.Role == Role.Principal
            ? Result.Success<T>(default!)
            : Result.Failure<T>(new AppError(AppErrorKind.Permission, OnlyPrincipal));
    }

    internal static Result<T> Wrong<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));

    internal static Result<T> Rule<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    /// <summary>The part as the school sees it: the name cleaned, and its checks.</summary>
    internal static Result<SalaryPartInput> Clean(SalaryPartInput typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var name = TextCleaner.Clean(typed.Name);

        return name.Length == 0 ? Wrong<SalaryPartInput>(NoName)
            : name.Length > MostName ? Wrong<SalaryPartInput>(LongName)
            : typed.IsBasic && (typed.Kind != SalaryKind.Earning || typed.PercentOfBasic) ? Wrong<SalaryPartInput>(BasicIsFixed)
            : Result.Success(typed with { Name = name });
    }

    /// <summary>The amount of one line in paise. A share of Basic is rounded to the whole rupee, 50 paise up (RULE-39).</summary>
    public static long Paise(SalaryLine line, long basicPaise)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.AmountPaise ?? Rounding.Percent(new Money(basicPaise), line.PercentBp ?? 0).Paise;
    }

    /// <summary>The earnings and the deductions of a salary in paise.</summary>
    public static (long Earnings, long Deductions) Totals(IReadOnlyList<SalaryPart> parts, IReadOnlyList<SalaryLine> lines)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(lines);
        var basic = parts.FirstOrDefault(part => part.IsBasic) is { } main
            ? lines.FirstOrDefault(line => line.PartId == main.Id)?.AmountPaise ?? 0
            : 0;
        long earnings = 0, deductions = 0;

        foreach (var line in lines)
        {
            var part = parts.FirstOrDefault(one => one.Id == line.PartId);

            if (part is null)
            {
                continue;
            }

            if (part.Kind == SalaryKind.Earning)
            {
                earnings += Paise(line, basic);
            }
            else
            {
                deductions += Paise(line, basic);
            }
        }

        return (earnings, deductions);
    }

    /// <summary>The salary that counts on this day: the latest one that starts on or before it. Nobody's join day is used (DEC-112).</summary>
    public static StaffSalary? InForce(IReadOnlyList<StaffSalary> salaries, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(salaries);

        return salaries.Where(one => one.From <= day).OrderByDescending(one => one.From).FirstOrDefault();
    }

    /// <summary>
    /// The salary of a month: the one that starts on the 1st, or the latest one before it. A change in the middle of a month starts
    /// to count in the next month, so two changes in one month never mix. A person with no earlier salary, who joins in the middle of
    /// the month, has the first salary that starts in that month, so that the days from joining are paid (BUG-588, RULE-39).
    /// </summary>
    public static StaffSalary? ForMonth(IReadOnlyList<StaffSalary> salaries, int year, int month)
    {
        ArgumentNullException.ThrowIfNull(salaries);
        var first = new DateOnly(year, month, 1);

        return InForce(salaries, first)
            ?? salaries.Where(one => one.From.Year == year && one.From.Month == month).OrderBy(one => one.From).FirstOrDefault();
    }

    /// <summary>The amounts of a salary in words, for the history: "Basic Rs 20,000; PF 12.5%".</summary>
    internal static string Words(IReadOnlyList<SalaryPart> parts, IReadOnlyList<SalaryLine> lines) => string.Join(
        "; ",
        lines.Select(line => (Part: parts.FirstOrDefault(one => one.Id == line.PartId), Line: line))
            .Where(one => one.Part is not null)
            .Select(one => $"{one.Part!.Name} " + (one.Line.PercentBp is { } bp ? ShowPercent(bp) + "%" : IndianFormat.Rupees(new Money(one.Line.AmountPaise ?? 0)))));

    internal static IReadOnlyList<string> Warnings(IReadOnlyList<SalaryPart> parts, IReadOnlyList<SalaryLine> lines)
    {
        var warnings = new List<string>();
        var basic = parts.FirstOrDefault(part => part.IsBasic);
        var basicPaise = basic is null ? 0 : lines.FirstOrDefault(line => line.PartId == basic.Id)?.AmountPaise ?? 0;

        if (basicPaise == 0 && lines.Any(line => line.PercentBp is > 0))
        {
            warnings.Add(NoBasicWarning);
        }

        var (earnings, deductions) = Totals(parts, lines);

        if (deductions > earnings)
        {
            warnings.Add(DeductionsWarning);
        }

        return warnings;
    }

    /// <summary>Reads a share typed as "12" or "12.5" or "12.50" into hundredths of a percent. More than two decimals, or a sign, is refused.</summary>
    public static bool TryReadPercent(string? text, out int basisPoints)
    {
        basisPoints = 0;
        var typed = text?.Trim().TrimEnd('%').Trim() ?? string.Empty;

        if (typed.Length == 0 || typed.Any(letter => !char.IsAsciiDigit(letter) && letter != '.') || typed.Count(letter => letter == '.') > 1)
        {
            return false;
        }

        var parts = typed.Split('.');

        if (parts[0].Length is 0 or > 3 || (parts.Length == 2 && parts[1].Length is 0 or > 2))
        {
            return false;
        }

        var whole = int.Parse(parts[0], CultureInfo.InvariantCulture) * 100;
        var fraction = parts.Length == 2 ? int.Parse(parts[1].PadRight(2, '0'), CultureInfo.InvariantCulture) : 0;
        basisPoints = whole + fraction;

        return basisPoints <= 10_000;
    }

    /// <summary>A share as it is typed: 1200 is "12", 1250 is "12.5", 1205 is "12.05".</summary>
    public static string ShowPercent(int basisPoints)
    {
        var whole = (basisPoints / 100).ToString(CultureInfo.InvariantCulture);
        var fraction = (basisPoints % 100).ToString("00", CultureInfo.InvariantCulture).TrimEnd('0');

        return fraction.Length == 0 ? whole : $"{whole}.{fraction}";
    }

    internal static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>What UI-38 shows: the parts, and whether this user may change them.</summary>
public sealed record SalaryPartsPage(IReadOnlyList<SalaryPart> Parts, bool MayChange);

/// <summary>What the Salary tab shows: the parts, the salaries of this staff member and whether they may be changed.</summary>
public sealed record StaffSalaryPage(IReadOnlyList<SalaryPart> Parts, IReadOnlyList<StaffSalary> Salaries, bool MayChange);

/// <summary>A saved salary, and what the principal should check about it.</summary>
public sealed record SavedSalary(long Id, IReadOnlyList<string> Warnings);

/// <summary>The salary parts, for UI-38 (TASK-073). The principal and the accountant may view them.</summary>
public sealed class ReadSalaryPartsAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => SalaryRules.ViewPermission;

    public async Task<Result<SalaryPartsPage>> RunAsync(CurrentUser user)
    {
        var allowed = SalaryRules.Viewing<SalaryPartsPage>(user);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(new SalaryPartsPage(unit.Salaries.Parts(), SalaryRules.MayChange(user)))));
    }
}

/// <summary>Adds a salary part. It starts in use.</summary>
public sealed class AddSalaryPartAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Create);

    public async Task<Result<long>> RunAsync(CurrentUser user, SalaryPartInput part)
    {
        var allowed = SalaryRules.Changing<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = SalaryRules.Clean(part);

        if (!clean.IsSuccess)
        {
            return Result.Failure<long>(clean.Error!);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var all = unit.Salaries.Parts();

            if (all.Any(one => string.Equals(one.Name, clean.Value.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return SalaryRules.Rule<long>(SalaryRules.NameTaken);
            }

            if (clean.Value.IsBasic && all.Any(one => one.IsBasic))
            {
                return SalaryRules.Rule<long>(SalaryRules.BasicOnly);
            }

            var id = unit.Salaries.AddPart(clean.Value, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry("ADD", "salary_component", id, NewValues: Words(clean.Value)));
            unit.Commit();

            return Result.Success(id);
        }));
    }

    internal static object Words(SalaryPartInput part) => new
    {
        name = part.Name,
        kind = part.Kind == SalaryKind.Earning ? "Earning" : "Deduction",
        calculation = part.PercentOfBasic ? "Share of Basic" : "Fixed amount",
        reducesWithAbsence = part.ReducesWithAbsence ? "Yes" : "No",
    };
}

/// <summary>Changes a salary part. Salaries already saved keep their lines, and payslips are not touched.</summary>
public sealed class ChangeSalaryPartAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    /// <param name="changeAll">True when the person was told that the kind or the absence rule of a part in saved salaries changes all of them.</param>
    public async Task<Result<bool>> RunAsync(CurrentUser user, long id, long version, SalaryPartInput part, bool changeAll = false)
    {
        var allowed = SalaryRules.Changing<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = SalaryRules.Clean(part);

        if (!clean.IsSuccess)
        {
            return Result.Failure<bool>(clean.Error!);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var old = unit.Salaries.Part(id);

            if (old is null)
            {
                return SalaryRules.Rule<bool>(SalaryRules.NotFoundPart);
            }

            if (old.Version != version)
            {
                return SalaryRules.Rule<bool>(UserRules.SomeoneElse);
            }

            var input = clean.Value with { IsBasic = old.IsBasic };

            if (old.IsBasic && (input.Kind != SalaryKind.Earning || input.PercentOfBasic))
            {
                return SalaryRules.Rule<bool>(SalaryRules.BasicStays);
            }

            if (unit.Salaries.Parts().Any(one => one.Id != id && string.Equals(one.Name, input.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return SalaryRules.Rule<bool>(SalaryRules.NameTaken);
            }

            if (input.PercentOfBasic != old.PercentOfBasic && unit.Salaries.PartUsed(id))
            {
                return SalaryRules.Rule<bool>(SalaryRules.CalculationUsed);
            }

            if (!changeAll && (input.Kind != old.Kind || input.ReducesWithAbsence != old.ReducesWithAbsence) && unit.Salaries.PartUsed(id))
            {
                return SalaryRules.Rule<bool>(SalaryRules.ChangesSavedSalaries);
            }

            var before = new SalaryPartInput(old.Name, old.Kind, old.PercentOfBasic, old.ReducesWithAbsence, old.IsBasic);

            if (before == input)
            {
                return Result.Success(true);
            }

            unit.Salaries.ChangePart(id, input, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "salary_component", id, OldValues: AddSalaryPartAction.Words(before), NewValues: AddSalaryPartAction.Words(input)));
            unit.Commit();

            return Result.Success(true);
        }));
    }
}

/// <summary>Switches a part off or on. A part that is off is not offered for new salaries. Basic stays on.</summary>
public sealed class SetSalaryPartActiveAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Edit);

    public async Task<Result<bool>> RunAsync(CurrentUser user, long id, long version, bool active)
    {
        var allowed = SalaryRules.Changing<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var old = unit.Salaries.Part(id);

            if (old is null)
            {
                return SalaryRules.Rule<bool>(SalaryRules.NotFoundPart);
            }

            if (old.Version != version)
            {
                return SalaryRules.Rule<bool>(UserRules.SomeoneElse);
            }

            if (old.IsBasic && !active)
            {
                return SalaryRules.Rule<bool>(SalaryRules.BasicStays);
            }

            if (old.Active == active)
            {
                return Result.Success(true);
            }

            unit.Salaries.SetPartActive(id, active, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "salary_component", id,
                OldValues: new { name = old.Name, inUse = old.Active ? "Yes" : "No" },
                NewValues: new { name = old.Name, inUse = active ? "Yes" : "No" }));
            unit.Commit();

            return Result.Success(true);
        }));
    }
}

/// <summary>The salaries of one staff member, the latest first, for the Salary tab. The principal and the accountant may view them.</summary>
public sealed class ReadStaffSalariesAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => SalaryRules.ViewPermission;

    public async Task<Result<StaffSalaryPage>> RunAsync(CurrentUser user, long staffId)
    {
        var allowed = SalaryRules.Viewing<StaffSalaryPage>(user);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => unit.Staff.Get(staffId) is null
                ? SalaryRules.Rule<StaffSalaryPage>(SalaryRules.NotFoundStaff)
                : Result.Success(new StaffSalaryPage(unit.Salaries.Parts(), unit.Salaries.SalariesOf(staffId), SalaryRules.MayChange(user)))));
    }
}

/// <summary>
/// Saves a staff member's salary from a day. A salary that already starts on that day is replaced; every other one is kept, so a change
/// applies from its day and nothing before it moves. A part with no line starts at 0 (DEC-30). Payroll reads the salary of a month with
/// <see cref="SalaryRules.ForMonth"/>.
/// </summary>
public sealed class SaveStaffSalaryAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Create);

    public async Task<Result<SavedSalary>> RunAsync(CurrentUser user, long staffId, DateOnly? from, IReadOnlyList<SalaryLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var allowed = SalaryRules.Changing<SavedSalary>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (from is not { } day)
        {
            return SalaryRules.Wrong<SavedSalary>(SalaryRules.NoDate);
        }

        if (day.Year is < 2000 or > 2100)
        {
            return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongDate);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var staff = unit.Staff.Get(staffId);

            if (staff is null)
            {
                return SalaryRules.Rule<SavedSalary>(SalaryRules.NotFoundStaff);
            }

            if (staff.HasLeft)
            {
                return SalaryRules.Rule<SavedSalary>(SalaryRules.HasLeft);
            }

            var parts = unit.Salaries.Parts();
            var active = parts.Where(part => part.Active).ToDictionary(part => part.Id);
            var made = new List<SalaryLine>();

            foreach (var line in lines)
            {
                if (!active.TryGetValue(line.PartId, out var part) || made.Any(one => one.PartId == line.PartId))
                {
                    return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongLine);
                }

                if (part.PercentOfBasic)
                {
                    if (line.PercentBp is not { } percent || line.AmountPaise is not null)
                    {
                        return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongLine);
                    }

                    if (percent is < 0 or > 10_000)
                    {
                        return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongPercent);
                    }
                }
                else
                {
                    if (line.AmountPaise is not { } paise || line.PercentBp is not null)
                    {
                        return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongLine);
                    }

                    if (paise is < 0 or > 999_999_999)
                    {
                        return SalaryRules.Wrong<SavedSalary>(SalaryRules.WrongAmount);
                    }
                }

                made.Add(line);
            }

            // Every rate starts at 0: a part nobody typed is saved as 0.
            foreach (var part in parts.Where(part => part.Active && made.All(one => one.PartId != part.Id)))
            {
                made.Add(part.PercentOfBasic ? new SalaryLine(part.Id, null, 0) : new SalaryLine(part.Id, 0, null));
            }

            // A part that is switched off keeps its line when the salary of the same day is saved again: "saved salaries keep it" (BUG-602).
            var before = unit.Salaries.SalariesOf(staffId).FirstOrDefault(one => one.From == day);
            made.AddRange((before?.Lines ?? []).Where(line => !active.ContainsKey(line.PartId) && made.All(one => one.PartId != line.PartId)));

            made = [.. made.OrderBy(line => parts.ToList().FindIndex(part => part.Id == line.PartId))];
            var (earnings, deductions) = SalaryRules.Totals(parts, made);
            var id = unit.Salaries.Save(staffId, day, made, user.Id, clock.UtcNow);

            // The old amounts are replaced, so the history keeps them: the totals and every part (BUG-590).
            var (oldEarnings, oldDeductions) = before is null ? (0L, 0L) : SalaryRules.Totals(parts, before.Lines);
            unit.History.Add(user, new HistoryEntry(
                before is not null ? "EDIT" : "ADD", "staff_salary", id,
                OldValues: before is null ? null : new { earningsPaise = oldEarnings, deductionsPaise = oldDeductions, parts = SalaryRules.Words(parts, before.Lines) },
                NewValues: new
                {
                    staff = staff.FullName,
                    from = SalaryRules.Day(day),
                    earningsPaise = earnings,
                    deductionsPaise = deductions,
                    parts = SalaryRules.Words(parts, made),
                }));
            unit.Commit();

            return Result.Success(new SavedSalary(id, SalaryRules.Warnings(parts, made)));
        }));
    }
}
