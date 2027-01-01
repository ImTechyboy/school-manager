using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI38_SalarySetup;

/// <summary>
/// UI-38 Salary setup (TASK-073): the parts a salary is made of, with their kind, how they are worked out and whether they reduce with
/// absence. The principal changes them and the accountant views them. The app has no PF, ESI or tax rates of its own: every rate is typed
/// for each person on the Salary tab and starts at 0 (DEC-30). It is a part of the Staff and Payroll page.
/// </summary>
public sealed class SalarySetupView : UserControl, IUnsavedWork
{
    private const string Earning = "Earning (adds to the pay)";
    private const string Deduction = "Deduction (taken from the pay)";
    private const string Fixed = "A fixed amount in rupees";
    private const string Share = "A share of Basic, in percent";

    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<object> _rows = new([]);
    private readonly ListTable _table;
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _again = new() { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBox _name = FormParts.Box(longest: 40);
    private readonly ComboBox _kind = FormParts.List([Earning, Deduction]);
    private readonly ComboBox _how = FormParts.List([Fixed, Share]);
    private readonly CheckBox _reduces = FormParts.Tick("Reduces with absence");
    private readonly FieldLabel _nameField;
    private readonly StackPanel _form = new();
    private readonly Button _add = new() { Content = "Add part", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _save = new() { Content = "Save changes", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _switch = new() { Content = "Switch off" };
    private IReadOnlyList<SalaryPart> _parts = [];
    private bool _busy;
    private bool _choosing;
    private SalaryPart? _shown;

    public SalarySetupView(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _add.SetResourceReference(StyleProperty, "MainButton");
        _save.SetResourceReference(StyleProperty, "SecondButton");
        _switch.SetResourceReference(StyleProperty, "SecondButton");
        _again.SetResourceReference(StyleProperty, "SecondButton");
        _add.Name = "AddSalaryPart";
        _save.Name = "SaveSalaryPart";
        _switch.Name = "SwitchSalaryPart";
        _name.Name = "SalaryPartName";
        _kind.Name = "SalaryPartKind";
        _how.Name = "SalaryPartHow";
        _reduces.Name = "SalaryPartReduces";
        _kind.SelectedIndex = _how.SelectedIndex = 0;
        _kind.Width = _how.Width = 280;
        _table = SmallTable.Make(
            _rows, 320, ("Part", nameof(PartLine.Name), 2.4), ("Kind", nameof(PartLine.KindText), 1.6), ("How it is worked out", nameof(PartLine.Calculation), 2.4),
            ("Reduces with absence", nameof(PartLine.Reduces), 1.8), ("In use", nameof(PartLine.InUse), 1));
        _table.Name = "SalaryParts";

        // In a window of half a screen "Reduces with absence" goes first, then "How it is worked out", then "Kind" (DEC-155). Part and In use stay.
        foreach (var (column, least) in _table.Columns.Zip(new[] { 110.0, 80.0, 120.0, 140.0, 60.0 }))
        {
            column.MinWidth = least;
        }

        _table.Spare.Add(_table.Columns[3]);
        _table.Spare.Add(_table.Columns[2]);
        _table.Spare.Add(_table.Columns[1]);
        _done.KeepInView();
        _problem.KeepInView();

        _nameField = new FieldLabel { Label = "Name of the part", Content = _name, Margin = new Thickness(0, 0, 0, 8) };
        _form.Children.Add(FormParts.Text("Choose a part to change it, or type a new one. A part that is switched off is not offered for new salaries; saved salaries keep it.", "Label", 8));
        _form.Children.Add(_nameField);
        _form.Children.Add(new FieldLabel { Label = "Kind", Content = _kind, Margin = new Thickness(0, 0, 0, 8) });
        _form.Children.Add(new FieldLabel { Label = "How it is worked out", Content = _how, Margin = new Thickness(0, 0, 0, 8) });
        _form.Children.Add(_reduces);
        _form.Children.Add(FormParts.Row(_add, _save, _switch));

        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 820 };
        panel.Children.Add(FormParts.Text(
            "The parts of a salary. PF, ESI and tax rates are not built in: the school types each rate on the Salary tab of each person, and every rate starts at 0.",
            "Label", 8));
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(_again);
        panel.Children.Add(_table);
        panel.Children.Add(_form);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        _table.SelectionChanged += (_, _) => Chosen();
        _add.Click += async (_, _) => await AddAsync();
        _save.Click += async (_, _) => await ChangeAsync();
        _switch.Click += async (_, _) => await SwitchAsync();
        _again.Click += async (_, _) => await LoadAsync();
        _form.Visibility = Visibility.Collapsed;
    }

    public ListTable Table => _table;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public TextBox NameBox => _name;

    public ComboBox KindBox => _kind;

    public ComboBox HowBox => _how;

    public CheckBox ReducesBox => _reduces;

    public Button AddButton => _add;

    public Button SaveButton => _save;

    public Button SwitchButton => _switch;

    public bool IsEditable => _form.Visibility == Visibility.Visible;

    /// <summary>Asks before the kind or the absence rule of a part in saved salaries is changed. Gives true for Change. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToChangeAll { get; set; } = window => ConfirmBox.Ask(
        window, "Change all saved salaries?", SalaryRules.ChangesSavedSalaries, "Change", "Keep it");

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave { get; set; } = ConfirmBox.LeaveWithoutSaving;

    /// <summary>True when the form holds a part that is typed or changed and not saved (BUG-594).</summary>
    public bool HasUnsavedWork => IsEditable && !_busy && (_shown is { } part
        ? _name.Text != part.Name || (_kind.SelectedIndex == 1) != (part.Kind == SalaryKind.Deduction)
            || (_how.SelectedIndex == 1) != part.PercentOfBasic || (_reduces.IsChecked == true) != part.ReducesWithAbsence
        : _name.Text.Length > 0 || _reduces.IsChecked == true);

    private SalaryPart? Selected => (_table.SelectedItem as PartLine)?.Part;

    public async Task LoadAsync()
    {
        _again.Visibility = Visibility.Collapsed;
        var read = await new ReadSalaryPartsAction(_work).RunAsync(_user);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            _again.Visibility = Visibility.Visible;
            return;
        }

        var keep = Selected?.Id;
        _parts = read.Value.Parts;
        _choosing = true;
        _rows.Replace(_parts.Select(part => new PartLine(part)));
        _choosing = false;
        _form.Visibility = read.Value.MayChange ? Visibility.Visible : Visibility.Collapsed;

        if (keep is { } id && _rows.All.OfType<PartLine>().FirstOrDefault(line => line.Part.Id == id) is { } again)
        {
            _choosing = true;
            _table.SelectedItem = again;
            _choosing = false;
        }

        Chosen(reloaded: true);
    }

