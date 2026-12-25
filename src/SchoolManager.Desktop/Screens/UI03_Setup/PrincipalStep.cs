using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI42_Settings;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>Step 4: the principal's login. They are logged in with it at once, for the steps after it.</summary>
public sealed class PrincipalStep : SettingsSection
{
    private readonly IUnitOfWorkFactory _work;
    private readonly LoginService _login;
    private readonly TextBox _name = Box(100);
    private readonly TextBox _username = Box(50);
    private readonly SecretField _password = new() { Label = "Password" };
    private readonly SecretField _pin = new() { Label = "PIN", MaxLength = 6 };
    private bool _isThere;

    /// <param name="isThere">The principal was added earlier, so there is nothing to fill in.</param>
    public PrincipalStep(IUnitOfWorkFactory work, LoginService login, bool isThere)
    {
        _work = work;
        _login = login;
        _isThere = isThere;
        _name.Name = "PrincipalName";
        _username.Name = "PrincipalUsername";
        _password.Name = "PrincipalPassword";
        _pin.Name = "PrincipalPin";

        if (isThere)
        {
            Fields.Children.Add(Text(
                "✓ The principal's login is made. It can be changed later in Settings, under Users.", "Body"));
            return;
        }

        Fields.Children.Add(Text(
            "The principal can do everything in School Manager. Logins for other staff are added later."));
        Fields.Children.Add(Row(Field("Principal's name", _name, 360)));
        Fields.Children.Add(Row(Field("Username, to log in with", _username, 360)));
        Fields.Children.Add(Row(Field("Password (8 characters or more)", _password, 360)));
        Fields.Children.Add(Row(Field("PIN (4 to 6 digits), to unlock the screen", _pin, 360)));
    }

    /// <summary>The principal, once they are added here.</summary>
    public Session? Session { get; private set; }

    protected override Task<Result> ReadAsync() => Task.FromResult(Result.Success());

    protected override async Task<Result?> WriteAsync()
    {
        var (username, password) = (_username.Text, _password.Value);

        if (!_isThere)
        {
            var added = await new AddFirstPrincipalAction(_work)
                .RunAsync(Setup.FirstUser, _name.Text, username, password, _pin.Value);

            if (!added.IsSuccess)
            {
                return added;
            }

            _isThere = true;
        }
        else if (Session is not null || password.Length == 0)
        {
            return Result.Success();
        }

        var session = await Task.Run(() => _login.LogIn(username, password));

        if (session.IsSuccess)
        {
            Session = session.Value;
            _password.Clear();
            _pin.Clear();
        }

        return session;
    }

    protected override string Snapshot() =>
        string.Join('\u001f', _name.Text, _username.Text, _password.Value, _pin.Value);
}
