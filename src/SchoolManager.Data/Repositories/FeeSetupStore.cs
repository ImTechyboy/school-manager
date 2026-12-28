using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Fee types, class amounts and the sibling discount (TBL-25, 26, 27 and 29). A change saves the
/// students' unbilled fees in the same transaction, through <see cref="ChargeRepository"/>.
/// </summary>
public sealed class FeeSetupStore(DbConnectionFactory connections, IClock clock) : IFeeSetupStore
{
    private const string NoYear = "The school year is not set up yet.";
    private const string Dates = "yyyy-MM-dd";

    private static readonly (FeeKind Kind, string Text)[] Kinds =
    [
        (FeeKind.Regular, "REGULAR"), (FeeKind.Transport, "TRANSPORT"), (FeeKind.PreviousDues, "PREVIOUS_DUES"),
        (FeeKind.LateFine, "LATE_FINE"), (FeeKind.BounceCharge, "BOUNCE_CHARGE"),
    ];

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<FeeType>> ReadTypes() =>
        _work.Run(work => Result.Success<IReadOnlyList<FeeType>>(Types((UnitOfWork)work)));

    public Result<FeeSave> SaveTypes(IReadOnlyList<FeeType> types, long? agreedTo, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var before = Types(unit);
            var old = before.Where(type => type.CanChange).ToDictionary(type => type.Id!.Value);
            var given = types.Where(type => type.Id is not null).ToList();

            // The page's list must be as new as the data, and complete (DEC-47).
            if (given.Count != old.Count || given.DistinctBy(type => type.Id).Count() != old.Count
                || given.Any(type => !old.TryGetValue(type.Id!.Value, out var saved) || saved.Version != type.Version))
            {
                return Refuse(ConcurrentChange.Message);
            }

            var names = before.Where(type => !type.CanChange).Select(type => type.Name)
                .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

            foreach (var type in types)
            {
                if (!names.Add(type.Name))
                {
                    return Refuse($"There is already a fee type called {type.Name}.");
                }
            }

            foreach (var type in given.Where(type => !type.Used && old[type.Id!.Value].Used))
            {
                if (old[type.Id!.Value].Kind != FeeKind.Regular)
                {
                    return Refuse($"{type.Name} cannot be hidden.");
                }

                if (Count(
                    unit,
                    """
                    SELECT count(*) FROM fee_plan p JOIN academic_year y ON y.id = p.academic_year_id
                    WHERE p.fee_head_id = @Id AND y.is_closed = 0;
                    """,
                    new { type.Id }) > 0)
                {
                    return Refuse($"{type.Name} cannot be hidden: classes pay it. Empty its class amounts first.");
                }
            }

            // A new name or place changes no fee. GST and the sibling discount do.
            var changed = given
                .Where(type => old[type.Id!.Value] is var was
                    && (was.GstBasisPoints != type.GstBasisPoints || was.SiblingDiscount != type.SiblingDiscount))
                .Select(type => type.Id!.Value)
                .ToList();

            // Everything is done before asking, so the number shown is the number saved (DEC-60).
            WriteTypes(unit, user, before, types);
            var affected = DiscountRepository.Follow(unit, clock, user, "c.fee_head_id IN @changed", new { changed });

            if (affected > 0 && agreedTo != affected)
            {
                return Result.Success(new FeeSave(false, affected));
            }

            work.Commit();
            return Result.Success(new FeeSave(true, affected));
        });
    }

    // Previous dues stay first, and the late fine and the bounce charge last.
    private void WriteTypes(UnitOfWork unit, CurrentUser user, List<FeeType> before, IReadOnlyList<FeeType> types)
    {
        var now = Now();
        var places = before.Select((type, index) => (Id: type.Id!.Value, Place: index + 1))
            .ToDictionary(row => row.Id, row => row.Place);
        var old = before.ToDictionary(type => type.Id!.Value);
        List<FeeType> order =
        [
            .. before.Where(type => type.Kind == FeeKind.PreviousDues),
            .. types,
            .. before.Where(type => type.Kind is FeeKind.LateFine or FeeKind.BounceCharge),
        ];

        // Out of the way first, because two types may swap places or names.
        Execute(unit, "UPDATE fee_head SET priority = -id, name = '~' || id;", new { });

        foreach (var (type, place) in order.Select((type, index) => (type, index + 1)))
        {
            var values = new
            {
                type.Id,
                type.Name,
                type.HindiName,
                place,
                type.GstBasisPoints,
                type.SiblingDiscount,
                type.Used,
                now,
                user = user.Id,
            };

            if (type.Id is not { } id)
            {
                var added = Insert(
                    unit,
                    """
                    INSERT INTO fee_head
                        (name, name_hindi, kind, priority, gst_rate_bp, sibling_discount_applies, is_active, created_at, created_by)
                    VALUES (@Name, @HindiName, 'REGULAR', @place, @GstBasisPoints, @SiblingDiscount, @Used, @now, @user)
                    RETURNING id;
                    """,
                    values);
                unit.History.Add(user, new HistoryEntry("ADD", "fee_head", added, NewValues: Recorded(type, place)));
                continue;
            }

            var changed = places[id] != place || old[id] != type;
            Execute(
                unit,
                "UPDATE fee_head SET name = @Name, priority = @place WHERE id = @Id;",
                values);

            if (changed)
            {
                Execute(
                    unit,
                    """
                    UPDATE fee_head
                    SET name_hindi = @HindiName, gst_rate_bp = @GstBasisPoints, sibling_discount_applies = @SiblingDiscount,
                        is_active = @Used, updated_at = @now, updated_by = @user, row_version = row_version + 1
                    WHERE id = @Id;
                    """,
                    values);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "fee_head", id,
                    OldValues: Recorded(old[id], places[id]), NewValues: Recorded(type, place)));
            }
        }
    }

    private static object Recorded(FeeType type, int place) => new
    {
        name = type.Name,
        nameHindi = type.HindiName,
        priority = place,
        gstRateBp = type.GstBasisPoints,
        siblingDiscount = type.SiblingDiscount,
        used = type.Used,
    };

    public Result<FeeAmounts> ReadAmounts() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (CurrentYear(unit) is not { } year)
        {
            return Result.Failure<FeeAmounts>(new AppError(AppErrorKind.Rule, NoYear));
        }

        // Every class and stream with a section this year, and any other that has amounts (DEC-53).
        var classes = Query<(long ClassId, long? StreamId, string Name, string? Stream)>(
                unit,
                """
                WITH part AS (
                    SELECT class_level_id, stream_id FROM class_section WHERE academic_year_id = @Id
                    UNION SELECT class_level_id, stream_id FROM fee_plan WHERE academic_year_id = @Id)
                SELECT c.id, p.stream_id, c.name, s.name
                FROM class_level c JOIN part p ON p.class_level_id = c.id LEFT JOIN stream s ON s.id = p.stream_id
                WHERE c.is_active = 1
                   OR EXISTS (SELECT 1 FROM fee_plan f WHERE f.class_level_id = c.id AND f.academic_year_id = @Id)
                ORDER BY c.sort_order, ifnull(p.stream_id, 0);
                """,
                new { year.Id })
            .Select(row => new FeeClass(
                row.ClassId, row.StreamId, row.Stream is null ? row.Name : $"{row.Name} {row.Stream}"))
            .ToList();
        var types = Types(unit).Where(type => type is { Kind: FeeKind.Regular, Used: true }).ToList();

        return Result.Success(new FeeAmounts(year.Label, classes, types, Plans(unit, year.Id).Select(p => p.Plan).ToList()));
    });

    public Result<IReadOnlyList<FeePlan>> ReadLastYear() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var last = Query<long>(
                unit,
                """
                SELECT id FROM academic_year
                WHERE start_date < (SELECT start_date FROM academic_year WHERE is_current = 1)
                ORDER BY start_date DESC LIMIT 1;
                """)
            .ToList();

        // Hidden fee types are left out (DEC-53).
        var used = Types(unit).Where(type => type.Used).Select(type => type.Id!.Value).ToHashSet();

        return Result.Success<IReadOnlyList<FeePlan>>(
            last.Count == 0
                ? []
                : Plans(unit, last[0]).Select(p => p.Plan).Where(plan => used.Contains(plan.Key.FeeTypeId)).ToList());
    });

    public Result<FeeSave> SaveAmounts(FeeAmountChanges changes, long? agreedTo, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (CurrentYear(unit) is not { } year)
            {
                return Refuse(NoYear);
            }

            var before = Plans(unit, year.Id).ToDictionary(row => row.Plan.Key);
            var types = Types(unit).Where(type => type is { Kind: FeeKind.Regular, Used: true })
                .ToDictionary(type => type.Id!.Value, type => type.Name);

            if (changes.Read.Count != before.Count
                || changes.Read.Any(plan => !before.TryGetValue(plan.Key, out var row) || row.Plan.Version != plan.Version)
                || changes.Plans.Any(plan => !types.ContainsKey(plan.Key.FeeTypeId)))
            {
                return Refuse(ConcurrentChange.Message);
            }

            var wanted = changes.Plans.ToDictionary(plan => plan.Key);
            var added = changes.Plans.Where(plan => !before.ContainsKey(plan.Key)).ToList();
            var removed = before.Values.Where(row => !wanted.ContainsKey(row.Plan.Key)).ToList();
            var edits = new List<Edit>();

            // Students' fees point at the due dates, so once there is one, only the amount and the due
            // day can change, and only for due dates after today (DEC-53).
            foreach (var row in removed.Where(row => HasFees(unit, row.Id)))
            {
                return Refuse(
                    $"The amount cannot be emptied: students of {ClassName(unit, row.Plan.Key)} already have the fee {types[row.Plan.Key.FeeTypeId]}.");
            }

            foreach (var row in before.Values)
            {
                if (!wanted.TryGetValue(row.Plan.Key, out var plan) || plan with { Version = 0 } == row.Plan with { Version = 0 })
                {
                    continue;
                }

                if (!HasFees(unit, row.Id))
                {
                    edits.Add(new Edit(row, plan, null));
                    continue;
                }

                var fee = types[plan.Key.FeeTypeId];
                var students = $"students of {ClassName(unit, plan.Key)} already have this fee.";

                if (NewMonths(row.Plan, plan))
                {
                    return Refuse($"How often {fee} is charged cannot be changed now: {students}");
                }

                if (row.Plan.NewStudentsOnly != plan.NewStudentsOnly)
                {
                    return Refuse($"Who pays {fee} cannot be changed now: {students}");
                }

                var dues = Later(row, plan, year.Start);

                if (dues.Count == 0)
                {
                    return Refuse(
                        $"{fee} of {ClassName(unit, plan.Key)} cannot be changed now: it has no due date after today that can change.");
                }

                // Otherwise this class would keep its old due day, and the fee type would have two (DEC-53).
                if (DayAfter(row, dues) != NewDay(plan, year.Start))
                {
                    return Refuse(
                        $"The due day of {fee} cannot be changed to {plan.Timing.DueDay} now: {ClassName(unit, plan.Key)} has no later due date that can move to it.{Instead(row, dues, plan)}");
                }

                edits.Add(new Edit(row, plan, dues));
            }

            var dates = edits.SelectMany(edit => edit.Dues ?? []).ToDictionary(due => due.Id, due => (due.On, due.Amount));
            var unbilled = ChargeRepository.UnbilledOf(unit, clock, dates.Keys);

            foreach (var row in removed)
            {
                Execute(unit, "DELETE FROM fee_plan WHERE id = @Id;", new { row.Id });
                work.History.Add(user, new HistoryEntry("REMOVE", "fee_plan", row.Id, OldValues: Recorded(row.Plan)));
            }

            foreach (var plan in added)
            {
                AddPlan(unit, user, year, plan);
            }

            foreach (var edit in edits)
            {
                ChangePlan(unit, user, year.Start, edit);
            }

            ChargeRepository.Change(unit, clock, user, unbilled, dates, "Class amounts changed");
            var classes = added.Concat(edits.Select(edit => edit.Plan)).Select(plan => plan.Key.ClassId).ToHashSet();
            var made = ChargeRepository.Make(unit, clock, user, classes);

            if (!made.IsSuccess)
            {
                return Result.Failure<FeeSave>(made.Error!);
            }

            // Everything is done before asking, so the numbers shown are the numbers saved (DEC-60).
            // Without a yes, nothing is committed.
            var save = new FeeSave(true, unbilled.Count, made.Value.Made);

            if (save.Affected > 0 && agreedTo != save.Affected)
            {
                return Result.Success(save with { Saved = false });
            }

            work.Commit();
            return Result.Success(save);
        });
    }

    /// <summary>
    /// For a new school year (TASK-066): makes the fee amounts that one year has and another lacks, with due dates for the new start.
    /// Hidden fee types are left out (DEC-53). Gives the number made.
    /// </summary>
    // The amount of every instalment of a plan of the new year, which is not current yet. False if the plan is not in that year.
    internal bool ChangeAmount(UnitOfWork unit, CurrentUser user, long year, long plan, long paise)
    {
        var old = Query<long>(unit, "SELECT ifnull(max(d.amount_paise), 0) FROM fee_plan p LEFT JOIN fee_plan_due d ON d.fee_plan_id = p.id WHERE p.id = @plan AND p.academic_year_id = @year;", new { plan, year }).Single();

        if (Count(unit, "SELECT count(*) FROM fee_plan WHERE id = @plan AND academic_year_id = @year;", new { plan, year }) == 0)
        {
            return false;
        }

        if (old != paise)
        {
            Execute(unit, "UPDATE fee_plan_due SET amount_paise = @paise WHERE fee_plan_id = @plan;", new { plan, paise });
            Execute(
                unit,
                "UPDATE fee_plan SET updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @plan;",
                new { plan, now = Now(), user = user.Id });
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "fee_plan", plan, OldValues: new { amountPaise = old }, NewValues: new { amountPaise = paise }));
        }

        return true;
    }

    internal int CopyPlans(UnitOfWork unit, CurrentUser user, long from, long to, DateOnly toStart)
    {
        var have = Plans(unit, to).Select(row => row.Plan.Key).ToHashSet();
        var used = Types(unit).Where(type => type.Used).Select(type => type.Id!.Value).ToHashSet();
        var made = 0;

        foreach (var row in Plans(unit, from).Where(row => !have.Contains(row.Plan.Key) && used.Contains(row.Plan.Key.FeeTypeId)))
        {
            AddPlan(unit, user, new Year(to, string.Empty, toStart), row.Plan with { Version = 0 });
            made++;
        }

        return made;
    }

    private void AddPlan(UnitOfWork unit, CurrentUser user, Year year, FeePlan plan)
    {
        var id = Insert(
            unit,
            """
            INSERT INTO fee_plan
                (academic_year_id, class_level_id, stream_id, fee_head_id, frequency, applies_to, created_at, created_by)
            VALUES (@year, @ClassId, @StreamId, @FeeTypeId, @frequency, @appliesTo, @now, @user) RETURNING id;
            """,
            new
            {
                year = year.Id,
                plan.Key.ClassId,
                plan.Key.StreamId,
                plan.Key.FeeTypeId,
                frequency = Frequency(plan),
                appliesTo = AppliesTo(plan),
                now = Now(),
                user = user.Id,
            });
        AddDues(unit, id, year.Start, plan);
        unit.History.Add(user, new HistoryEntry("ADD", "fee_plan", id, NewValues: Recorded(plan)));
    }

    // The due dates after today, as the plan now wants them. Those that stay as they are are left out.
    private List<DueRow> Later(PlanRow row, FeePlan plan, DateOnly yearStart) =>
        FeeSchedule.Make(yearStart, plan.Timing)
            .Zip(row.Dues, (due, saved) => (
                Saved: saved,
                New: saved with
                {
                    // Never moved to today or earlier, so that nobody is suddenly late.
                    On = due.DueOn > clock.Today ? due.DueOn : saved.On,
                    Amount = plan.Amount,
                }))
            .Where(due => due.Saved.On > clock.Today && due.New != due.Saved)
            .Select(due => due.New)
            .ToList();

    // The due day the page would show for the plan once these due dates have changed.
    private static int DayAfter(PlanRow row, List<DueRow> changed) => FeeSchedule.Read(
        row.Plan.Timing.Frequency,
        row.Dues.Select(due => changed.Find(other => other.Id == due.Id)?.On ?? due.On).ToList()).DueDay;

    // Day 31 may be out of reach only because the last month left is shorter (DEC-60).
    private static string Instead(PlanRow row, List<DueRow> changed, FeePlan plan)
    {
        var last = changed.Find(due => due.Id == row.Dues[^1].Id)?.On ?? row.Dues[^1].On;

        return last.Day < plan.Timing.DueDay && last.Day == DateTime.DaysInMonth(last.Year, last.Month)
            ? string.Create(CultureInfo.InvariantCulture, $" Enter {last.Day} instead.")
            : string.Empty;
    }

    private static int NewDay(FeePlan plan, DateOnly yearStart) => FeeSchedule.Read(
        plan.Timing.Frequency, FeeSchedule.Make(yearStart, plan.Timing).Select(due => due.DueOn).ToList()).DueDay;

    private void ChangePlan(UnitOfWork unit, CurrentUser user, DateOnly yearStart, Edit edit)
    {
        var (row, plan, dues) = edit;

        if (dues is null)
        {
            Execute(unit, "DELETE FROM fee_plan_due WHERE fee_plan_id = @Id;", new { row.Id });
            AddDues(unit, row.Id, yearStart, plan);
        }

        foreach (var due in dues ?? [])
        {
            Execute(
                unit,
                "UPDATE fee_plan_due SET due_date = @date, amount_paise = @Paise WHERE id = @Id;",
                new { date = Text(due.On), due.Amount.Paise, due.Id });
        }

        Execute(
            unit,
            """
            UPDATE fee_plan SET frequency = @frequency, applies_to = @appliesTo, updated_at = @now, updated_by = @user,
                row_version = row_version + 1
            WHERE id = @Id;
            """,
            new { frequency = Frequency(plan), appliesTo = AppliesTo(plan), now = Now(), user = user.Id, row.Id });
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "fee_plan", row.Id, OldValues: Recorded(row.Plan), NewValues: Recorded(plan)));
    }

    private static void AddDues(UnitOfWork unit, long plan, DateOnly yearStart, FeePlan values)
    {
        foreach (var due in FeeSchedule.Make(yearStart, values.Timing))
        {
            Execute(
                unit,
                "INSERT INTO fee_plan_due (fee_plan_id, period_label, due_date, amount_paise) VALUES (@plan, @Label, @date, @Paise);",
                new { plan, due.Label, date = Text(due.DueOn), values.Amount.Paise });
        }
    }

    // True when the fee moves to other months, not only to another day of the same ones.
    private static bool NewMonths(FeePlan old, FeePlan plan) =>
        old.Timing.Frequency != plan.Timing.Frequency || old.Timing.Terms != plan.Timing.Terms;

    private static bool HasFees(UnitOfWork unit, long plan) => Count(
        unit,
        "SELECT count(*) FROM charge WHERE fee_plan_due_id IN (SELECT id FROM fee_plan_due WHERE fee_plan_id = @plan);",
        new { plan }) > 0;

    private static object Recorded(FeePlan plan) => new
    {
        classId = plan.Key.ClassId,
        streamId = plan.Key.StreamId,
        feeTypeId = plan.Key.FeeTypeId,
        frequency = Frequency(plan),
        terms = plan.Timing.Terms,
        dueDay = plan.Timing.DueDay,
        appliesTo = AppliesTo(plan),
        amountPaise = plan.Amount.Paise,
    };

    private static string Frequency(FeePlan plan) => plan.Timing.Frequency switch
    {
        FeeFrequency.Monthly => "MONTHLY",
        FeeFrequency.Term => "TERM",
        _ => "ONCE",
    };

    private static string AppliesTo(FeePlan plan) => plan.NewStudentsOnly ? "NEW_ONLY" : "ALL";

    private static string ClassName(UnitOfWork unit, FeePlanKey key) => Query<string>(
        unit,
        """
        SELECT c.name || ifnull(' ' || (SELECT s.name FROM stream s WHERE s.id = @StreamId), '')
        FROM class_level c WHERE c.id = @ClassId;
        """,
        new { key.ClassId, key.StreamId }).Single();

    private static List<PlanRow> Plans(UnitOfWork unit, long year)
    {
        var dues = Query<(long PlanId, long Id, string On, long Paise)>(
                unit,
                """
                SELECT d.fee_plan_id, d.id, d.due_date, d.amount_paise
                FROM fee_plan_due d JOIN fee_plan p ON p.id = d.fee_plan_id
                WHERE p.academic_year_id = @year ORDER BY d.due_date;
                """,
                new { year })
            .ToLookup(row => row.PlanId, row => new DueRow(row.Id, Date(row.On), new Money(row.Paise)));

        return Query<(long Id, long ClassId, long? StreamId, long TypeId, string Frequency, string AppliesTo, long Version)>(
                unit,
                """
                SELECT id, class_level_id, stream_id, fee_head_id, frequency, applies_to, row_version
                FROM fee_plan WHERE academic_year_id = @year ORDER BY id;
                """,
                new { year })
            .Select(row =>
            {
                var own = dues[row.Id].ToList();
                var plan = new FeePlan(
                    new FeePlanKey(row.ClassId, row.StreamId, row.TypeId),
                    FeeSchedule.Read(
                        Enum.Parse<FeeFrequency>(row.Frequency, ignoreCase: true), own.Select(due => due.On).ToList()),
                    row.AppliesTo == "NEW_ONLY",
                    // The newest: earlier months may keep an older amount (DEC-53).
                    own[^1].Amount,
                    row.Version);
                return new PlanRow(row.Id, plan, own);
            })
            .ToList();
    }

    private sealed record DueRow(long Id, DateOnly On, Money Amount);

    /// <param name="Dues">The due dates to change, or null to make them all again.</param>
    private sealed record Edit(PlanRow Row, FeePlan Plan, IReadOnlyList<DueRow>? Dues);

    private sealed record PlanRow(long Id, FeePlan Plan, IReadOnlyList<DueRow> Dues);

    public Result<SiblingDiscount> ReadSiblingDiscount() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        return CurrentYear(unit) is { } year
            ? Result.Success(Discount(unit, year.Id))
            : Result.Failure<SiblingDiscount>(new AppError(AppErrorKind.Rule, NoYear));
    });

    public Result<FeeSave> SaveSiblingDiscount(SiblingDiscount discount, long? agreedTo, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(discount);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (CurrentYear(unit) is not { } year)
            {
                return Refuse(NoYear);
            }

            var old = Discount(unit, year.Id);

            if (old.Versions.Count != discount.Versions.Count
                || old.Versions.Any(row => !discount.Versions.TryGetValue(row.Key, out var version) || version != row.Value))
            {
                return Refuse(ConcurrentChange.Message);
            }

            foreach (var (place, was, now) in new[]
            {
                (Second, old.SecondChild, discount.SecondChild), (Third, old.LaterChildren, discount.LaterChildren),
            })
            {
                if (was == now)
                {
                    continue;
                }

                Execute(
                    unit,
                    """
                    INSERT INTO sibling_discount_rule (academic_year_id, child_position, percent_bp, created_at, created_by)
                    VALUES (@Id, @place, @now, @at, @user)
                    ON CONFLICT (academic_year_id, child_position) DO UPDATE
                    SET percent_bp = @now, updated_at = @at, updated_by = @user, row_version = row_version + 1;
                    """,
                    new { year.Id, place, now, at = Now(), user = user.Id });
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "sibling_discount_rule",
                    OldValues: new { year = year.Label, childPosition = place, percentBp = was },
                    NewValues: new { year = year.Label, childPosition = place, percentBp = now }));
            }

            if (old.OlderChildLeaves != discount.OlderChildLeaves)
            {
                var saved = work.Settings.Set(Settings.SiblingLeaves, discount.OlderChildLeaves, user);

                if (!saved.IsSuccess)
                {
                    return Result.Failure<FeeSave>(saved.Error!);
                }

                work.History.Add(user, new HistoryEntry(
                    "EDIT", "app_setting",
                    OldValues: new { setting = Settings.SiblingLeaves.Key, value = Settings.SiblingLeaves.Write(old.OlderChildLeaves) },
                    NewValues: new { setting = Settings.SiblingLeaves.Key, value = Settings.SiblingLeaves.Write(discount.OlderChildLeaves) }));
            }

            // Everything is done before asking, so the number shown is the number saved (DEC-60).
            var affected = DiscountRepository.Follow(unit, clock, user, DiscountRepository.AnyDiscount);

            if (affected > 0 && agreedTo != affected)
            {
                return Result.Success(new FeeSave(false, affected));
            }

            work.Commit();
            return Result.Success(new FeeSave(true, affected));
        });
    }

    // The two rows of TBL-29. The 3rd child's row is also used for every later child.
    private const int Second = 2;
    private const int Third = 3;

    private static SiblingDiscount Discount(UnitOfWork unit, long year)
    {
        var rows = Query<(long Place, long Percent, long Version)>(
                unit,
                "SELECT child_position, percent_bp, row_version FROM sibling_discount_rule WHERE academic_year_id = @year;",
                new { year })
            .ToDictionary(row => (int)row.Place);

        return new SiblingDiscount(
            rows.TryGetValue(Second, out var second) ? (int)second.Percent : 0,
            rows.TryGetValue(Third, out var later) ? (int)later.Percent : 0,
            unit.Settings.Get(Settings.SiblingLeaves),
            rows.ToDictionary(row => row.Key, row => row.Value.Version));
    }

    private static List<FeeType> Types(UnitOfWork unit) =>
        Query<(long Id, string Name, string? Hindi, string Kind, long Gst, long Sibling, long Active, long Version)>(
                unit,
                """
                SELECT id, name, name_hindi, kind, gst_rate_bp, sibling_discount_applies, is_active, row_version
                FROM fee_head ORDER BY priority;
                """)
            .Select(row => new FeeType(
                row.Id, row.Name, row.Hindi, Array.Find(Kinds, kind => kind.Text == row.Kind).Kind, (int)row.Gst,
                row.Sibling == 1, row.Active == 1, row.Version))
            .ToList();

    private sealed record Year(long Id, string Label, DateOnly Start);

    private static Year? CurrentYear(UnitOfWork unit) =>
        Query<(long Id, string Label, string Start)>(
                unit, "SELECT id, label, start_date FROM academic_year WHERE is_current = 1;")
            .Select(row => new Year(row.Id, row.Label, Date(row.Start)))
            .FirstOrDefault();

    private static Result<FeeSave> Refuse(string message) =>
        Result.Failure<FeeSave>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static long Count(UnitOfWork unit, string sql, object values) =>
        unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);

    private static void Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static long Insert(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
