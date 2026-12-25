using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TEST-046: only a principal can approve.</summary>
public sealed class PrincipalApprovalTests
{
    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.Accountant, false)]
    [InlineData(Role.AdmissionClerk, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    [InlineData(Role.System, false)]
    public async Task Only_a_principal_is_accepted(Role role, bool accepted)
    {
        var result = await Run(new Passwords(role), "anita", "secret-123", " Fee waived ");

        Assert.Equal(accepted, result.IsSuccess);

        if (accepted)
        {
            Assert.Equal(role, result.Value.By.Role);
            Assert.Equal("Fee waived", result.Value.Reason);
        }
        else
        {
            Assert.Equal(PrincipalApproval.NotPrincipal, result.Error!.Message);
        }
    }

    [Fact]
    public async Task A_wrong_password_is_refused_with_the_login_message()
    {
        var result = await Run(new Passwords(Role.Principal), "anita", "wrong", "Fee waived");

        Assert.Equal(PrincipalApproval.WrongLogin, result.Error!.Message);
    }

    [Theory]
    [InlineData("anita", "secret-123", " ", PrincipalApproval.NoReason)]
    [InlineData(" ", "secret-123", "Fee waived", PrincipalApproval.WrongLogin)]
    [InlineData("anita", "", "Fee waived", PrincipalApproval.WrongLogin)]
    // BUG-059: with more than one box empty, the message is about the first.
    [InlineData(" ", "secret-123", " ", PrincipalApproval.WrongLogin)]
    [InlineData("anita", "", " ", PrincipalApproval.WrongLogin)]
    public async Task An_empty_box_is_refused_without_counting_a_try(string user, string password, string reason, string message)
    {
        var passwords = new Passwords(Role.Principal);

        var result = await Run(passwords, user, password, reason);

        Assert.Equal(message, result.Error!.Message);
        Assert.Equal(0, passwords.Tries);
    }

    private static Task<Result<Approval>> Run(Passwords passwords, string user, string password, string reason) =>
        new PrincipalApproval(passwords).CheckAsync(user, password, reason, TestContext.Current.CancellationToken);

    private sealed class Passwords(Role role) : IPasswordCheck
    {
        public int Tries { get; private set; }

        public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel)
        {
            Tries++;

            return Task.FromResult(password == "secret-123"
                ? Result.Success(new CurrentUser(7, username, role))
                : Result.Failure<CurrentUser>(new AppError(AppErrorKind.Input, PrincipalApproval.WrongLogin)));
        }
    }
}
