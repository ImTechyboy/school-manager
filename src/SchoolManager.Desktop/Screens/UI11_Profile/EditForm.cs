using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>Reads a file that the user chose.</summary>
internal static class ChosenFile
{
    /// <summary>Null, with the reason, if it cannot be read or is larger than allowed.</summary>
    public static byte[]? Read(string path, long largest, string tooLarge, out string problem)
    {
        problem = string.Empty;

        try
        {
            if (new FileInfo(path).Length <= largest)
            {
                return File.ReadAllBytes(path);
            }

            problem = tooLarge;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            problem = "This file could not be opened. Close it in other programs and try again.";
        }

        return null;
    }
}

/// <summary>The photo of a student, with the button that chooses another.</summary>
internal sealed class PhotoChoice : StackPanel
{
    private const long Largest = 30 * 1024 * 1024;

    private readonly Border _picture = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _words = FormParts.Text(string.Empty, "Label", 8);
    private readonly Func<string, string?> _ask;

    public PhotoChoice(byte[]? saved, Func<string, string?> ask)
    {
        _ask = ask;
        _picture.Child = StudentWords.Photo(saved, 96);
        var choose = FormParts.Button("Choose photo", "SecondButton", Choose);
        choose.Name = "ChoosePhoto";
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_picture);
        Children.Add(_words);
        Children.Add(choose);
    }

    public event EventHandler? Chosen;

    /// <summary>The new photo. Null while none was chosen.</summary>
    public byte[]? Photo { get; private set; }

    private void Choose()
    {
        if (_ask("Pictures|*.jpg;*.jpeg;*.png") is not { } path)
        {
            return;
        }

        var photo = ChosenFile.Read(path, Largest, "This photo is too large. Choose one below 30 MB.", out var problem);

        if (photo is not null && Pictures.From(photo, 200) is null)
        {
            (photo, problem) = (null, "This file is not a photo the app can read.");
        }

        _words.Text = problem;

        if (photo is not null)
        {
            Photo = photo;
            _picture.Child = StudentWords.Photo(photo, 96);
            _words.Text = "This photo is saved when you press Save.";
            Chosen?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>The details, the photo, the parents and the optional subjects of a student.</summary>
public sealed class EditForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _saved;
    private readonly TextBox _name;
    private readonly TextBox _nameHindi;
    private readonly DatePicker _born;
    private readonly ComboBox _gender;
    private readonly DatePicker _admitted;
    private readonly TextBox _category;
    private readonly TextBox _blood;
    private readonly TextBox _srn;
    private readonly TextBox _address;
    private readonly TextBox _school;
    private readonly FieldLabel _bornField;
    private readonly FieldLabel _admittedField;
    private readonly FieldLabel _srnField;
    private readonly FieldLabel _cardField;
    private readonly CardAddressBox _card;
    private readonly ComboBox? _house;
    private readonly PhotoChoice _photo;
    private readonly List<ParentBoxes> _parents = [];
    private readonly StackPanel _parentList = new();
    private readonly List<CheckBox> _subjects = [];

    public EditForm(
        StudentParts parts, CurrentUser user, StudentProfile saved, IReadOnlyList<SectionChoice> sections,
        IReadOnlyList<HouseChoice>? houses = null)
        : base("Edit student", "Save")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(saved);
        _parts = parts;
        _user = user;
        _saved = saved;
        var student = saved.Student;
        _name = Named("FullName", FormParts.Box(student.FullName));
        _nameHindi = Named("NameHindi", FormParts.Box(student.NameHindi));
        _born = Named("Born", FormParts.Date(student.DateOfBirth));
        _gender = Named("GenderBox", FormParts.List(Enum.GetValues<Gender>().Cast<object>(), student.Gender));
        _admitted = Named("Admitted", FormParts.Date(student.AdmissionDate));
        _category = Named("Category", FormParts.Box(student.Category, 50));
        _blood = Named("BloodGroup", FormParts.Box(student.BloodGroup, 10));
        _srn = Named("Srn", FormParts.Box(student.SrnApaarId, 30));
        _address = Named("Address", FormParts.Box(student.Address, 300));
        _school = Named("PreviousSchool", FormParts.Box(student.PreviousSchool));

        Add("Full name", _name, () => Missing(_name.Text, StudentMessages.NoName) ?? WrongLetters(_name.Text));
        Add("Name in Hindi", _nameHindi, () => WrongLetters(_nameHindi.Text), optional: true);
        _bornField = Add("Date of birth", _born, () => DayOf(_born) is not { } day ? StudentMessages.NoBirthDate
            : day > parts.Clock.Today ? StudentMessages.FutureBirthDate
            : null);
        Add("Gender", _gender, () => _gender.SelectedItem is null ? StudentMessages.NoGender : null);
        _admittedField = Add("Admission date", _admitted, () => DayOf(_admitted) is not { } day ? StudentMessages.NoAdmissionDate
            : day < DayOf(_born) ? StudentMessages.AdmittedBeforeBirth
            : null);
        Add("Category", _category, optional: true);
        Add("Blood group", _blood, optional: true);
        _srnField = Add("SRN or APAAR ID", _srn, optional: true);
        Add("Address", _address, optional: true);

        // The short address for the ID card follows the full one until a user has typed it (TASK-087).
        _card = new CardAddressBox(student, student.Address ?? string.Empty);
        _cardField = Add("Address for ID card", _card, () => _card.Problem(_address.Text));
        _address.TextChanged += (_, _) => _card.Follow(_address.Text);

        if (houses is not null)
        {
            _house = HousePick.Make(houses, student.HouseId);
            Add("House", _house, optional: true);
        }

        Add("Previous school", _school, optional: true);

        Fields.Children.Add(FormParts.Text("Photo", "SectionTitle", 8));
        _photo = new PhotoChoice(saved.Photo, kinds => ChooseFile!(kinds)) { Margin = new Thickness(0, 0, 0, 16) };
        _photo.Chosen += (_, _) => Typed();
        Fields.Children.Add(_photo);

        Fields.Children.Add(FormParts.Text("Parents", "SectionTitle", 8));
        Fields.Children.Add(_parentList);

        foreach (var parent in saved.Parents)
        {
            AddParent(parent);
        }

        var more = FormParts.Button("Add a parent", "SecondButton", () =>
        {
            AddParent(new ParentDetails(ParentRelation.Guardian, null, null)).Name.Focus();
            Typed();
        });
        more.Name = "AddParent";
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Margin = new Thickness(0, 0, 0, 16);
        Fields.Children.Add(more);

        // Those of the class the student is in now.
        var choices = saved is { Status: StudentStatus.Active, Place: { IsThisYear: true } place }
            ? sections.FirstOrDefault(section => section.Id == place.SectionId)?.OptionalSubjects ?? []
            : [];

        if (choices.Count > 0)
        {
            Fields.Children.Add(FormParts.Text("Optional subjects", "SectionTitle", 8));

            foreach (var subject in choices)
            {
                var tick = FormParts.Tick(subject.Name, saved.OptionalSubjects.Any(one => one.Id == subject.Id));
                tick.Tag = subject.Id;
                _subjects.Add(tick);
                Fields.Children.Add(tick);
            }
        }

        Opened();
    }

    /// <summary>Asks for a file, given the kinds.</summary>
    public required Func<string, string?> ChooseFile { get; init; }

    public override Task<Result> SaveAsync() => new EditStudentAction(_parts.Store, _parts.Photos, _parts.Clock).RunAsync(
        _user,
        new StudentChange(
            _saved.Id,
            _saved.RowVersion,
            _saved.Student with
            {
                FullName = _name.Text,
                NameHindi = _nameHindi.Text,
                DateOfBirth = DayOf(_born),
                Gender = (Gender?)_gender.SelectedItem,
                AdmissionDate = DayOf(_admitted),
                Category = _category.Text,
                BloodGroup = _blood.Text,
                SrnApaarId = _srn.Text,
                Address = _address.Text,
                PreviousSchool = _school.Text,

                // Without a house list the house stays as it was.
                HouseId = _house is null ? _saved.Student.HouseId : HousePick.Chosen(_house),
                IdCardAddress = _card.Text,
                IdCardAddressByHand = _card.ByHand,
            },
            _parents.Select(boxes => boxes.Read()).ToList(),
            _subjects.Count == 0 ? null : _subjects.Where(tick => tick.IsChecked == true).Select(tick => (long)tick.Tag).ToList(),
            Photo: _photo.Photo));

    protected override string Snapshot() => string.Join(
        '\u001f',
        new object?[]
            {
                _name.Text, _nameHindi.Text, _born.SelectedDate, _gender.SelectedItem, _admitted.SelectedDate, _category.Text,
                _blood.Text, _srn.Text, _address.Text, _school.Text, _photo.Photo?.Length, _card.Text, _card.ByHand,
                _house is null ? null : HousePick.Chosen(_house),
            }
            .Concat(_parents.Select(boxes => boxes.Read()))
            .Concat(_subjects.Select(tick => (object?)tick.IsChecked)));

    protected override FieldLabel? FieldFor(string message) => message switch
    {
        StudentMessages.FutureBirthDate => _bornField,
        StudentMessages.AdmittedBeforeBirth => _admittedField,
        IdCardAddress.Empty or IdCardAddress.TooLong => _cardField,
        _ when message.Contains("SRN", StringComparison.Ordinal) => _srnField,
        _ => null,
    };

    private ParentBoxes AddParent(ParentDetails parent)
    {
        var boxes = new ParentBoxes(parent);
        _parents.Add(boxes);
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        _parentList.Children.Add(card);
        Add("Relation", boxes.Relation, into: card);

        // A new parent left empty is not saved.
        bool Unused() => parent.Id is null && string.IsNullOrWhiteSpace(boxes.Name.Text) && string.IsNullOrWhiteSpace(boxes.Phone.Text);

        Add("Name", boxes.Name, () => Unused() ? null : Missing(boxes.Name.Text, StudentMessages.NoParentName) ?? WrongLetters(boxes.Name.Text), into: card);
        Add(
            "Phone",
            boxes.Phone,
            () => !string.IsNullOrWhiteSpace(boxes.Phone.Text) ? PhoneNumber.TryDigits(boxes.Phone.Text, out _) ? null : StudentMessages.WrongPhone
                : boxes.Main.IsChecked == true ? StudentMessages.NoMainPhone
                : null,
            into: card);
        Add("Occupation", boxes.Occupation, optional: true, into: card);
        card.Children.Add(boxes.Main);
        return boxes;
    }

    private static T Named<T>(string name, T box)
        where T : FrameworkElement
    {
        box.Name = name;
        return box;
    }

    /// <summary>The boxes of one parent.</summary>
    private sealed class ParentBoxes
    {
        private readonly ParentDetails _saved;

        public ParentBoxes(ParentDetails parent)
        {
            _saved = parent;
            Relation = FormParts.List(Enum.GetValues<ParentRelation>().Cast<object>(), parent.Relation);
            Name = FormParts.Box(parent.Name);
            Name.Name = "ParentName";
            Phone = FormParts.Box(parent.Phone, 20);
            Phone.Name = "ParentPhone";
            Occupation = FormParts.Box(parent.Occupation);
            Main = new RadioButton { Content = "Main contact", GroupName = "MainContact", IsChecked = parent.IsMain }.With("Dot");
        }

        public ComboBox Relation { get; }

        public TextBox Name { get; }

        public TextBox Phone { get; }

        public TextBox Occupation { get; }

        public RadioButton Main { get; }

        // The Hindi name and the email stay as they were saved.
        public ParentDetails Read() => _saved with
        {
            Relation = (ParentRelation)Relation.SelectedItem,
            Name = Name.Text,
            Phone = Phone.Text,
            Occupation = Occupation.Text,
            IsMain = Main.IsChecked == true,
        };
    }
}