    private void Chosen(bool reloaded = false)
    {
        if (_choosing)
        {
            return;
        }

        var part = Selected;

        // What is typed is not thrown away without a question. If the answer is to keep it, the old choice stays.
        if (!reloaded && HasUnsavedWork && !AskToLeave(Window.GetWindow(this)))
        {
            _choosing = true;
            _table.SelectedItem = _shown is null ? null : _rows.All.OfType<PartLine>().FirstOrDefault(line => line.Part.Id == _shown.Id);
            _choosing = false;
            return;
        }

        _shown = part;
        _save.IsEnabled = _switch.IsEnabled = part is not null;
        _switch.Content = part is { Active: false } ? "Switch on" : "Switch off";
        _switch.IsEnabled = part is not null && !part.IsBasic;

        if (part is null)
        {
            return;
        }

        _name.Text = part.Name;
        _kind.SelectedIndex = part.Kind == SalaryKind.Earning ? 0 : 1;
        _how.SelectedIndex = part.PercentOfBasic ? 1 : 0;
        _reduces.IsChecked = part.ReducesWithAbsence;
    }

    private SalaryPartInput Typed() => new(
        _name.Text, _kind.SelectedIndex == 1 ? SalaryKind.Deduction : SalaryKind.Earning, _how.SelectedIndex == 1, _reduces.IsChecked == true);

    private async Task AddAsync()
    {
        var added = await RunAsync(async () => await new AddSalaryPartAction(_work, _clock).RunAsync(_user, Typed()), "The part was added.");

        if (added)
        {
            // No part is chosen and the boxes are empty, so that nothing looks unsaved (BUG-608).
            _choosing = true;
            _table.SelectedItem = null;
            _choosing = false;
            _shown = null;
            _name.Text = string.Empty;
            _kind.SelectedIndex = _how.SelectedIndex = 0;
            _reduces.IsChecked = false;
            Chosen(reloaded: true);
        }
    }

    private async Task ChangeAsync()
    {
        if (Selected is not { } part)
        {
            _problem.Text = "Choose the part to change.";
            return;
        }

        var typed = Typed();

        await RunAsync(
            async () =>
            {
                var change = new ChangeSalaryPartAction(_work, _clock);
                var result = await change.RunAsync(_user, part.Id, part.Version, typed);

                // The kind and the absence rule of a part in saved salaries change them all, so that is asked first.
                if (!result.IsSuccess && result.Error!.Message == SalaryRules.ChangesSavedSalaries)
                {
                    return AskToChangeAll(Window.GetWindow(this))
                        ? await change.RunAsync(_user, part.Id, part.Version, typed, changeAll: true)
                        : Result.Failure<bool>(new AppError(AppErrorKind.Rule, "Nothing was changed."));
                }

                return result;
            },
            "The part was changed.");
    }

    private async Task SwitchAsync()
    {
        if (Selected is not { } part)
        {
            _problem.Text = "Choose the part to switch.";
            return;
        }

        // Switching reads the list again and puts the part's own words back, so typed words are asked about first (BUG-602).
        if (HasUnsavedWork && !AskToLeave(Window.GetWindow(this)))
        {
            return;
        }

        await RunAsync(
            async () => await new SetSalaryPartActiveAction(_work, _clock).RunAsync(_user, part.Id, part.Version, !part.Active),
            part.Active ? "The part was switched off." : "The part was switched on.");
    }

    private async Task<bool> RunAsync(Func<Task<Result>> work, string saved)
    {
        if (_busy)
        {
            return false;
        }

        _busy = true;
        _done.Text = _problem.Text = string.Empty;
        _nameField.Error = string.Empty;

        try
        {
            var result = await work();

            if (!result.IsSuccess)
            {
                var message = result.Error!.Message;

                if (message is SalaryRules.NoName or SalaryRules.LongName or SalaryRules.NameTaken)
                {
                    _nameField.Error = message;
                    _name.Focus();
                }
                else
                {
                    _problem.Text = message;
                }

                return false;
            }

            _done.Text = saved;
            await LoadAsync();

            return true;
        }
        finally
        {
            _busy = false;
        }
    }

    private sealed record PartLine(SalaryPart Part)
    {
        public string Name => Part.Name;

        public string KindText => (Part.Kind == SalaryKind.Earning ? "Earning" : "Deduction") + (Part.IsBasic ? ", the Basic" : string.Empty);

        public string Calculation => Part.PercentOfBasic ? "A share of Basic" : "A fixed amount";

        public string Reduces => Part.ReducesWithAbsence ? "Yes" : "No";

        public string InUse => Part.Active ? "Yes" : "No";
    }
}
