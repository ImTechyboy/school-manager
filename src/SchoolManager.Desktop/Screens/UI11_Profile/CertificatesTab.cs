using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>The certificates of one student (UI-34's Issued list, in the profile), with Print duplicate and Cancel.</summary>
internal sealed class CertificatesTab : UserControl
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly long _studentId;
    private readonly Action<Button, IssuedCertificate>? _cancel;
    private readonly StackPanel _lines = new();
    private bool _printing;
    private readonly MessageBar _message = new() { KeepsInView = true, Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };

    /// <param name="issue">Null for a role that may not issue certificates.</param>
    /// <param name="cancel">Null for a role that may not cancel them.</param>
    public CertificatesTab(
        StudentParts parts, CurrentUser user, long studentId, Action<Button>? issue, Action<Button, IssuedCertificate>? cancel)
    {
        ArgumentNullException.ThrowIfNull(parts);
        _parts = parts;
        _user = user;
        _studentId = studentId;
        _cancel = cancel;
        Focusable = false;
        var page = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };

        // At least 560 wide where there is room for it, and no wider than the room (Issue 253).
        SizeChanged += (_, e) => page.MinWidth = Math.Min(560, e.NewSize.Width);
        page.Children.Add(_message);

        if (issue is not null)
        {
            Button? button = null;
            button = FormParts.Button("Issue a certificate", "SecondButton", () => issue(button!));
            button.Name = "IssueCertificate";
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 0, 12);
            page.Children.Add(button);
        }

        page.Children.Add(_lines);
        Content = page;
        Loaded += async (_, _) => await ShowAsync();
    }

    private async Task ShowAsync()
    {
        var read = await new ReadCertificatesAction(_parts.Certificates!).RunAsync(_user, _studentId);
        _lines.Children.Clear();

        if (!read.IsSuccess)
        {
            _message.Kind = MessageKind.Problem;
            _message.Text = read.Error!.Message;
            return;
        }

        if (read.Value.Count == 0)
        {
            _lines.Children.Add(FormParts.Text("No certificates have been issued to this student.", below: 12));
        }

        foreach (var certificate in read.Value)
        {
            _lines.Children.Add(Line(certificate));
        }
    }

    private Border Line(IssuedCertificate certificate)
    {
        var print = certificate.Print;
        var buttons = FormParts.Row();
        buttons.VerticalAlignment = VerticalAlignment.Center;

        if (!certificate.IsCancelled)
        {
            var duplicate = FormParts.Button("Print duplicate", "SecondButton", async () => await PrintAsync(certificate));
            duplicate.Margin = new Thickness(16, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(duplicate, $"Print duplicate of {print.Number}");
            buttons.Children.Add(duplicate);

            if (_cancel is not null)
            {
                Button? cancel = null;
                cancel = FormParts.Button("Cancel", "QuietButton", () => _cancel(cancel!, certificate));
                cancel.Margin = new Thickness(8, 0, 0, 0);
                System.Windows.Automation.AutomationProperties.SetName(cancel, $"Cancel certificate {print.Number}");
                buttons.Children.Add(cancel);
            }
        }

        var words = new StackPanel();
        words.Children.Add(FormParts.Text($"{CertificateWords.Of(print.Kind)}  ·  {print.Number}"));
        var detail = $"Issued on {IndianFormat.Date(print.IssuedOn)}"
            + (print.LeftOn is { } left ? $"  ·  Last day {IndianFormat.Date(left)}" : string.Empty)
            + (certificate.IsCancelled ? $"  ·  Cancelled: {certificate.CancelReason}" : string.Empty);
        words.Children.Add(FormParts.Text(detail, "Label"));
        var row = new BesideOrBelow(words, buttons) { WordsLeast = 160 };
        var line = new Border
        {
            Child = row, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), MaxWidth = 800,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        line.SetResourceReference(Border.BackgroundProperty, "Surface");
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        return line;
    }

    private async Task PrintAsync(IssuedCertificate certificate)
    {
        // Two presses print one paper (BUG-402).
        if (_printing)
        {
            return;
        }

        _printing = true;

        try
        {
            await PrintOnceAsync(certificate);
        }
        finally
        {
            _printing = false;
        }
    }

    private async Task PrintOnceAsync(IssuedCertificate certificate)
    {
        var printed = await new PrintCertificateAction(_parts.Certificates!, _parts.Pc!, _parts.CertificatePaper!)
            .RunAsync(_user, certificate.Print, duplicate: true);
        var worked = printed is { IsSuccess: true, Value.Printed: true };
        _message.Kind = worked ? MessageKind.Success : MessageKind.Problem;
        _message.Text = worked
            ? $"Duplicate of {certificate.Print.Number} was sent to the printer."
            : printed.IsSuccess ? printed.Value.Message : printed.Error!.Message;
    }
}
