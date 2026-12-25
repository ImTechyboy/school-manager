using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>One subject in the list, for the class and stream on show.</summary>
public sealed class SubjectLine(
    string name, string label, bool studied, bool optional, bool isNew, long id = 0, long version = 0, string? hindiName = null)
    : ObservableObject
{
    private readonly (bool Studied, bool Optional) _was = (studied, optional);
    private bool _studied = studied;
    private bool _optional = optional;

    public string Name { get; } = name;

    public string Label { get; } = label;

    public bool IsNew { get; } = isNew;

    /// <summary>Only a saved subject can be renamed or removed.</summary>
    public bool IsSaved => !IsNew;

    public long Id { get; } = id;

    public long Version { get; } = version;

    public string? HindiName { get; } = hindiName;

    public bool Studied
    {
        get => _studied;
        set => SetProperty(ref _studied, value);
    }

    public bool Optional
    {
        get => _optional;
        set => SetProperty(ref _optional, value);
    }

    public bool Changed => IsNew || Studied != _was.Studied || (Studied && Optional != _was.Optional);
}

/// <summary>"Subjects" on UI-42: the school's subjects, and which of them each class studies.</summary>
public sealed class SubjectsViewModel(IClassStore classes, ISubjectStore store, CurrentUser user) : ObservableObject
{
    private readonly List<NewSubject> _added = [];
    private string _message = string.Empty;
    private string _problem = string.Empty;
    private string _note = string.Empty;
    private string _newName = string.Empty;
    private string _newHindiName = string.Empty;
    private bool _newActivity;
    private Choice? _class;
    private Choice? _stream;
    private bool _loaded;
    private bool _saving;
    private int _asked;
    private IReadOnlyDictionary<long, long>? _versions;

    public ObservableCollection<SubjectLine> Lines { get; } = [];

    public ObservableCollection<Choice> Classes { get; } = [];

    public ObservableCollection<Choice> Streams { get; } = [];

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string Problem
    {
        get => _problem;
        private set => SetProperty(ref _problem, value);
    }

    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    public string NewName
    {
        get => _newName;
        set => SetProperty(ref _newName, value);
    }

    public string NewHindiName
    {
        get => _newHindiName;
        set => SetProperty(ref _newHindiName, value);
    }

    public bool NewActivity
    {
        get => _newActivity;
        set => SetProperty(ref _newActivity, value);
    }

    public Choice? Class => _class;

    public Choice? Stream => _stream;

    public bool CanChoose => _class is not null;

    /// <summary>Ticks and added subjects, which choosing another class would drop.</summary>
    public bool HasTicks => _added.Count > 0 || Lines.Any(line => line.Changed);

    public bool HasChanges =>
        HasTicks || TextCleaner.Clean(NewName).Length > 0 || TextCleaner.Clean(NewHindiName).Length > 0;

    /// <summary>Only once the ticks on show are the ones saved for this class (BUG-093).</summary>
    public bool CanSave => _loaded && !_saving;

    public async Task LoadAsync()
    {
        var read = await new ReadClassesAction(classes).RunAsync(user);

        if (!read.IsSuccess)
        {
            Problem = read.Error!.Message;
            return;
        }

        var setup = read.Value;
        Classes.Clear();
        Streams.Clear();
        Streams.Add(new Choice(null, "No stream"));

        foreach (var row in setup.Streams)
        {
            Streams.Add(new Choice(row.Id, row.Name));
        }

        // Without a year there is no class to choose, but the list of subjects can still be filled.
        if (setup.Year is not null)
        {
            foreach (var row in setup.Classes.Where(c => c.Used))
            {
                Classes.Add(new Choice(row.Id, row.Name));
            }
        }

        Note = setup.Year is null
            ? "The school year is not set up yet. Subjects can be given to classes after that."
            : $"Subjects are for the school year {setup.Year}.";
        await ShowAsync(Classes.FirstOrDefault(), Streams[0]);
    }

