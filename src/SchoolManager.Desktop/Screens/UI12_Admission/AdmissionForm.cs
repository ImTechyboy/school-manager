using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI12_Admission;

/// <summary>
/// The four cards of UI-12. It knows the boxes and what is wrong with them. What is found in the data
/// (the number, the fees, brothers and sisters) is handed to it by the page.
/// </summary>
public sealed class AdmissionForm : StudentForm
{
    private const string NoSection = "Choose a class and section.";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly IReadOnlyList<SectionChoice> _choices;
    private readonly TextBox _name = Named("FullName", FormParts.Box());
    private readonly TextBox _nameHindi = Named("NameHindi", FormParts.Box());
    private readonly DatePicker _born = Named("Born", FormParts.Date());
    private readonly ComboBox _gender = Named("GenderBox", FormParts.List(Enum.GetValues<Gender>().Cast<object>()));
    private readonly TextBox _category = Named("Category", FormParts.Box(longest: 50));
    private readonly TextBox _blood = Named("BloodGroup", FormParts.Box(longest: 10));
    private readonly TextBox _srn = Named("Srn", FormParts.Box(longest: 30));
    private readonly TextBox _address = Named("Address", FormParts.Box(longest: 300));
    private readonly PhotoChoice _photo;
    private readonly List<ParentRow> _parents = [];
    private readonly TextBox _number = Named("AdmissionNo", FormParts.Box());
    private readonly DatePicker _admitted;
    private readonly ComboBox _class = Named("ClassBox", FormParts.List([]));
    private readonly ComboBox _stream = Named("StreamBox", FormParts.List([]));
    private readonly ComboBox _section = Named("SectionBox", FormParts.List([]));
    private readonly TextBox _school = Named("PreviousSchool", FormParts.Box());
    private readonly TextBlock _noSection = FormParts.Text(string.Empty, "Label");
    private readonly StackPanel _subjects = new() { Visibility = Visibility.Collapsed };
    private readonly WrapPanel _subjectList = new();
    private readonly StackPanel _siblings = new() { Name = "Siblings" };
    private readonly StackPanel _fees = new() { Name = "Fees" };
    private readonly TextBlock _feesStart = Named("FeesStart", FormParts.Text(string.Empty, "Label", 12));
    private readonly FieldLabel _bornField;
    private readonly FieldLabel _srnField;
    private readonly FieldLabel _admittedField;
    private readonly FieldLabel _classField;
    private readonly FieldLabel _streamField;
    private readonly FieldLabel _cardField;
    private readonly CardAddressBox _card = new(null, string.Empty);
    private readonly ComboBox? _house;
    private readonly ComboBox? _busStop;
    private readonly IReadOnlyList<(long Id, string Text)>? _busStops;

    // Which parent is the main contact follows the phones until the user chooses.
    private bool _mainChosen;

    public AdmissionForm(
        StudentParts parts, CurrentUser user, IReadOnlyList<SectionChoice> sections, IReadOnlyList<HouseChoice>? houses = null,
        IReadOnlyList<(long Id, string Text)>? busStops = null)
        : base("New admission", "Save")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(sections);
        _parts = parts;
        _user = user;
        _choices = sections.Where(section => section.InUse).ToList();
        _admitted = Named("Admitted", FormParts.Date(parts.Clock.Today));
        _photo = new PhotoChoice(null, kinds => ChooseFile!(kinds)) { Width = 150, Margin = new Thickness(16, 0, 0, 0) };
        _photo.Chosen += (_, _) => Typed();

        var student = Boxes();
        Put(student, "Full name", _name, () => Missing(_name.Text, StudentMessages.NoName) ?? WrongLetters(_name.Text));
        Put(student, "Name in Hindi", _nameHindi, () => WrongLetters(_nameHindi.Text), optional: true);
        _bornField = Put(student, "Date of birth", _born, () => DayOf(_born) is not { } day ? StudentMessages.NoBirthDate
            : day > parts.Clock.Today ? StudentMessages.FutureBirthDate
            : null);
        Put(student, "Gender", _gender, () => _gender.SelectedItem is null ? StudentMessages.NoGender : null);
        Put(student, "Category", _category, optional: true);
        Put(student, "Blood group", _blood, optional: true);
        _srnField = Put(student, "SRN or APAAR ID", _srn, optional: true);
        Put(student, "Address", _address, optional: true);

