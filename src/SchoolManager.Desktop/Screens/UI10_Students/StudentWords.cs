using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI10_Students;

/// <summary>What the list and the profile say in the same way.</summary>
internal static partial class StudentWords
{
    public static string Of(StudentStatus status) => status switch
    {
        StudentStatus.Active => "Active",
        StudentStatus.Left => "Left",
        _ => "Passed out",
    };

    public static StatusKind KindOf(StudentStatus status) => status switch
    {
        StudentStatus.Active => StatusKind.Success,
        StudentStatus.PassedOut => StatusKind.Info,
        _ => StatusKind.Neutral,
    };

    /// <summary>Puts 9 before 10, also in a number with letters such as "2026/9".</summary>
    public static string Order(string admissionNo) => Digits().Replace(admissionNo, number => number.Value.PadLeft(12, '0'));

    /// <summary>The photo, or a box of the same size that says there is none.</summary>
    public static FrameworkElement Photo(byte[]? photo, double width)
    {
        var frame = new Border
        {
            Width = width,
            Height = width * 1.25,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        frame.SetResourceReference(Border.BackgroundProperty, "SurfaceAlt");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        var picture = Pictures.From(photo, (int)(width * 2));

        if (picture is null)
        {
            var none = FormParts.Text("No photo", "Label");
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.VerticalAlignment = VerticalAlignment.Center;
            none.TextAlignment = TextAlignment.Center;
            frame.Child = none;
        }
        else
        {
            frame.Child = new Image { Source = picture, Stretch = Stretch.Uniform, Margin = new Thickness(2) };
        }

        return frame;
    }

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();
}
