using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>A section under its class. One not saved yet has no id, and cannot be renamed or removed.</summary>
public sealed record SectionItem(long Id, long Version, string Name, string Label)
{
    public bool IsSaved => Id != 0;
}

/// <summary>One class in the list.</summary>
public sealed class ClassLine(long id, string name, bool used, Action changed) : ObservableObject
{
    private bool _used = used;
    private IReadOnlyList<SectionItem> _sections = [];

    public long Id { get; } = id;

    public string Name { get; } = name;

    public bool WasUsed { get; } = used;

    public bool Used
    {
        get => _used;
        set
        {
            if (SetProperty(ref _used, value))
            {
                changed();
            }
        }
    }

    public IReadOnlyList<SectionItem> Sections
    {
        get => _sections;
        set
        {
            if (SetProperty(ref _sections, value))
            {
                OnPropertyChanged(nameof(NoSections));
            }
        }
    }

    public bool NoSections => _sections.Count == 0;
}

/// <summary>"Classes" on UI-42: tick the classes the school has, and add their sections.</summary>
public sealed class ClassesViewModel(IClassStore store, CurrentUser user) : ObservableObject
{
    private readonly List<SectionRow> _added = [];
    private ClassSetup? _setup;
    private bool _saving;
    private IReadOnlyDictionary<long, long>? _versions;
    private string _message = string.Empty;
    private string _problem = string.Empty;
    private string _note = string.Empty;
    private string _sectionName = string.Empty;
    private Choice? _class;
    private Choice? _stream;

    public ObservableCollection<ClassLine> Lines { get; } = [];

    public ObservableCollection<Choice> Classes { get; } = [];

    public ObservableCollection<Choice> Streams { get; } = [];

    /// <summary>The green message after a save.</summary>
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

    public string SectionName
    {
        get => _sectionName;
        set => SetProperty(ref _sectionName, value);
    }

    public Choice? Class
    {
        get => _class;
        set => SetProperty(ref _class, value);
    }

    public Choice? Stream
    {
        get => _stream;
        set => SetProperty(ref _stream, value);
    }

    public bool CanAddSections => _setup?.Year is not null;

    /// <summary>Not before the list is there: saving an empty list would hide every class (BUG-093).</summary>
    public bool CanSave => _setup is not null && !_saving;

    public bool HasChanges =>
        _added.Count > 0 || TextCleaner.Clean(SectionName).Length > 0 || Lines.Any(line => line.Used != line.WasUsed);

    public async Task LoadAsync()
    {
        var read = await new ReadClassesAction(store).RunAsync(user);

        if (!read.IsSuccess)
        {
            Problem = read.Error!.Message;
            return;
        }

        _setup = read.Value;
        _versions = _setup.Classes.ToDictionary(row => row.Id, row => row.Version);
        _added.Clear();
        Lines.Clear();
        Classes.Clear();
        Streams.Clear();

        foreach (var row in _setup.Classes)
        {
            Lines.Add(new ClassLine(row.Id, row.Name, row.Used, Changed));
        }

        Streams.Add(new Choice(null, "No stream"));

        foreach (var row in _setup.Streams)
        {
            Streams.Add(new Choice(row.Id, row.Name));
        }

        Stream = Streams[0];
        Note = _setup.Year is null
            ? "The school year is not set up yet. Sections can be added after that."
            : $"Sections are for the school year {_setup.Year}.";
        OnPropertyChanged(nameof(CanAddSections));
        OnPropertyChanged(nameof(CanSave));
        Changed();
    }

    /// <summary>Puts a section on the list. It is saved with Save. False if it cannot go there.</summary>
    public bool AddSection()
    {
        Message = string.Empty;
        var name = TextCleaner.Clean(SectionName);

        if (Class is not { Id: { } classId } level || name.Length == 0)
        {
            Problem = "Choose a class and enter the section's name.";
            return false;
        }

        // Refused here, because a section on the list cannot be taken off again (BUG-101).
        var repeated = (_setup?.Sections ?? []).Concat(_added).Any(s =>
            s.ClassId == classId && s.StreamId == Stream?.Id && string.Equals(s.Name, name, StringComparison.CurrentCultureIgnoreCase));

        if (repeated)
        {
            var stream = Stream?.Id is null ? string.Empty : $" {Stream.Name}";
            Problem = $"There is already a section {name} in {level.Name}{stream}.";
            return false;
        }

        Problem = string.Empty;
        _added.Add(new SectionRow(classId, Stream?.Id, name));
        SectionName = string.Empty;
        Changed();
        return true;
    }

    public async Task SaveAsync()
    {
        // A second Ctrl+S while the first is being saved does nothing (BUG-103).
        if (!CanSave)
        {
            return;
        }

        Message = string.Empty;
        Problem = string.Empty;

        // A name still in the box is meant to be saved too (BUG-099).
        if (TextCleaner.Clean(SectionName).Length > 0 && !AddSection())
        {
            return;
        }

        Saving(true);

        try
        {
            var changes = new ClassChanges(Lines.Where(line => line.Used).Select(line => line.Id).ToList(), _added.ToList())
            {
                ReadVersions = _versions,
            };
            var saved = await new SaveClassesAction(store).RunAsync(user, changes);

            if (!saved.IsSuccess)
            {
                // What was typed stays, so it can be put right.
                Problem = saved.Error!.Message;
                return;
            }

            // They are saved, whether or not the list can be read again (BUG-113). The versions read
            // before this save say nothing about it.
            _added.Clear();
            _versions = null;
            Changed();
            await LoadAsync();
            Message = "Saved.";
        }
        finally
        {
            Saving(false);
        }
    }

    public Task RenameAsync(SectionItem section, string name)
    {
        ArgumentNullException.ThrowIfNull(section);
        return CorrectAsync(() => new RenameSectionAction(store).RunAsync(user, section.Id, section.Version, name), "Renamed.");
    }

    public Task RemoveAsync(SectionItem section)
    {
        ArgumentNullException.ThrowIfNull(section);
        return CorrectAsync(() => new RemoveSectionAction(store).RunAsync(user, section.Id, section.Version), "Removed.");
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
        await LoadAsync();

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

    private void Changed()
    {
        foreach (var line in Lines)
        {
            line.Sections = SectionsOf(line.Id);
        }

        // Only a ticked class can be given a section.
        var chosen = Class?.Id;
        var used = Lines.Where(line => line.Used).Select(line => new Choice(line.Id, line.Name)).ToList();

        if (!used.SequenceEqual(Classes))
        {
            Classes.Clear();
            used.ForEach(Classes.Add);
            Class = Classes.FirstOrDefault(c => c.Id == chosen) ?? Classes.FirstOrDefault();
        }
    }

    // By stream, then in the order they were read, with those not saved after them.
    private List<SectionItem> SectionsOf(long classId)
    {
        string Label(long? streamId, string name) =>
            _setup!.Streams.FirstOrDefault(s => s.Id == streamId)?.Name is { } stream ? $"{stream} {name}" : name;

        return (_setup?.Sections ?? []).Where(s => s.ClassId == classId)
            .Concat(_added.Where(s => s.ClassId == classId))
            .OrderBy(s => s.StreamId ?? 0)
            .Select(s => new SectionItem(
                s.Id, s.Version, s.Name, Label(s.StreamId, s.Name) + (s.Id == 0 ? " (not saved)" : string.Empty)))
            .ToList();
    }
}
