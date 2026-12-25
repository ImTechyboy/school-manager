using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Screens.UI42_Settings;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>Step 6: the classes the school has, and how many sections each one has.</summary>
public sealed class ClassesStep : SettingsSection
{
    private readonly IClassStore _store;
    private readonly CurrentUser _user;
    private readonly WrapPanel _list = new() { Name = "ClassList" };
    private readonly List<Line> _lines = [];
    private IReadOnlyList<SectionRow> _sections = [];

    public ClassesStep(IClassStore store, CurrentUser user)
    {
        _store = store;
        _user = user;
        Fields.Children.Add(Text(
            "Tick the classes the school has. Sections are named A, B, C and so on. They can be renamed later in Settings, where streams are added too."));
        Fields.Children.Add(_list);
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadClassesAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        _sections = read.Value.Sections;
        _lines.Clear();
        _list.Children.Clear();

        foreach (var level in read.Value.Classes)
        {
            Add(level, Math.Max(1, _sections.Count(section => section.ClassId == level.Id)));
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var added = new List<SectionRow>();

        foreach (var line in _lines.Where(line => line.Tick.IsChecked == true))
        {
            var there = _sections.Count(section => section.ClassId == line.Class.Id);
            var isNumber = int.TryParse(
                line.Count.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var wanted);
            var problem = !isNumber || wanted is < 1 or > SetupSections.Most
                ? $"{line.Class.Name}: enter the number of sections, from 1 to {SetupSections.Most}."
                : wanted < there ? $"{line.Class.Name} already has {there} sections. A section can be removed later in Settings."
                : null;

            if (problem is not null)
            {
                Wrong = line.Count;
                return Result.Failure(new AppError(AppErrorKind.Input, problem));
            }

            added.AddRange(SetupSections.ToAdd(line.Class.Id, _sections, wanted));
        }

        var used = _lines.Where(line => line.Tick.IsChecked == true).Select(line => line.Class.Id).ToList();

        return await new SaveClassesAction(_store).RunAsync(_user, new ClassChanges(used, added)
        {
            ReadVersions = _lines.ToDictionary(line => line.Class.Id, line => line.Class.Version),
        });
    }

    protected override string Snapshot() =>
        string.Join('|', _lines.Select(line => $"{line.Tick.IsChecked}{line.Count.Text.Trim()}"));

    private void Add(ClassRow level, int sections)
    {
        var tick = Tick(level.Name);
        tick.Width = 136;
        tick.Margin = default;
        tick.VerticalAlignment = VerticalAlignment.Center;
        tick.IsChecked = level.Used;
        var count = Box(2);
        count.Width = 56;
        count.Text = sections.ToString(CultureInfo.InvariantCulture);
        count.IsEnabled = level.Used;
        AutomationProperties.SetName(count, $"Number of sections in {level.Name}");
        tick.Click += (_, _) => count.IsEnabled = tick.IsChecked == true;
        var word = Text("sections");
        word.Margin = new Thickness(8, 0, 0, 0);
        word.VerticalAlignment = VerticalAlignment.Center;
        var cell = new StackPanel { Orientation = Orientation.Horizontal, Width = 268, Margin = new Thickness(0, 0, 0, 8) };
        cell.Children.Add(tick);
        cell.Children.Add(count);
        cell.Children.Add(word);
        _list.Children.Add(cell);
        _lines.Add(new Line(level, tick, count));
    }

    private sealed record Line(ClassRow Class, CheckBox Tick, TextBox Count);
}
