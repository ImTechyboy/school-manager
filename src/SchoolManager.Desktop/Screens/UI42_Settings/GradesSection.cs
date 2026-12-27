using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Grades" on UI-42 (TASK-061, RULE-34): each grade and the lowest percentage that earns it. The starter grades are
/// there from the start. Overlapping grades are refused by the action, with the reason.
/// </summary>
public sealed class GradesSection : SettingsSection
{
    public const string BadNumber = "Type the starting percentage as a number such as 91 or 33.5.";

    private readonly IExamStore _store;
    private readonly CurrentUser _user;
    private readonly StackPanel _lines = new() { Name = "GradeLines" };
    private readonly List<(TextBox Grade, TextBox From, TextBox Remark)> _rows = [];

    public GradesSection(IExamStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _user) = (store, user);
        Fields.Children.Add(Text("Each number is the lowest percentage for that grade. The lowest grade must start at 0."));
        Fields.Children.Add(_lines);
        var add = Second("Add a grade");
        add.Name = "AddGrade";
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Click += (_, _) =>
        {
            AddLine(new GradeBand(string.Empty, 0));
            CheckSave();
            _rows[^1].Grade.Focus();
        };
        Fields.Children.Add(add);
    }

    /// <summary>The grades as they are typed, best first as the page shows them.</summary>
    public IReadOnlyList<(string Grade, string From, string Remark)> Typed =>
        [.. _rows.Select(row => (row.Grade.Text, row.From.Text, row.Remark.Text))];

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadGradeScaleAction(_store).RunAsync(_user);

        if (read.IsSuccess)
        {
            _lines.Children.Clear();
            _rows.Clear();

            foreach (var band in read.Value)
            {
                AddLine(band);
            }
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var bands = new List<GradeBand>();

        foreach (var row in _rows)
        {
            if (!decimal.TryParse(row.From.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var from)
                || from is < 0 or > 100 || decimal.Round(from, 2) != from)
            {
                Wrong = row.From;
                return Result.Failure(new AppError(AppErrorKind.Rule, BadNumber));
            }

            bands.Add(new GradeBand(row.Grade.Text, (int)(from * 100), row.Remark.Text));
        }

        var saved = await new SaveGradeScaleAction(_store).RunAsync(_user, bands);
        Wrong = saved.IsSuccess ? null : _rows.FirstOrDefault().From;
        return saved;
    }

    protected override string Snapshot() => string.Join(";", _rows.Select(row => $"{row.Grade.Text}|{row.From.Text}|{row.Remark.Text}"));

    private void AddLine(GradeBand band)
    {
        var grade = Box(10);
        var from = Box(6);
        var remark = Box(40);
        grade.Text = band.Grade;
        from.Text = (band.MinimumX100 / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        remark.Text = band.Remark ?? string.Empty;
        var number = _rows.Count + 1;
        grade.Name = $"Grade{number}";
        from.Name = $"GradeFrom{number}";
        remark.Name = $"GradeRemark{number}";
        AutomationProperties.SetName(grade, $"Grade {number}");
        AutomationProperties.SetName(from, $"Grade {number}, lowest percentage");
        AutomationProperties.SetName(remark, $"Grade {number}, remark");

        foreach (var box in new[] { grade, from, remark })
        {
            box.TextChanged += (_, _) => CheckSave();
        }

        var line = Row(Field("Grade", grade, 100), Field("From %", from, 100), Field("Remark (optional)", remark, 260, optional: true));
        _lines.Children.Add(line);
        _rows.Add((grade, from, remark));
    }
}
