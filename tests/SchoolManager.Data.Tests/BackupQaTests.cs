using System.IO.Compression;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-012 (BUG-056 to BUG-064).</summary>
public sealed class BackupQaTests : IDisposable
{
    private static readonly CurrentUser User = CurrentUser.System;

    private readonly TestPc _pc = new("Sunrise School");

    public void Dispose() => _pc.Dispose();

    // BUG-056: every byte of the two small text files is changed in turn. The password still unlocks
    // the backup, so only a check of the files themselves can find the damage.
    [Theory]
    [InlineData("keys.json")]
    [InlineData("about.json")]
    public void A_damaged_byte_in_a_small_file_is_refused(string name)
    {
        var made = _pc.BackUp().Value;
        var good = File.ReadAllBytes(made.Path);
        var (start, length) = Place(good, name);
        var bad = Path.Combine(_pc.Root, "bad.smbackup");
        var text = TextOf(made.Path, name);
        var accepted = new List<int>();

        for (var i = 0; i < length; i += name == "about.json" ? 3 : 11)
        {
            var bytes = (byte[])good.Clone();
            bytes[start + i] ^= 0x01;
            File.WriteAllBytes(bad, bytes);
            var result = _pc.Reader().Open(bad, TestPc.Password, User);

            if (result.IsSuccess)
            {
                result.Value.Dispose();

                // A few bits of a zip mean nothing. Only a changed text matters.
                if (TextOf(bad, name) != text)
                {
                    accepted.Add(i);
                }
            }
        }

        Assert.Empty(accepted);
    }

    // BUG-056
    [Fact]
    public void A_restore_never_replaces_a_good_Recovery_Key_copy_with_a_damaged_one()
    {
        var made = _pc.BackUp().Value;
        EditRecoveryCopy(made.Path);

        var opened = _pc.Reader().Open(made.Path, TestPc.Password, User);

        if (opened.IsSuccess)
        {
            using (opened.Value)
            {
                _pc.Reader().Restore(opened.Value, User);
            }
        }

        using var key = _pc.Keys.OpenWithRecoveryKey(_pc.RecoveryKey.PrintedForm);
        Assert.Null(_pc.BackUp().Error?.Message);
    }

    // BUG-058: the restore fails and the old files cannot be put back yet, as when a virus scanner holds one.
    [Fact]
    public void A_restore_that_could_not_be_undone_does_not_say_that_nothing_changed()
    {
        if (Environment.UserName == "root")
        {
            Assert.Skip("Folder permissions do not stop root.");
        }

        var made = _pc.BackUp().Value;
        _pc.Execute("UPDATE school_profile SET name = 'New name';");
        IDisposable? held = null;
        var reader = _pc.Reader(afterStep: step =>
        {
            if (step == RestoreStep.Recorded)
            {
                held = new HeldData(_pc.DatabasePath);
                throw new IOException("Stopped here.");
            }
        });
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;
        Result result;

        try
        {
            result = reader.Restore(opened, User);
        }
        finally
        {
            held?.Dispose();
        }

        // The old backup is in use here, not the school's current data.
        Assert.Equal("Sunrise School", _pc.Read<string>("SELECT name FROM school_profile;"));
        Assert.Equal(
            "The last restore did not finish, and your earlier data could not be put back yet. Do not delete any files. "
                + "Restart the PC and open School Manager again. If this keeps happening, ask for help.",
            result.Error?.Message);
    }

    // BUG-062: a backup that is reported as good must also open.
    [Fact]
    public void A_backup_reported_as_good_can_be_opened()
    {
        _pc.Execute("PRAGMA foreign_keys = OFF; UPDATE school_profile SET created_by = 999;");
        var made = _pc.BackUp();

        if (made.IsSuccess)
        {
            var opened = _pc.Reader().Open(made.Value.Path, TestPc.Password, User);
            Assert.Null(opened.Error?.Message);
            opened.Value.Dispose();
        }
    }

    // BUG-064: the copy is checked before it counts. This row breaks a rule of its table.
    [Fact]
    public void A_backup_that_fails_its_check_is_not_kept()
    {
        _pc.Execute("PRAGMA ignore_check_constraints = ON; INSERT INTO backup_log (kind, file_path, succeeded, at, user_id) "
            + "VALUES ('WRONG', 'x', 1, '2026-12-25T09:00:00Z', 1);");

        Assert.False(_pc.BackUp().IsSuccess);
        Assert.Empty(Directory.GetFiles(_pc.BackupFolder));
    }

