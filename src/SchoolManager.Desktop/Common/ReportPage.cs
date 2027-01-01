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

    /// <summary>
    /// A window of half a screen has no room for the choices beside the preview: they stand above it (Issue 253). Set by the screen from its width.
    /// </summary>
    public static readonly DependencyProperty IsStackedProperty = DependencyProperty.Register(
        nameof(IsStacked), typeof(bool), typeof(ReportPage), new PropertyMetadata(false, (page, _) => ((ReportPage)page).Arrange()));

    // The most the choices take above the preview; they scroll inside their own part beyond it.
    private const double ChoicesMost = 190;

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

    /// <summary>True when the choices stand above the preview and not beside it.</summary>
    public bool IsStacked
    {
        get => (bool)GetValue(IsStackedProperty);
        set => SetValue(IsStackedProperty, value);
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
        Arrange();
    }

    // Beside: choices 260 wide, a gap of 16 and the preview, in one row. Stacked: the choices in a row of their own (as high as they are, up to
    // ChoicesMost), and the preview in the row under it, with the whole width.
    private void Arrange()
    {
        if (GetTemplateChild("Layout") is not Grid layout || GetTemplateChild("ChoicesScroll") is not ScrollViewer choices
            || GetTemplateChild("PreviewPart") is not DockPanel preview)
        {
            return;
        }

        layout.RowDefinitions.Clear();
        layout.ColumnDefinitions[0].Width = IsStacked ? new GridLength(1, GridUnitType.Star) : new GridLength(260);
        layout.ColumnDefinitions[1].Width = IsStacked ? new GridLength(0) : new GridLength(16);
        layout.ColumnDefinitions[2].Width = IsStacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

        if (IsStacked)
        {
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }

        choices.MaxHeight = IsStacked ? ChoicesMost : double.PositiveInfinity;
        Grid.SetRow(preview, IsStacked ? 1 : 0);
        Grid.SetColumn(preview, IsStacked ? 0 : 2);
        preview.Margin = IsStacked ? new Thickness(0, 12, 0, 0) : default;
    }

    private void Wire(string part, Action click)
    {
        if (GetTemplateChild(part) is ButtonBase button)
        {
            button.Click += (_, _) => click();
        }
    }
}
