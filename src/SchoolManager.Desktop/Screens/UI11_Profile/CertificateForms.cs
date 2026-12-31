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
    private readonly TextBox _reason = FormParts.Box(longest: CertificateRules.LongestText);
    private readonly TextBox _conduct = FormParts.Box("Good", longest: CertificateRules.LongestText);
    private readonly TextBox _duesReason = FormParts.Box(longest: 200);
    private readonly TextBlock _owes = FormParts.Text(string.Empty, "Label", 8);
    private readonly FieldLabel _kindField;
    private readonly FieldLabel _dayField;
    private readonly FieldLabel _reasonField;
    private readonly FieldLabel _conductField;
    private readonly FieldLabel _duesField;
    private CertificateStudent? _read;
    private string? _duesMessage;
    private string _done = "The certificate was issued.";

    /// <param name="read">What the store says about the student, if the page has read it already (off the screen's thread).</param>
    public IssueCertificateForm(StudentParts parts, CurrentUser user, StudentProfile student, Result<CertificateStudent>? read = null)
        : base("Issue a certificate", "Issue and print")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        var told = read ?? parts.Certificates!.ReadStudent(student.Id, user);
        _read = told.IsSuccess ? told.Value : null;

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

        // A student who has left has a reason on record. The paper says the same (BUG-406).
        if (!active && student.LeftReason is { Length: > 0 } recorded)
        {
            _reason.Text = recorded.Length > CertificateRules.LongestText ? recorded[..CertificateRules.LongestText] : recorded;
            _reason.IsReadOnly = true;
        }

        _conduct.Name = "CertificateConduct";
        _duesReason.Name = "CertificateDuesReason";

        if (!told.IsSuccess)
        {
            // The fees could not be read. The store counts them again on saving, and it refuses if they are owed.
            Fields.Children.Add(FormParts.Text($"{told.Error!.Message} The fees owed could not be checked now.", "Label", 8));
        }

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

    /// <summary>A Transfer Certificate with fees owed can only go on with the principal's reason, so for anyone else the button is off (the line above says why).</summary>
    public override string? CannotSave => Owes && !MayAllow ? _owes.Text : null;

    private CertificateKind Kind => CertificateWords.KindOf((string)_kind.SelectedItem);

    private bool IsTransfer => Kind == CertificateKind.Transfer;

    private bool IsBonafide => Kind == CertificateKind.Bonafide;

    private bool Owes => IsTransfer && (_read is { DuesPaise: > 0 } || _duesMessage is not null);

    private bool MayAllow => RolePermissions.For(_user.Role, CertificateRules.AllowDues) != Grant.No;

    public override async Task<Result> SaveAsync()
    {
        var request = new IssueCertificate(
            _student.Id, _student.RowVersion, Kind, IsTransfer ? DayOf(_day) : null,
            IsBonafide && _reason.Text.Length == 0 ? null : _reason.Text, IsBonafide ? null : _conduct.Text,
            Owes ? _duesReason.Text : null);
        var issued = await new IssueCertificateAction(_parts.Certificates!, _parts.Clock, _parts.CertificateFit).RunAsync(_user, request);

        if (!issued.IsSuccess)
        {
            // Fees can have fallen due since the page was read: read them again, so that the principal gets the reason box (BUG-394).
            if (issued.Error!.Message.Contains(" owes ", StringComparison.Ordinal))
            {
                var again = await Task.Run(() => _parts.Certificates!.ReadStudent(_student.Id, _user));
                _read = again.IsSuccess ? again.Value : _read;
                _duesMessage = issued.Error.Message;
                Show();

                // The refusal is shown once: above the form for a clerk, at the reason box for the principal.
                _owes.Visibility = Visibility.Collapsed;

                // The preview follows: the dues are now "Not paid" (BUG-428).
                Typed();
            }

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
        : (message.Contains(" owes ", StringComparison.Ordinal) || message == CertificateRules.OnlyPrincipal) && _duesField.Visibility == Visibility.Visible ? _duesField
        : null;

    /// <summary>What the paper will say, as lines, for the preview of UI-34.</summary>
    public IReadOnlyList<string> PreviewLines()
    {
        var name = _student.Student.FullName;
        var lines = new List<string> { CertificateWords.Of(Kind).ToUpperInvariant(), string.Empty };
        lines.Add($"Name: {name}");
        lines.Add($"Admission no.: {_student.AdmissionNo}");
        lines.Add($"Class: {_student.Place?.ClassName ?? "-"}");
        lines.Add($"Date of birth: {(_student.Student.DateOfBirth is { } born ? IndianFormat.Date(born) : "-")}");

        foreach (var parent in _student.Parents.Where(one => !string.IsNullOrWhiteSpace(one.Name)))
        {
            lines.Add($"{parent.Relation}: {parent.Name}");
        }


        if (IsTransfer)
        {
            lines.Add($"Last day in this school: {(DayOf(_day) is { } day ? IndianFormat.Date(day) : "-")}");
            lines.Add($"Reason for leaving: {Or(_reason.Text)}");
            lines.Add($"Dues: {(_read is null ? "not known" : Owes ? "Not paid" : "Paid")}");
        }
        else if (IsBonafide && _reason.Text.Trim().Length > 0)
        {
            lines.Add($"Given for: {_reason.Text.Trim()}");
        }

        if (!IsBonafide)
        {
            lines.Add($"Conduct: {Or(_conduct.Text)}");
        }

        return lines;
    }

    private static string Or(string text) => text.Trim().Length == 0 ? "-" : text.Trim();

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
        _owes.Text = !Owes ? string.Empty
            : _read is { DuesPaise: > 0 } ? CertificateRules.DuesRefusal(_user, _student.Student.FullName, _read.DuesPaise, null) ?? string.Empty
            : _duesMessage ?? string.Empty;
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
