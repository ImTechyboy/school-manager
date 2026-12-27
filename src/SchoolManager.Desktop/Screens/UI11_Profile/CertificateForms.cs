using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>The words of the three kinds, as the page shows them.</summary>
internal static class CertificateWords
{
    public const string Transfer = "Transfer Certificate";
    public const string Bonafide = "Bonafide certificate";
    public const string Character = "Character certificate";

    public static string Of(CertificateKind kind) => kind switch
    {
        CertificateKind.Transfer => Transfer,
        CertificateKind.Bonafide => Bonafide,
        _ => Character,
    };

    public static CertificateKind KindOf(string words) => words switch
    {
        Transfer => CertificateKind.Transfer,
        Bonafide => CertificateKind.Bonafide,
        _ => CertificateKind.Character,
    };
}

/// <summary>
/// Issue a certificate (UI-34): the kind, and the details it needs. A Transfer Certificate also marks the student
/// as left. If the student owes fees, only the principal can go on, with a reason (RULE-14). The certificate is
/// printed when it is saved, and every later print says DUPLICATE (RULE-37).
/// </summary>
public sealed class IssueCertificateForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly ComboBox _kind;
    private readonly DatePicker _day;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly TextBox _conduct = FormParts.Box("Good", longest: 100);
    private readonly TextBox _duesReason = FormParts.Box(longest: 200);
    private readonly TextBlock _owes = FormParts.Text(string.Empty, "Label", 8);
    private readonly FieldLabel _kindField;
    private readonly FieldLabel _dayField;
    private readonly FieldLabel _reasonField;
    private readonly FieldLabel _conductField;
    private readonly FieldLabel _duesField;
    private readonly CertificateStudent? _read;
    private string _done = "The certificate was issued.";

    public IssueCertificateForm(StudentParts parts, CurrentUser user, StudentProfile student)
        : base("Issue a certificate", "Issue and print")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        _read = parts.Certificates!.ReadStudent(student.Id, user) is { IsSuccess: true } read ? read.Value : null;

        var active = student.Status == StudentStatus.Active;
        var kinds = new List<object>();

        if (_read?.LiveTransfer is null)
        {
            kinds.Add(CertificateWords.Transfer);
        }

        if (active)
        {
            kinds.Add(CertificateWords.Bonafide);
        }

        kinds.Add(CertificateWords.Character);
        _kind = FormParts.List(kinds, kinds[0]);
        _kind.Name = "CertificateKind";
        _day = FormParts.Date(active ? parts.Clock.Today : student.LeftOn);
        _day.Name = "CertificateLeavingDate";
        _day.IsEnabled = active;
        _reason.Name = "CertificateReason";
        _conduct.Name = "CertificateConduct";
        _duesReason.Name = "CertificateDuesReason";

        if (_read?.LiveTransfer is { } live)
        {
            Fields.Children.Add(FormParts.Text(CertificateRules.HasLiveTransfer(live), "Label", 8));
        }

        _kindField = Add("Kind", _kind);
        Fields.Children.Add(_owes);
        _dayField = Add("Last day in this school", _day, WrongDay);
        _reasonField = Add("Reason for leaving", _reason, WrongReason, optional: false);
        _conductField = Add("Conduct", _conduct, () => IsBonafide ? null : Missing(_conduct.Text, CertificateRules.NeedsConduct));
        _duesField = Add("Reason for letting it go on", _duesReason, WrongDuesReason);
        _kind.SelectionChanged += (_, _) => Show();
        Show();
        Opened();
    }

    public override string DoneText => _done;

    private CertificateKind Kind => CertificateWords.KindOf((string)_kind.SelectedItem);

    private bool IsTransfer => Kind == CertificateKind.Transfer;

    private bool IsBonafide => Kind == CertificateKind.Bonafide;

    private bool Owes => IsTransfer && _read is { DuesPaise: > 0 };

    private bool MayAllow => RolePermissions.For(_user.Role, CertificateRules.AllowDues) != Grant.No;

    public override async Task<Result> SaveAsync()
    {
        var request = new IssueCertificate(
            _student.Id, _student.RowVersion, Kind, IsTransfer ? DayOf(_day) : null,
            IsBonafide && _reason.Text.Length == 0 ? null : _reason.Text, IsBonafide ? null : _conduct.Text,
            Owes ? _duesReason.Text : null);
        var issued = await new IssueCertificateAction(_parts.Certificates!).RunAsync(_user, request);

        if (!issued.IsSuccess)
        {
            return Result.Failure(issued.Error!);
        }

        // The first print is the original. If it fails, the certificate is saved all the same, and the tab can print it again.
        var printed = await new PrintCertificateAction(_parts.Certificates!, _parts.Pc!, _parts.CertificatePaper!)
            .RunAsync(_user, issued.Value.Print, duplicate: false);
        _done = printed is { IsSuccess: true, Value.Printed: true }
            ? $"Certificate {issued.Value.Print.Number} was issued and sent to the printer."
            : $"Certificate {issued.Value.Print.Number} was issued, but it was not printed: "
                + $"{(printed.IsSuccess ? printed.Value.Message : printed.Error!.Message)} "
                + "Print duplicate on the Certificates tab prints it again, marked as a duplicate.";
        return Result.Success();
    }

    protected override string Snapshot() => $"{_kind.SelectedItem}|{_day.SelectedDate}|{_reason.Text}|{_conduct.Text}|{_duesReason.Text}";

    protected override FieldLabel? FieldFor(string message) =>
        message == CertificateRules.NeedsLeavingDate ? _dayField
        : message == CertificateRules.NeedsReason ? _reasonField
        : message == CertificateRules.NeedsConduct ? _conductField
        : message.Contains(" owes ", StringComparison.Ordinal) || message == CertificateRules.OnlyPrincipal ? _duesField
        : null;

    // Only what the chosen kind needs is shown.
    private void Show()
    {
        _dayField.Visibility = IsTransfer ? Visibility.Visible : Visibility.Collapsed;
        _reasonField.Label = IsTransfer ? "Reason for leaving" : "What it is for";
        _reasonField.IsOptional = IsBonafide;
        _reasonField.Visibility = IsTransfer || IsBonafide ? Visibility.Visible : Visibility.Collapsed;
        _conductField.Visibility = IsBonafide ? Visibility.Collapsed : Visibility.Visible;
        _duesField.Visibility = Owes && MayAllow ? Visibility.Visible : Visibility.Collapsed;
        _owes.Visibility = Owes ? Visibility.Visible : Visibility.Collapsed;
        _owes.Text = Owes
            ? CertificateRules.DuesRefusal(_user, _student.Student.FullName, _read!.DuesPaise, null) ?? string.Empty
            : string.Empty;
    }

    private string? WrongDay() => !IsTransfer || !_day.IsEnabled ? null
        : DayOf(_day) is null ? CertificateRules.NeedsLeavingDate
        : DayOf(_day) > _parts.Clock.Today ? "The leaving date cannot be in the future."
        : null;

    private string? WrongReason() => IsTransfer ? Missing(_reason.Text, CertificateRules.NeedsReason) : null;

    private string? WrongDuesReason() => Owes && MayAllow ? Missing(_duesReason.Text, CertificateRules.NoDuesReason) : null;
}

