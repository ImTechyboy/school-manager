using SchoolManager.Application.Security;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-017 part 1 (BUG-076).</summary>
public sealed class LoginGapTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private long PrincipalId() => _school.Login.LogIn("principal", "test-principal-1").Value.User.Id;

    [Fact]
    public async Task An_approval_clears_the_wrong_passwords_but_not_the_wrong_PINs()
    {
        var id = PrincipalId();
        for (var i = 0; i < 5; i++)
        {
            _school.Login.CheckPin(id, "0000");
        }

        _school.Login.LogIn("principal", "wrong password");
        Assert.True((await _school.Login.CheckAsync("principal", "test-principal-1", TestContext.Current.CancellationToken)).IsSuccess);
        Assert.Equal(LoginService.EnterPassword, _school.Login.CheckPin(id, "1111").Error!.Message);
        Assert.Equal(0, _school.Read<long>("SELECT failed_password_count FROM app_user WHERE username = 'principal';"));
    }

    [Fact]
    public void A_user_switched_off_while_logged_in_cannot_use_the_PIN_or_choose_a_password()
    {
        var id = PrincipalId();
        var first = _school.Login.LogIn("accountant", "test-accountant-1").Value;
        _school.Execute("UPDATE app_user SET is_active = 0 WHERE username IN ('principal', 'accountant');");
        Assert.False(_school.Login.CheckPin(id, "1111").IsSuccess);
        Assert.False(_school.Login.ChooseSecrets(first, "my own word", "1234").IsSuccess);
    }

    [Fact]
    public void System_can_never_log_in_even_with_a_password()
    {
        _school.Execute("UPDATE app_user SET password_hash = (SELECT password_hash FROM app_user WHERE username = 'principal') WHERE id = 1;");
        Assert.False(_school.Login.LogIn(_school.Read<string>("SELECT username FROM app_user WHERE id = 1;"), "test-principal-1").IsSuccess);
    }

    [Fact]
    public void A_reset_is_in_the_history_and_marks_the_old_code_as_used()
    {
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock).Reset("principal", _school.Made.ResetCode, "a new password").IsSuccess);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'PASSWORD_RESET';"));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM recovery_code WHERE used_at IS NOT NULL;"));
    }

    [Fact]
    public void Missing_data_after_a_right_answer_is_not_called_damaged()
    {
        File.Move(_school.DatabasePath, _school.DatabasePath + ".away");
        using var steps = new DataUnlocker(_school.DatabasePath, _school.Keys);
        Assert.Equal(UnlockState.Problem, new UnlockData(steps).Unlock(_school.Made.BackupPassword).State);
    }
}
