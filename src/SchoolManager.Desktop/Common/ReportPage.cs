using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The Report pattern (UI_GUIDE.md section 7): choices on the left, a white preview on the right,
/// then Print, PDF and Excel.
/// </summary>
public sealed class ReportPage : Control
{
    public static readonly DependencyProperty ChoicesProperty = DependencyProperty.Register(
        nameof(Choices), typeof(object), typeof(ReportPage));

    public static readonly DependencyProperty PreviewProperty = DependencyProperty.Register(
        nameof(Preview), typeof(object), typeof(ReportPage));

    public static readonly DependencyProperty CanExportProperty = DependencyProperty.Register(
        nameof(CanExport), typeof(bool), typeof(ReportPage), new PropertyMetadata(false));

    public static readonly DependencyProperty IsExportOnProperty = DependencyProperty.Register(
        nameof(IsExportOn), typeof(bool), typeof(ReportPage), new PropertyMetadata(true));

    public event EventHandler? PrintClicked;

    public event EventHandler? PdfClicked;

    public event EventHandler? ExcelClicked;

    public object? Choices
    {
        get => GetValue(ChoicesProperty);
        set => SetValue(ChoicesProperty, value);
    }

    public object? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    /// <summary>Shows Print, PDF and Excel. False unless the role allows exporting.</summary>
    public bool CanExport
    {
        get => (bool)GetValue(CanExportProperty);
        set => SetValue(CanExportProperty, value);
    }

    /// <summary>False while there is no report to export, or one is being exported.</summary>
    public bool IsExportOn
    {
        get => (bool)GetValue(IsExportOnProperty);
        set => SetValue(IsExportOnProperty, value);
    }

    public Button? PrintButton => GetTemplateChild("PART_Print") as Button;

    public Button? PdfButton => GetTemplateChild("PART_Pdf") as Button;

    public Button? ExcelButton => GetTemplateChild("PART_Excel") as Button;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Wire("PART_Print", () => PrintClicked?.Invoke(this, EventArgs.Empty));
        Wire("PART_Pdf", () => PdfClicked?.Invoke(this, EventArgs.Empty));
        Wire("PART_Excel", () => ExcelClicked?.Invoke(this, EventArgs.Empty));
    }

    private void Wire(string part, Action click)
    {
        if (GetTemplateChild(part) is ButtonBase button)
        {
            button.Click += (_, _) => click();
        }
    }
}
