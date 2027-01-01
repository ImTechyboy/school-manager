using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI27_StaffAttendance;

/// <summary>
/// The Principal's choice for a late first punch (TASK-086, UI-27): Late, Half day or Keep absent, with a short reason.
/// It only asks. The page runs <see cref="DecideLatePunchAction"/>.
/// </summary>
public sealed class LatePunchWindow : Window
{
    public const string Late = "Late";
    public const string HalfDay = "Half day";
    public const string KeepAbsent = "Keep absent";

    private readonly ComboBox _choice = FormParts.List([Late, HalfDay, KeepAbsent], Late);
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly TextBlock _problem = FormParts.Text(string.Empty, "Body", 8);

    public LatePunchWindow(string who, string note)
    {
        Title = "Late first punch";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.SetResourceReference(BackgroundProperty, "Surface");

        var page = new StackPanel { Margin = new Thickness(16) };
        page.Children.Add(FormParts.Text(who, "SectionTitle", 4));
        page.Children.Add(FormParts.Text(note, "Body", 12));
        page.Children.Add(new FieldLabel { Label = "Decision", Content = _choice, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(new FieldLabel { Label = "Reason", Content = _reason, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(_problem);
        var save = FormParts.Button("Save decision", "MainButton", Save);
        save.Margin = new Thickness(0, 0, 8, 0);
        save.IsDefault = true;
        page.Children.Add(FormParts.Row(save, FormParts.Button("Cancel", "SecondButton", Close)));
        Content = page;
        Loaded += (_, _) => _choice.Focus();
        // Esc closes the window only when nothing inside took it: an open list or calendar takes the first one (BUG-850).
        StaffAttendancePage.CloseOnEscape(this);
    }

    public ComboBox ChoiceBox => _choice;

    public TextBox ReasonBox => _reason;

    public TextBlock Problem => _problem;

    /// <summary>Null until the Principal saved a choice.</summary>
    public LateChoice? Chosen { get; private set; }

    public string Reason => _reason.Text.Trim();

    private void Save()
    {
        if (Reason.Length == 0)
        {
            _problem.Text = LatePunchRules.NeedsReason;
            _reason.Focus();
            return;
        }

        Chosen = _choice.SelectedItem switch
        {
            HalfDay => LateChoice.HalfDay,
            KeepAbsent => LateChoice.KeepAbsent,
            _ => LateChoice.Late,
        };
        DialogResult = true;
    }
}