/// <summary>One more paper of the student: a JPG, PNG or PDF.</summary>
public sealed class DocumentForm : StudentForm
{
    private const long Largest = 2 * 1024 * 1024;
    private const string NoFile = "Choose a file.";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _saved;
    private readonly TextBox _title = FormParts.Box();
    private readonly TextBlock _chosen = FormParts.Text("No file chosen.", "Label", 8);
    private readonly FieldLabel _titleField;
    private readonly FieldLabel _fileField;
    private DocumentFile? _file;

    public DocumentForm(StudentParts parts, CurrentUser user, StudentProfile saved)
        : base("Add document", "Save")
    {
        _parts = parts;
        _user = user;
        _saved = saved;
        _title.Name = "DocumentTitle";
        _titleField = Add("Name of the document", _title, () => Missing(_title.Text, StudentMessages.NoTitle));
        var choose = FormParts.Button("Choose file", "SecondButton", Choose);
        choose.Name = "ChooseFile";
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        _fileField = Add("File (JPG, PNG or PDF, up to 2 MB)", choose, () => _file is null ? NoFile : null);
        Fields.Children.Add(_chosen);
        Opened();
    }

    /// <summary>Asks for a file, given the kinds.</summary>
    public required Func<string, string?> ChooseFile { get; init; }

