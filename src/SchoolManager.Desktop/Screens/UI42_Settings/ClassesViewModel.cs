using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>One class in the list.</summary>
public sealed class ClassLine(long id, string name, bool used, Action changed) : ObservableObject
{
    private bool _used = used;
    private string _sections = string.Empty;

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

    public string Sections
    {
        get => _sections;
        set => SetProperty(ref _sections, value);
    }
}

/// <summary>"Classes" on UI-42: tick the classes the school has, and add their sections.</summary>
public sealed class ClassesViewModel(IClassStore store, CurrentUser user) : ObservableObject
{
    private readonly List<SectionRow> _added = [];
    private ClassSetup? _setup;
    private bool _saving;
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
            var changes = new ClassChanges(Lines.Where(line => line.Used).Select(line => line.Id).ToList(), _added.ToList());
            var saved = await new SaveClassesAction(store).RunAsync(user, changes);

            if (!saved.IsSuccess)
            {
                // What was typed stays, so it can be put right.
                Problem = saved.Error!.Message;
                return;
            }

            await LoadAsync();
            Message = "Saved.";
        }
        finally
        {
            Saving(false);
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

    // Such as "Science: A, B (new)   Commerce: A".
    private string SectionsOf(long classId)
    {
        var all = (_setup?.Sections ?? []).Where(s => s.ClassId == classId).Select(s => (s.StreamId, Name: s.Name))
            .Concat(_added.Where(s => s.ClassId == classId).Select(s => (s.StreamId, Name: $"{s.Name} (not saved)")))
            .GroupBy(s => s.StreamId)
            .OrderBy(g => g.Key ?? 0)
            .Select(g =>
            {
                var names = string.Join(", ", g.Select(s => s.Name));
                var stream = _setup!.Streams.FirstOrDefault(s => s.Id == g.Key)?.Name;
                return stream is null ? names : $"{stream}: {names}";
            });
        var text = string.Join("    ", all);

        return text.Length == 0 ? "No sections" : $"Sections  {text}";
    }
}