        // The short address for the ID card follows the full one until the user types in it (TASK-087).
        _cardField = Put(student, "Address for ID card", _card, () => _card.Problem(_address.Text));
        _address.TextChanged += (_, _) => _card.Follow(_address.Text);

        if (houses is not null)
        {
            _house = HousePick.Make(houses, null);
            Put(student, "House", _house, optional: true);
        }

        if (busStops is { Count: > 0 })
        {
            _busStops = busStops;
            _busStop = FormParts.List(new object[] { "No bus" }.Concat(busStops.Select(stop => (object)stop.Text)), "No bus");
            _busStop.Name = "BusStop";
            Put(student, "Bus stop", _busStop, optional: true);
        }

        var who = new Grid();
        who.ColumnDefinitions.Add(new ColumnDefinition());
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        who.Children.Add(student);
        who.Children.Add(_photo);
        Grid.SetColumn(_photo, 1);
        AddCard("Student", who);

        var parents = Boxes(4);

        foreach (var relation in Enum.GetValues<ParentRelation>())
        {
            AddParent(parents, relation);
        }

        AddCard("Parents", parents);

        var place = Boxes();
        _number.IsReadOnly = true;
        _number.IsTabStop = false;
        Put(place, "Admission number", _number);
        _admittedField = Put(place, "Admission date", _admitted, () =>
            DayOf(_admitted) is not { } day ? StudentMessages.NoAdmissionDate
            : day < DayOf(_born) ? StudentMessages.AdmittedBeforeBirth
            : null);
        Put(place, "Previous school", _school, optional: true);
        _classField = Put(place, "Class", _class, () => _class.SelectedItem is null ? "Choose the class." : null);
        _streamField = Put(place, "Stream", _stream, () =>
            _stream.Items.Count > 0 && _stream.SelectedItem is null ? "Choose the stream." : null);
        _streamField.Visibility = Visibility.Collapsed;
        Put(place, "Section", _section, () => _section.IsEnabled && _section.SelectedItem is null ? "Choose the section." : null);
        _subjects.Children.Add(FormParts.Text("Optional subjects", "Label", 8));
        _subjects.Children.Add(_subjectList);
        var classCard = new StackPanel();
        classCard.Children.Add(place);
        classCard.Children.Add(_noSection);
        classCard.Children.Add(_subjects);
        AddCard("Class", classCard);

        var money = new StackPanel();
        money.Children.Add(_siblings);
        money.Children.Add(_fees);
        AddCard("Fees for this year", money);
        _feesStart.Visibility = Visibility.Collapsed;
        Fields.Children.Add(_feesStart);