    public override string DoneText => "The document was added.";

    public override Task<Result> SaveAsync() => new EditStudentAction(_parts.Store, _parts.Photos, _parts.Clock).RunAsync(
        _user,
        new StudentChange(
            _saved.Id, _saved.RowVersion, _saved.Student, _saved.Parents, NewDocuments: [_file! with { Title = _title.Text }]));

    protected override string Snapshot() => $"{_title.Text}|{_file?.FileName}";

    protected override FieldLabel? FieldFor(string message) => message switch
    {
        StudentMessages.NoTitle => _titleField,
        StudentMessages.TooLarge or StudentMessages.WrongKind => _fileField,
        _ => null,
    };

    private void Choose()
    {
        if (ChooseFile("JPG, PNG or PDF|*.jpg;*.jpeg;*.png;*.pdf") is not { } path)
        {
            return;
        }

        var content = ChosenFile.Read(path, Largest, StudentMessages.TooLarge, out var problem);

        if (content is not null && FileKind.MimeType(content) is null)
        {
            (content, problem) = (null, StudentMessages.WrongKind);
        }

        _file = content is null ? null : new DocumentFile(string.Empty, Path.GetFileName(path), content);
        _fileField.Error = problem;
        _chosen.Text = _file?.FileName ?? "No file chosen.";
        Typed();
    }
}