    /// <summary>Shows another class or stream. Changes not saved are dropped, so ask first.</summary>
    public async Task ShowAsync(Choice? level, Choice? stream)
    {
        var asked = ++_asked;
        var read = await new ReadSubjectsAction(store).RunAsync(user, level?.Id, stream?.Id);

        // A later choice has been made in the meantime.
        if (asked != _asked)
        {
            return;
        }

        // The class is remembered only with its own ticks: saving another's under its name
        // would remove its subjects (BUG-095).
        if (read.IsSuccess)
        {
            _class = level;
            _stream = stream;
            _loaded = true;
            Problem = string.Empty;
        }

        OnPropertyChanged(nameof(Class));
        OnPropertyChanged(nameof(Stream));
        OnPropertyChanged(nameof(CanChoose));
        OnPropertyChanged(nameof(CanSave));

        if (!read.IsSuccess)
        {
            Problem = read.Error!.Message;
            return;
        }

        _versions = read.Value.ReadVersions;
        _added.Clear();
        Lines.Clear();
        var studied = read.Value.Studied.ToDictionary(s => s.Name, s => s.Optional);

        foreach (var subject in read.Value.Subjects)
        {
            Lines.Add(new SubjectLine(
                subject.Name, Label(subject.Name, subject.HindiName, subject.Activity),
                studied.ContainsKey(subject.Name), studied.GetValueOrDefault(subject.Name), isNew: false,
                subject.Id, subject.Version, subject.HindiName));
        }
    }

    /// <summary>Puts a new subject on the list, ticked. It is saved with Save.</summary>
    public bool AddSubject()
    {
        Message = string.Empty;
        var name = TextCleaner.Clean(NewName);

        if (name.Length == 0)
        {
            Problem = "Enter the subject's name.";
            return false;
        }

        if (Lines.Any(line => string.Equals(line.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            Problem = $"There is already a subject called {name}.";
            return false;
        }

        Problem = string.Empty;
        var hindi = TextCleaner.Clean(NewHindiName) is { Length: > 0 } typed ? typed : null;
        _added.Add(new NewSubject(name, hindi, NewActivity));
        Lines.Add(new SubjectLine(name, Label(name, hindi, NewActivity), CanChoose, optional: false, isNew: true));
        NewName = string.Empty;
        NewHindiName = string.Empty;
        NewActivity = false;
        return true;
    }

    public async Task SaveAsync()
    {
        if (!CanSave)
        {
            return;
        }

        Message = string.Empty;
        Problem = string.Empty;

        // A subject still in the boxes is meant to be saved too (BUG-099).
        if ((TextCleaner.Clean(NewName).Length > 0 || TextCleaner.Clean(NewHindiName).Length > 0) && !AddSubject())
        {
            return;
        }

        Saving(true);

        try
        {
            var changes = new SubjectChanges(
                _class?.Id,
                _stream?.Id,
                _added.ToList(),
                Lines.Where(line => line.Studied).Select(line => new StudiedSubject(line.Name, line.Optional)).ToList())
            {
                ReadVersions = _versions,
            };
            var saved = await new SaveSubjectsAction(store).RunAsync(user, changes);

            if (!saved.IsSuccess)
            {
                Problem = saved.Error!.Message;
                return;
            }

            // They are saved, whether or not they can be read again (BUG-113). The versions read before
            // this save say nothing about it.
            _added.Clear();
            _versions = null;
            await ShowAsync(_class, _stream);
            Message = "Saved.";
        }
        finally
        {
            Saving(false);
        }
    }

    public Task RenameAsync(SubjectLine subject, string name, string? hindiName)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return CorrectAsync(
            () => new RenameSubjectAction(store).RunAsync(user, subject.Id, subject.Version, name, hindiName), "Renamed.");
    }

    public Task RemoveAsync(SubjectLine subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return CorrectAsync(() => new RemoveSubjectAction(store).RunAsync(user, subject.Id, subject.Version), "Removed.");
    }

    // A rename or a removal is saved at once, and the list is read again. Ticks not yet saved would be
    // lost by that, so they are saved first.
    private async Task CorrectAsync(Func<Task<Result>> change, string done)
    {
        Message = string.Empty;

        if (HasChanges)
        {
            Problem = "Press Save first, then rename or remove.";
            return;
        }

        Problem = string.Empty;
        var changed = await change();
        await ShowAsync(_class, _stream);

        if (changed.IsSuccess)
        {
            Message = done;
        }
        else
        {
            Problem = changed.Error!.Message;
        }
    }

    private void Saving(bool saving)
    {
        _saving = saving;
        OnPropertyChanged(nameof(CanSave));
    }

    private static string Label(string name, string? hindi, bool activity) =>
        (hindi is null ? name : $"{name}  ({hindi})") + (activity ? "  · Activity" : string.Empty);
}
