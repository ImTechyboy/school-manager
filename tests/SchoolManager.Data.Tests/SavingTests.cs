using System.Reflection;
using System.Collections.Concurrent;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>Numbers, history and settings, all inside one transaction.</summary>
public sealed class SavingTests : IDisposable
{
    private static readonly CurrentUser User = CurrentUser.System;

    private readonly TestDatabase _database = new();
    private readonly UnitOfWorkFactory _units;

    public SavingTests()
    {
        using var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
        _units = new UnitOfWorkFactory(_database.Factory, new SystemClock());
    }

    public void Dispose() => _database.Dispose();

    // TEST-033
    [Fact]
    public async Task Two_hundred_saves_from_eight_threads_leave_no_gap_and_no_double()
    {
        var saved = new ConcurrentBag<long>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Factory.StartNew(
            () =>
            {
                for (var document = 0; document < 25; document++)
                {
                    var fail = (thread + document) % 5 == 0;

                    try
                    {
                        Result<long> result;

                        // On a slow disk a thread can wait more than 5 seconds for its turn. It is
                        // then told the data is busy, takes no number, and tries again as a clerk would.
                        do
                        {
                            result = _units.Run(unit =>
                            {
                                var number = unit.Numbers.Next("RECEIPT", "2026-27").Number;
                                unit.History.Add(User, new HistoryEntry("ADD", "receipt", number));

                                if (fail)
                                {
                                    throw new InvalidOperationException("The save failed.");
                                }

                                unit.Commit();
                                return Result.Success(number);
                            });
                        }
                        while (result.Error?.Message == "The data is busy. Please try again.");

                        saved.Add(result.Value);
                    }
                    catch (InvalidOperationException) when (fail)
                    {
                    }
                }
            },
            TaskCreationOptions.LongRunning)));

        Assert.Equal(160, saved.Count);
        Assert.Equal(Enumerable.Range(1, 160).Select(number => (long)number), saved.Order());
        Assert.Null(new HistoryRepository(_database.Factory).FirstBadRow().Value);
    }

    [Fact]
    public void Each_series_and_scope_counts_on_its_own()
    {
        var numbers = Read(unit =>
        {
            var issued = new[]
            {
                unit.Numbers.Next("RECEIPT", "2026-27"), unit.Numbers.Next("RECEIPT", "2026-27"),
                unit.Numbers.Next("RECEIPT", "2027-28"), unit.Numbers.Next("ADMISSION", "ALL"),
            };
            unit.Commit();
            return issued;
        });

        Assert.Equal([new(1, 4), new(2, 4), new(1, 4), new IssuedNumber(1, 4)], numbers);
    }

    [Fact]
    public void Nothing_is_saved_without_commit_and_nothing_can_be_added_after_it()
    {
        _units.Run(unit => Result.Success(unit.Numbers.Next("TC", "ALL")));

        var number = Read(unit =>
        {
            var next = unit.Numbers.Next("TC", "ALL").Number;
            unit.Commit();

            Assert.Throws<InvalidOperationException>(() => unit.Numbers.Next("TC", "ALL"));
            Assert.Throws<InvalidOperationException>(() => unit.History.Add(User, new HistoryEntry("ADD", "x")));
            Assert.Throws<InvalidOperationException>(() => unit.Settings.Set(Settings.ExamPassPercent, 40, User));
            return next;
        });

        Assert.Equal(1, number);
    }

    // TEST-034
    [Theory]
    [InlineData("UPDATE audit_log SET new_json = '{\"name\":\"Other\"}' WHERE id = 2;", 2)]
    [InlineData("UPDATE audit_log SET user_name = 'Someone' WHERE id = 1;", 1)]
    [InlineData("UPDATE audit_log SET reason = '' WHERE id = 3;", 3)]
    [InlineData("DELETE FROM audit_log WHERE id = 2;", 3)]
    public void The_history_check_names_the_first_bad_row(string change, long bad)
    {
        _units.Run(unit =>
        {
            for (var i = 0; i < 3; i++)
            {
                unit.History.Add(User, new HistoryEntry("ADD", "student", i, NewValues: new { name = "आशा" }));
            }

            unit.Commit();
            return Result.Success(true);
        });
        Assert.Null(new HistoryRepository(_database.Factory).FirstBadRow().Value);

        using (var connection = _database.Factory.Open())
        {
            connection.Execute("DROP TRIGGER tr_audit_log_no_update; DROP TRIGGER tr_audit_log_no_delete;");
            connection.Execute(change);
        }

        Assert.Equal(bad, new HistoryRepository(_database.Factory).FirstBadRow().Value);
    }

    // TEST-211 (BUG-051): every name with the word key, code or passcode goes, except four (RULE-42).
    [Fact]
    public void Only_the_four_safe_names_of_keys_and_codes_are_kept()
    {
        var values = new[]
        {
            "WrappedKey", "KeyHex", "NewCode", "OneTimeCode", "passcode",
            "key", "udise_code", "adapter_code", "sort_key",
        }.ToDictionary(name => name, _ => (object)"x");

        _units.Run(unit =>
        {
            unit.History.Add(User, new HistoryEntry("EDIT", "app_user", 2, NewValues: values));
            unit.Commit();
            return Result.Success(true);
        });

        using var connection = _database.Factory.Open();
        Assert.Equal(
            "{\"key\":\"x\",\"udise_code\":\"x\",\"adapter_code\":\"x\",\"sort_key\":\"x\"}",
            connection.ExecuteScalar<string>("SELECT new_json FROM audit_log;"));
    }

    // TEST-210 (BUG-052): the settings, and who may change each, as BUSINESS_RULES.md section 12 lists them.
    [Fact]
    public void Every_setting_and_its_owner_match_the_approved_table()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);

        while (!File.Exists(Path.Combine(folder!.FullName, "SchoolManager.sln")))
        {
            folder = folder.Parent;
        }

        var approved = File.ReadLines(Path.Combine(folder.FullName, "docs", "BUSINESS_RULES.md"))
            .SkipWhile(line => !line.StartsWith("## 12.", StringComparison.Ordinal))
            .SkipWhile(line => !line.StartsWith("| Key |", StringComparison.Ordinal))
            .Skip(2)
            .TakeWhile(line => line.StartsWith('|'))
            .Select(line => line.Split('|').Select(cell => cell.Trim().Trim('`')).ToArray())
            // "Any" is the receipt layout, which is kept for each PC and not here.
            .Where(cells => cells[3] != "Any")
            .Select(cells => $"{cells[1]} {cells[3]}");
        var built = typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => field.GetValue(null)!)
            .Select(setting => (
                Key: (string)setting.GetType().GetProperty("Key")!.GetValue(setting)!,
                Owner: (SettingOwner)setting.GetType().GetProperty("Owner")!.GetValue(setting)!))
            .Select(setting => $"{setting.Key} {(setting.Owner == SettingOwner.Principal ? "P" : "A")}");

        Assert.Equal(approved.Order(StringComparer.Ordinal), built.Order(StringComparer.Ordinal));
    }

    // TEST-210
    [Fact]
    public void No_backups_to_keep_and_paise_in_a_fee_amount_are_refused() =>
        _units.Run(unit =>
        {
            Assert.False(unit.Settings.Set(Settings.BackupKeepDaily, 0, User).IsSuccess);
            Assert.False(unit.Settings.Set(Settings.BackupKeepMonthly, 0, User).IsSuccess);

            foreach (var amount in new[]
            {
                Settings.FineAmountPaise, Settings.FineMaxPaise, Settings.AccountantLimitPaise, Settings.BounceChargePaise,
            })
            {
                Assert.False(unit.Settings.Set(amount, 10050, User).IsSuccess);
                Assert.True(unit.Settings.Set(amount, 10000, User).IsSuccess);
            }

            return Result.Success(true);
        });

    [Fact]
    public void Secrets_never_reach_the_history()
    {
        const string Secret = "do-not-keep";

        _units.Run(unit =>
        {
            unit.History.Add(User, new HistoryEntry(
                "EDIT",
                "app_user",
                2,
                OldValues: new { password_hash = Secret, PIN = Secret, pinHash = Secret, code_hash = Secret },
                NewValues: new
                {
                    Password = Secret,
                    RecoveryKey = Secret,
                    data_key = Secret,
                    licence_key = Secret,
                    reset_code = Secret,
                    code = Secret,
                    inner = new[] { new Dictionary<string, object> { ["new_pin"] = Secret, ["name"] = "आशा" } },
                    udise_code = "0712",
                    key = "fees.split_mode",
                }));
            unit.Commit();
            return Result.Success(true);
        });

        using var connection = _database.Factory.Open();
        var (old, now) = connection.QuerySingle<(string, string)>("SELECT old_json, new_json FROM audit_log;");

        Assert.Equal("{}", old);
        Assert.Equal("{\"inner\":[{\"name\":\"आशा\"}],\"udise_code\":\"0712\",\"key\":\"fees.split_mode\"}", now);
    }

    [Fact]
    public void Every_setting_of_a_new_database_can_be_read()
    {
        _units.Run(unit =>
        {
            var settings = unit.Settings;
            Assert.Equal(SplitMode.PriorityOrder, settings.Get(Settings.SplitMode));
            Assert.Equal(10, settings.Get(Settings.SplitOthersPercent));
            Assert.Equal(FineType.None, settings.Get(Settings.FineType));
            Assert.Equal(0, settings.Get(Settings.FineAmountPaise));
            Assert.Equal(0, settings.Get(Settings.FineGraceDays));
            Assert.Equal(0, settings.Get(Settings.FineMaxPaise));
            Assert.Equal(0, settings.Get(Settings.AccountantLimitPaise));
            Assert.Equal(0, settings.Get(Settings.BounceChargePaise));
            Assert.Equal(MidYearJoiner.FromJoiningMonth, settings.Get(Settings.MidYearJoiner));
            Assert.Equal(SiblingLeaves.KeepToYearEnd, settings.Get(Settings.SiblingLeaves));
            Assert.Null(settings.Get(Settings.FeesStartDate));
            Assert.Equal(10, settings.Get(Settings.AutoLockMinutes));
            Assert.False(settings.Get(Settings.TeacherLogins));
            Assert.Equal(7, settings.Get(Settings.AttendanceEditDays));
            Assert.Equal(new TimeOnly(13, 0), settings.Get(Settings.BackupDailyTime));
            Assert.Equal("", settings.Get(Settings.BackupFolder));
            Assert.Equal(14, settings.Get(Settings.BackupKeepDaily));
            Assert.Equal(12, settings.Get(Settings.BackupKeepMonthly));
            Assert.Equal(7, settings.Get(Settings.UsbReminderDays));
            Assert.Equal([7], settings.Get(Settings.WeeklyOffDays));
            Assert.Equal(33, settings.Get(Settings.ExamPassPercent));
            Assert.False(settings.Get(Settings.ReceiptHindi));
            return Result.Success(true);
        });
    }

    [Fact]
    public void A_setting_is_saved_and_a_value_out_of_range_is_refused()
    {
        _units.Run(unit =>
        {
            var settings = unit.Settings;

            Assert.True(settings.Set(Settings.AutoLockMinutes, 60, User).IsSuccess);
            Assert.False(settings.Set(Settings.AutoLockMinutes, 0, User).IsSuccess);
            Assert.False(settings.Set(Settings.AutoLockMinutes, 61, User).IsSuccess);
            Assert.False(settings.Set(Settings.ExamPassPercent, 101, User).IsSuccess);
            Assert.False(settings.Set(Settings.FineAmountPaise, -1, User).IsSuccess);
            Assert.False(settings.Set(Settings.SplitMode, (SplitMode)9, User).IsSuccess);
            Assert.False(settings.Set(Settings.WeeklyOffDays, [8], User).IsSuccess);
            Assert.False(settings.Set(Settings.WeeklyOffDays, [7, 7], User).IsSuccess);
            Assert.True(settings.Set(Settings.WeeklyOffDays, [6, 7], User).IsSuccess);
            Assert.True(settings.Set(Settings.TeacherLogins, true, User).IsSuccess);
            unit.Commit();
            return Result.Success(true);
        });

        Assert.Equal(60, Read(unit => unit.Settings.Get(Settings.AutoLockMinutes)));
        Assert.Equal([6, 7], Read(unit => unit.Settings.Get(Settings.WeeklyOffDays)));
        Assert.True(Read(unit => unit.Settings.Get(Settings.TeacherLogins)));
    }

    // DEC-32
    [Fact]
    public void The_fees_start_date_is_the_first_of_a_month_and_is_fixed_once_a_fee_exists()
    {
        var december = new DateOnly(2026, 12, 1);

        _units.Run(unit =>
        {
            Assert.False(unit.Settings.Set(Settings.FeesStartDate, new DateOnly(2026, 12, 14), User).IsSuccess);
            Assert.False(unit.Settings.Set(Settings.FeesStartDate, null, User).IsSuccess);
            Assert.True(unit.Settings.Set(Settings.FeesStartDate, december, User).IsSuccess);
            unit.Commit();
            return Result.Success(true);
        });

        using (var connection = _database.Factory.Open())
        {
            connection.Execute(
                """
                INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by)
                VALUES (1, 'A1', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', '2026-12-25T00:00:00Z', 1);
                INSERT INTO charge (student_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by)
                VALUES (1, 1, 'PREVIOUS_DUES', 'Before December', '2026-11-30', 100, '2026-12-25T00:00:00Z', 1);
                """);
        }

        _units.Run(unit =>
        {
            var changed = unit.Settings.Set(Settings.FeesStartDate, new DateOnly(2027, 1, 1), User);

            Assert.Equal(AppErrorKind.Rule, changed.Error?.Kind);
            Assert.True(unit.Settings.Set(Settings.FeesStartDate, december, User).IsSuccess);
            Assert.Equal(december, unit.Settings.Get(Settings.FeesStartDate));
            return Result.Success(true);
        });
    }

    [Fact]
    public void A_newer_database_comes_back_as_a_failed_result_with_its_message()
    {
        using var connection = _database.Factory.Open();
        connection.Execute(
            "INSERT INTO schema_version (version, name, script_sha256, app_version, applied_at) "
            + "VALUES (2, 'later', 'x', '2', 'now');");

        var result = DatabaseGuard.Run(() =>
        {
            new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
            return Result.Success(true);
        });

        Assert.Equal("This data was saved by a newer version. Please update the app.", result.Error?.Message);
        Assert.Equal(AppErrorKind.Outside, result.Error?.Kind);
    }

    // TEST-195
    [Fact]
    public void A_full_disk_undoes_the_whole_save()
    {
        Save(unit => unit.History.Add(User, new HistoryEntry("ADD", "old")));
        var before = Snapshot();

        var result = _units.Run(unit =>
        {
            var work = (UnitOfWork)unit;
            unit.Numbers.Next("EXPENSE", "2026-27");
            unit.History.Add(User, new HistoryEntry("ADD", "new"));
            var pages = work.Connection.ExecuteScalar<long>("PRAGMA page_count;", transaction: work.Transaction);
            work.Connection.Execute($"PRAGMA max_page_count = {pages};", transaction: work.Transaction);
            unit.History.Add(User, new HistoryEntry("ADD", "large", Reason: new string('x', 200_000)));
            unit.Commit();
            return Result.Success(true);
        });

        Assert.Equal("The disk is full, so this change was not saved. Free some space, then try again.", result.Error?.Message);
        Assert.Equal(13, result.Error?.Code);
        Assert.Equal(before, Snapshot());
    }

    private void Save(Action<IUnitOfWork> work) => _units.Run(unit =>
    {
        work(unit);
        unit.Commit();
        return Result.Success(true);
    });

    private T Read<T>(Func<IUnitOfWork, T> work) => _units.Run(unit => Result.Success(work(unit))).Value;

    private string Snapshot()
    {
        using var connection = _database.Factory.Open();

        return string.Join(
            "\n",
            connection.Query<string>(
                "SELECT id || entity || row_hash FROM audit_log UNION ALL SELECT series || next_number FROM number_series;"));
    }
}