        _class.ItemsSource = _choices.DistinctBy(one => one.ClassId).Select(one => new Pick<long>(one.ClassId, one.ClassName)).ToList();
        _section.IsEnabled = false;
        _class.SelectionChanged += (_, _) => FillStreams();
        _stream.SelectionChanged += (_, _) => FillSections();
        _section.SelectionChanged += (_, _) => FillSubjects();
        ShowSiblings([], false);
        Opened();
    }

    /// <summary>Asks for a file, given the kinds.</summary>
    public required Func<string, string?> ChooseFile { get; init; }

    public override string DoneText => string.Empty;

    /// <summary>What the last save did.</summary>
    public AdmitOutcome? Outcome { get; private set; }

    /// <summary>Save although these may be the same student: staff have seen them.</summary>
    public bool ContinueAnyway { get; set; }

    /// <summary>The section chosen, such as "Class 5 A".</summary>
    public string ClassName => Section is { } section ? $"{section.GroupName} {section.Name}" : string.Empty;

    public string StudentName => TextCleaner.Clean(_name.Text);

    /// <summary>What decides the fees.</summary>
    internal AdmissionPlan Plan => new(
        Section?.Id, DayOf(_admitted), DayOf(_born) is { } born && born <= _parts.Clock.Today ? born : null, SiblingIds);

    internal DuplicateSearch Search => new(_name.Text, _nameHindi.Text, DayOf(_born), Phones, _srn.Text);

    /// <summary>The complete phone numbers.</summary>
    internal IReadOnlyList<string> Phones => _parents
        .Select(parent => PhoneNumber.TryDigits(parent.Phone.Text, out var digits) ? digits : string.Empty)
        .Where(digits => digits.Length > 0)
        .Distinct()
        .ToList();

    private SectionChoice? Section => (_section.SelectedItem as Pick<SectionChoice>)?.Value;

    private List<long> SiblingIds => _siblings.Children.OfType<CheckBox>()
        .Where(tick => tick.IsChecked == true).Select(tick => (long)tick.Tag).ToList();

    public void FocusFirst() => _name.Focus();

    public override async Task<Result> SaveAsync()
    {
        var saved = await new AdmitStudentAction(_parts.Store, _parts.Photos, _parts.Clock).RunAsync(
            _user,
            new Admission(
                new StudentDetails(
                    _name.Text, _nameHindi.Text, DayOf(_born), (Gender?)_gender.SelectedItem, DayOf(_admitted), _category.Text,
                    _blood.Text, _srn.Text, _address.Text, _school.Text, _house is null ? null : HousePick.Chosen(_house),
                    _card.Text, _card.ByHand),
                _parents.Select(parent => parent.Read()).ToList(),
                Section?.Id,
                _subjectList.Children.OfType<CheckBox>().Where(tick => tick.IsChecked == true).Select(tick => (long)tick.Tag).ToList(),
                SiblingIds,
                _photo.Photo,
                BusStopId: _busStop is { SelectedIndex: > 0 } ? _busStops![_busStop.SelectedIndex - 1].Id : null),
            ContinueAnyway);
        Outcome = saved.IsSuccess ? saved.Value : null;
        return saved;
    }

    internal void ShowNumber(AdmissionPreview shown)
    {
        _number.Text = shown.AdmissionNo;
        _noSection.Text = _choices.Count == 0
            ? "No class has a section yet. The principal or an admin adds sections in Settings."
            : shown.ClassesWithoutSection.Count > 0
                ? $"Not in this list, because they have no section yet: {string.Join(", ", shown.ClassesWithoutSection)}. The principal or an admin adds sections in Settings."
                : string.Empty;
        _noSection.Visibility = _noSection.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowFeesStart(shown.FeesStartLater, shown.FeesStartIsYear);
    }

    /// <summary>Why the fees begin later than the admission (DEC-101), or nothing.</summary>
    internal void ShowFeesStart(DateOnly? month, bool isYear = false)
    {
        var why = isYear ? "the start of this school year" : "the month this school began using the program";
        _feesStart.Text = month is { } start
            ? $"Fees start from {start.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}, {why}. Anything owed before that is entered as previous dues."
            : string.Empty;
        _feesStart.Visibility = month is null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ShowFees(UIElement content)
    {
        _fees.Children.Clear();
        _fees.Children.Add(FormParts.Text("What this class costs", "Label", 4));
        _fees.Children.Add(content);
    }

    /// <summary>Students with the same phone. One that was ticked stays ticked.</summary>
    /// <param name="looked">False while there is no complete phone number to look for.</param>
    internal void ShowSiblings(IReadOnlyList<StudentSummary> found, bool looked)
    {
        var ticked = SiblingIds;
        var had = _siblings.Children.OfType<CheckBox>().FirstOrDefault(tick => tick.IsKeyboardFocusWithin)?.Tag;
        _siblings.Children.Clear();
        _siblings.Children.Add(FormParts.Text("Brothers and sisters", "Label", 4));

        if (found.Count == 0)
        {
            _siblings.Children.Add(FormParts.Text(
                looked ? "No other student has this phone number." : "Shown here once a parent's phone number is typed.", below: 12));
        }
        else
        {
            _siblings.Children.Add(FormParts.Text("These students have the same phone number. Tick the brothers and sisters.", below: 8));

            foreach (var one in found)
            {
                var tick = FormParts.Tick(string.Empty, ticked.Contains(one.Id));

                // The line goes onto a second line in a narrow window, it is not cut (Issue 253).
                tick.Content = new TextBlock { Text = Describe(one), TextWrapping = TextWrapping.Wrap };
                tick.Tag = one.Id;
                _siblings.Children.Add(tick);

                if (Equals(had, one.Id))
                {
                    tick.Focus();
                }
            }

            _siblings.Children.Add(new Border { Height = 8 });
        }


        if (!ticked.SequenceEqual(SiblingIds))
        {
            Typed();
        }
    }

    internal static string Describe(StudentSummary one) => string.Join(", ", new[]
    {
        one.Name, one.ClassName, $"admission no. {one.AdmissionNo}", $"born {IndianFormat.Date(one.DateOfBirth)}",
    }.Where(part => part.Length > 0));

    protected override string Snapshot() => string.Join(
        '\u001f',
        new object?[]
            {
                _name.Text, _nameHindi.Text, _born.SelectedDate, _gender.SelectedItem, _category.Text, _blood.Text, _srn.Text,
                _address.Text, _photo.Photo?.Length, _admitted.SelectedDate, Chosen(_class), Chosen(_stream), Section?.Id, _school.Text,
                _card.Text, _card.ByHand, _house is null ? null : HousePick.Chosen(_house),
            }
            .Concat(_parents.Select(parent => parent.Read()))
            .Concat(_subjectList.Children.OfType<CheckBox>().Where(tick => tick.IsChecked == true).Select(tick => tick.Tag))
            .Concat(SiblingIds.Cast<object?>()));

    protected override FieldLabel? FieldFor(string message) => message switch
    {
        StudentMessages.FutureBirthDate => _bornField,
        IdCardAddress.Empty or IdCardAddress.TooLong => _cardField,
        NoSection => _classField,
        _ when message.StartsWith("The admission date", StringComparison.Ordinal) => _admittedField,
        _ when message.Contains("SRN", StringComparison.Ordinal) => _srnField,
        _ => null,
    };

    // The boxes stand in 3 columns (4 for the parents) as before; in a narrow window there are fewer columns, so no box is narrower than 150 (Issue 253).
    private static FlowGrid Boxes(int columns = 3) => new() { Columns = columns, Least = 150 };

    private void AddCard(string heading, UIElement content)
    {
        var card = FormParts.Card(heading, content);
        card.Margin = new Thickness(0, 0, 0, 16);
        Fields.Children.Add(card);
    }

    private FieldLabel Put(
        Panel into, string label, FrameworkElement box, Func<string?>? check = null, bool optional = false,
        Func<string?>? onSave = null)
    {
        var field = Add(label, box, check, optional, into, onSave);
        field.Margin = new Thickness(0, 0, 16, 8);
        return field;
    }

    private void AddParent(Panel into, ParentRelation relation)
    {
        var parent = new ParentRow(relation);
        _parents.Add(parent);
        var whose = relation switch
        {
            ParentRelation.Father => "Father",
            ParentRelation.Mother => "Mother",
            _ => "Guardian",
        };

        // One parent is enough, so an empty row is wrong only if every row is empty, and only on Save.
        Put(
            into, $"{whose}'s name", parent.Name,
            () => parent.IsUnused ? null : Missing(parent.Name.Text, StudentMessages.NoParentName) ?? WrongLetters(parent.Name.Text),
            onSave: () => parent == _parents[0] && _parents.TrueForAll(one => one.IsUnused) ? StudentMessages.NoParent : null);
        Put(
            into, $"{whose}'s phone", parent.Phone,
            () => string.IsNullOrWhiteSpace(parent.Phone.Text) || PhoneNumber.TryDigits(parent.Phone.Text, out _) ? null : StudentMessages.WrongPhone,
            onSave: () => parent.Phone.Text.Trim().Length == 0 && NeedsPhone(parent) ? StudentMessages.NoMainPhone : null);
        Put(into, $"{whose}'s occupation", parent.Occupation, optional: true);
        into.Children.Add(parent.Main);

        AutomationProperties.SetName(parent.Main, $"{whose} is the main contact");
        parent.Main.Click += (_, _) => _mainChosen = true;
        parent.Phone.TextChanged += (_, _) => FollowPhones();
    }

    // The one chosen, or the first parent named if no phone was typed at all.
    private bool NeedsPhone(ParentRow parent) => _parents.Exists(one => one.Main.IsChecked == true)
        ? parent.Main.IsChecked == true
        : parent == _parents.Find(one => !one.IsUnused);

    private void FollowPhones()
    {
        if (_mainChosen)
        {
            return;
        }

        var first = _parents.Find(parent => !string.IsNullOrWhiteSpace(parent.Phone.Text));

        foreach (var parent in _parents)
        {
            parent.Main.IsChecked = parent == first;
        }
    }

    // Two streams of one class can both have a section A.
    private void FillStreams()
    {
        var streams = Of(Chosen(_class)).DistinctBy(one => one.StreamId)
            .Select(one => new Pick<long?>(one.StreamId, one.StreamId is null ? "No stream" : one.GroupName[one.ClassName.Length..].Trim()))
            .ToList();
        var asks = streams.Count > 0 && (streams.Count > 1 || streams[0].Value is not null);
        _stream.ItemsSource = asks ? streams : null;
        _streamField.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
        _streamField.Error = string.Empty;

        if (streams.Count == 1 && asks)
        {
            _stream.SelectedIndex = 0;
        }

        FillSections();
    }

    private void FillSections()
    {
        var sections = _stream.Items.Count > 0 && _stream.SelectedItem is null
            ? []
            : Of(Chosen(_class))
                .Where(one => _stream.Items.Count == 0 || one.StreamId == (_stream.SelectedItem as Pick<long?>)?.Value)
                .Select(one => new Pick<SectionChoice>(one, one.Name)).ToList();
        _section.ItemsSource = sections;
        _section.IsEnabled = sections.Count > 0;

        // Nothing to choose from one.
        _section.SelectedIndex = sections.Count == 1 ? 0 : -1;
        FillSubjects();
    }

    private void FillSubjects()
    {
        _subjectList.Children.Clear();

        foreach (var subject in Section?.OptionalSubjects ?? [])
        {
            var tick = FormParts.Tick(subject.Name);
            tick.Tag = subject.Id;
            tick.Margin = new Thickness(0, 0, 24, 8);
            _subjectList.Children.Add(tick);
        }

        _subjects.Visibility = _subjectList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private IEnumerable<SectionChoice> Of(long? classId) => _choices.Where(one => one.ClassId == classId);

    private static long? Chosen(ComboBox box) => box.SelectedItem switch
    {
        Pick<long> one => one.Value,
        Pick<long?> one => one.Value,
        _ => null,
    };

    private static T Named<T>(string name, T box)
        where T : FrameworkElement
    {
        box.Name = name;
        return box;
    }

    /// <summary>The boxes of the father, the mother or the guardian.</summary>
    private sealed class ParentRow(ParentRelation relation)
    {
        public TextBox Name { get; } = Named($"{relation}Name", FormParts.Box());

        public TextBox Phone { get; } = Named($"{relation}Phone", FormParts.Box(longest: 20));

        public TextBox Occupation { get; } = Named($"{relation}Occupation", FormParts.Box());

        public RadioButton Main { get; } = Named(
            $"{relation}Main",
            new RadioButton
            {
                Content = "Main contact",
                GroupName = "MainContact",
                // Beside the boxes, below the height of their labels.
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 24, 0, 0),
            }.With("Dot"));

        public bool IsUnused =>
            string.IsNullOrWhiteSpace(Name.Text) && string.IsNullOrWhiteSpace(Phone.Text) && string.IsNullOrWhiteSpace(Occupation.Text);

        public ParentDetails Read() => new(relation, Name.Text, Phone.Text, Main.IsChecked == true, Occupation.Text);
    }
}