/// <summary>Cancel a certificate with a reason. Its number is never used again, and a student who left is not taken back.</summary>
public sealed class CancelCertificateForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly IssuedCertificate _certificate;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;

    public CancelCertificateForm(StudentParts parts, CurrentUser user, IssuedCertificate certificate)
        : base("Cancel certificate", "Cancel certificate")
    {
        ArgumentNullException.ThrowIfNull(certificate);
        _parts = parts;
        _user = user;
        _certificate = certificate;
        _reason.Name = "CancelCertificateReason";
        Fields.Children.Add(FormParts.Text(
            $"{CertificateWords.Of(certificate.Print.Kind)} {certificate.Print.Number}. Its number is not used again.", below: 8));

        if (certificate.Print.Kind == CertificateKind.Transfer)
        {
            Fields.Children.Add(FormParts.Text(
                "The student stays marked as left. To bring the student back, use Take back.", "Label", 12));
        }

        _reasonField = Add("Reason", _reason, () => Missing(_reason.Text, CertificateRules.NoCancelReason));
        Opened();
    }

    public override string DoneText => $"Certificate {_certificate.Print.Number} was cancelled.";

    public override async Task<Result> SaveAsync()
    {
        var done = await new CancelCertificateAction(_parts.Certificates!).RunAsync(_user, _certificate.Id, _reason.Text);

        return done.IsSuccess ? Result.Success() : Result.Failure(done.Error!);
    }

    protected override string Snapshot() => _reason.Text;

    protected override FieldLabel? FieldFor(string message) => message == CertificateRules.NoCancelReason ? _reasonField : null;
}