    // BUG-064
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Another_Windows_users_copy_is_removed_only_if_the_key_changes(bool sameSchool)
    {
        using var hill = new TestPc("Hill School");
        var made = (sameSchool ? _pc : hill).BackUp().Value;
        var other = Path.Combine(_pc.KeysFolder, "windows-other.json");
        File.Copy(Path.Combine(_pc.KeysFolder, "windows-tester.json"), other);
        var reader = _pc.Reader();
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        Assert.Null(reader.Restore(opened, User).Error?.Message);
        Assert.Equal(sameSchool, File.Exists(other));
    }

    // BUG-064
    [Fact]
    public void A_failed_restore_is_recorded()
    {
        var made = _pc.BackUp().Value;
        var reader = _pc.Reader(afterStep: step =>
        {
            if (step == RestoreStep.KeysInPlace)
            {
                throw new IOException("Stopped here.");
            }
        });
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        Assert.False(reader.Restore(opened, User).IsSuccess);
        Assert.Equal("RESTORE|0", _pc.Read<string>("SELECT kind || '|' || succeeded FROM backup_log ORDER BY id DESC LIMIT 1;"));
    }

    // BUG-064: a principal added after the backup was made is not in the restored data.
    [Fact]
    public void Someone_the_backup_does_not_know_can_restore_it()
    {
        var made = _pc.BackUp().Value;
        _pc.Execute("CREATE TEMP TABLE t AS SELECT * FROM app_user WHERE id = 1; "
            + "UPDATE t SET id = 77, username = 'new', display_name = 'New Principal'; INSERT INTO app_user SELECT * FROM t;");
        var user = new CurrentUser(77, "New Principal", SchoolManager.Application.Security.Role.Principal);
        var reader = _pc.Reader();
        using var opened = reader.Open(made.Path, TestPc.Password, user).Value;

        Assert.Null(reader.Restore(opened, user).Error?.Message);
        Assert.Equal(1, _pc.Read<long>("SELECT user_id FROM backup_log ORDER BY id DESC LIMIT 1;"));
    }

    // BUG-066: a broken link between tables is found when the backup is made.
    [Fact]
    public void A_backup_with_a_broken_link_is_not_kept()
    {
        _pc.Execute("PRAGMA foreign_keys = OFF; UPDATE school_profile SET created_by = 999;");

        Assert.False(_pc.BackUp().IsSuccess);
        Assert.Empty(Directory.GetFiles(_pc.BackupFolder));
    }

    // BUG-066: the restored data's side files go before the old database comes back. The other way
    // round, a stopped undo could leave the wrong side file beside the old database.
    [Fact]
    public void The_undo_removes_the_side_files_before_it_puts_the_database_back()
    {
        var made = _pc.BackUp().Value;
        var reader = _pc.Reader(afterStep: step =>
        {
            if (step == RestoreStep.Recorded)
            {
                // A folder with this name cannot be removed as a file.
                Directory.CreateDirectory(_pc.DatabasePath + "-wal");
                throw new IOException("Stopped here.");
            }
        });
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        Assert.True(reader.Restore(opened, User).Error?.MustClose);
        Assert.True(File.Exists(_pc.DatabasePath + ".before-restore"));
    }

    private static (int Start, int Length) Place(byte[] zip, string name)
    {
        // The last use of the name is in the list at the end of the zip. Its header is 46 bytes before.
        var header = zip.AsSpan().LastIndexOf(System.Text.Encoding.ASCII.GetBytes(name)) - 46;
        var local = BitConverter.ToInt32(zip, header + 42);
        var start = local + 30 + BitConverter.ToUInt16(zip, local + 26) + BitConverter.ToUInt16(zip, local + 28);

        return (start, BitConverter.ToInt32(zip, header + 20));
    }

    private static string TextOf(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static void EditRecoveryCopy(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = zip.GetEntry("keys.json")!;
        string text;

        using (var reader = new StreamReader(entry.Open()))
        {
            text = reader.ReadToEnd();
        }

        entry.Delete();
        var at = text.IndexOf("\"recovery\":", StringComparison.Ordinal);
        using var writer = new StreamWriter(zip.CreateEntry("keys.json").Open());
        writer.Write(text[..at] + text[at..].Replace("600000", "600001", StringComparison.Ordinal));
    }

    // While this is held, school.db can be read but not replaced.
    private sealed class HeldData : IDisposable
    {
        private readonly string _folder;
        private readonly FileStream? _file;

        public HeldData(string database)
        {
            _folder = Path.GetDirectoryName(database)!;

            if (OperatingSystem.IsWindows())
            {
                _file = new FileStream(database, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            }
            else
            {
                File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }
        }

        public void Dispose()
        {
            _file?.Dispose();

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }
}
