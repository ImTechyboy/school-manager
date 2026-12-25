using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Shell;

/// <summary>What the user chose in the quick search.</summary>
public abstract record SearchHit;

public sealed record StudentHit(StudentRow Student) : SearchHit;

/// <summary>Collect a fee from this student.</summary>
public sealed record CollectHit(StudentRow Student) : SearchHit;

public sealed record ReceiptHit(ReceiptRow Receipt) : SearchHit;

public sealed record PlaceHit(SearchPlace Place) : SearchHit;

/// <summary>
/// UI-09: students, receipts and screens. Up and Down choose, and Enter opens the chosen line. Ctrl+Enter
/// on a student opens Collect fee, for those who take fees.
/// </summary>
public partial class QuickSearch : UserControl
{
    public const string NothingFound = "Nothing matches. Check the name or number.";

    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(150);

    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly List<(SearchHit Hit, Border Line)> _found = [];
    private SearchQuery? _query;
    private CurrentUser? _user;
    private Task _search = Task.CompletedTask;
    private int _at;
    private int _asked;
    private Point? _mouse;

    public QuickSearch()
    {
        InitializeComponent();
        Box.TextChanged += (_, _) =>
        {
            // An answer to the old letters, or an Enter that waits for it, no longer counts.
            _asked++;
            _typing.Stop();
            _typing.Start();
        };
        Box.PreviewKeyDown += OnKey;
        Beside.MouseDown += (_, _) => CloseAsked?.Invoke(this, EventArgs.Empty);
        Unloaded += (_, _) => _typing.Stop();
        _typing.Tick += (_, _) => Search();
    }

    public event EventHandler<SearchHit>? Chosen;

    public event EventHandler? CloseAsked;

    /// <summary>What is typed has been looked for, and the answer is shown.</summary>
    public bool IsReady => !_typing.IsEnabled && _search.IsCompleted;

    private bool MayCollect => RolePermissions.For(_user!.Role, CollectFeeAction.Permission) == Grant.Yes;

    private bool MaySeeReceipts => RolePermissions.For(_user!.Role, ReadReceiptsAction.Permission) == Grant.Yes;

    public void Start(ISearchQueries queries, CurrentUser user)
    {
        _query = new SearchQuery(queries);
        _user = user;
        Keys.Text = MayCollect ? "Enter opens it. Ctrl+Enter on a student opens Collect fee." : "Enter opens it.";
    }

    /// <summary>Opens empty, with the cursor in the box.</summary>
    public void Open()
    {
        Box.Text = string.Empty;
        Visibility = Visibility.Visible;
        Search();
        UpdateLayout();
        Box.Focus();
    }

    public void Close()
    {
        _asked++;
        _typing.Stop();
        _found.Clear();
        Lines.Children.Clear();
        Visibility = Visibility.Collapsed;
    }

    private void Search()
    {
        _typing.Stop();
        _search = SearchAsync(++_asked, Box.Text.Trim());
    }

    private async Task SearchAsync(int asked, string text)
    {
        if (text.Length == 0)
        {
            Show(null, []);
            Lines.Children.Add(ResultLine.Words(MaySeeReceipts
                ? "Type a name, admission number, phone or receipt number."
                : "Type a name, admission number or phone."));
            return;
        }

        var reading = _query!.RunAsync(_user!, text);

        // The old lines stay for a short wait, so that the list does not blink at every letter.
        if (await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading && asked == _asked)
        {
            Show(null, []);
            Lines.Children.Add(ResultLine.Words("Searching..."));
        }

        var read = await reading;

        // Only the answer to the last question is shown.
        if (asked != _asked)
        {
            return;
        }

        var places = Navigation.Find(_user!.Role, text).Take(SearchQuery.MostShown).ToList();
        Show(read.IsSuccess ? read.Value : null, places);

        if (!read.IsSuccess)
        {
            Lines.Children.Insert(0, ResultLine.Words(read.Error!.Message));
        }
        else if (_found.Count == 0)
        {
            Lines.Children.Add(ResultLine.Words(NothingFound));
        }

        if (_found.Count > 0)
        {
            Point(0);
        }
    }

    private void Show(SearchResult? found, IReadOnlyList<SearchPlace> places)
    {
        _found.Clear();
        Lines.Children.Clear();
        _at = 0;
        AutomationProperties.SetHelpText(Box, string.Empty);
        Scroll.ScrollToTop();
        Group("Students", found?.Students.Rows.Select(row => ((SearchHit)new StudentHit(row), Line(row))), found?.Students.More ?? 0);
        Group("Receipts", found?.Receipts.Rows.Select(row => ((SearchHit)new ReceiptHit(row), Line(row))), found?.Receipts.More ?? 0);
        Group("Screens", places.Select(place => ((SearchHit)new PlaceHit(place), ResultLine.Make(place.Title, [], 0))), 0);
    }

    private void Group(string heading, IEnumerable<(SearchHit Hit, Border Line)>? hits, int more)
    {
        if (hits?.ToList() is not { Count: > 0 } all)
        {
            return;
        }

        var title = FormParts.Text(heading, "Label");
        title.Margin = new Thickness(8, Lines.Children.Count == 0 ? 0 : 8, 8, 4);
        title.FontWeight = FontWeights.SemiBold;
        Lines.Children.Add(title);

        foreach (var hit in all)
        {
            var at = _found.Count;
            hit.Line.MouseMove += (_, e) => OnMouse(at, e);
            hit.Line.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                Chosen?.Invoke(this, hit.Hit);
            };
            _found.Add(hit);
            Lines.Children.Add(hit.Line);
        }

        if (more > 0)
        {
            Lines.Children.Add(ResultLine.Words($"And {IndianFormat.Count(more)} more. Type more to find them."));
        }
    }

    private static Border Line(StudentRow row) => ResultLine.Make(
        string.IsNullOrEmpty(row.NameHindi) ? row.Name : $"{row.Name}  {row.NameHindi}",
        [row.Status == StudentStatus.Active ? null : StudentWords.Of(row.Status), row.AdmissionNo, row.Phone, row.ClassName],
        // A long class name is cut at the end, so it comes last.
        share: 4);

    private static Border Line(ReceiptRow row) => ResultLine.Make(
        $"{row.Number}  {row.Student}",
        [row.Status == ReceiptStatus.Valid ? null : row.Status.ToString(), IndianFormat.Date(row.Date), IndianFormat.Rupees(row.Total)],
        share: 2);

    // Lines that move under a resting mouse, while the keys scroll them, do not count.
    private void OnMouse(int at, MouseEventArgs e)
    {
        var place = e.GetPosition(this);

        if (_mouse is { } last && last != place && at != _at)
        {
            Point(at);
        }

        _mouse = place;
    }

    private void Point(int at)
    {
        _at = at;

        for (var i = 0; i < _found.Count; i++)
        {
            ResultLine.Mark(_found[i].Line, i == at);
        }

        _found[at].Line.BringIntoView();
        AutomationProperties.SetHelpText(Box, _found[at].Hit switch
        {
            StudentHit hit => $"Student {hit.Student.Name}, {hit.Student.AdmissionNo}, {hit.Student.ClassName}",
            ReceiptHit hit => $"Receipt {hit.Receipt.Number}, {hit.Receipt.Student}",
            PlaceHit hit => $"Screen {hit.Place.Title}",
            _ => string.Empty,
        });
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up)
        {
            e.Handled = true;

            if (_found.Count > 0)
            {
                Point((_at + (e.Key == Key.Down ? 1 : _found.Count - 1)) % _found.Count);
            }
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;

            if (!e.IsRepeat)
            {
                await TakeAsync(collect: Keyboard.Modifiers == ModifierKeys.Control);
            }
        }
    }

    /// <summary>Enter, or Ctrl+Enter.</summary>
    public async Task TakeAsync(bool collect)
    {
        // Pressed before the app has looked for the last letters.
        if (_typing.IsEnabled)
        {
            Search();
        }

        var asked = _asked;
        await _search;

        if (asked != _asked || _found.Count == 0)
        {
            return;
        }

        var hit = _found[_at].Hit;

        if (!collect)
        {
            Chosen?.Invoke(this, hit);
        }
        else if (hit is StudentHit { Student: var student } && MayCollect)
        {
            Chosen?.Invoke(this, new CollectHit(student));
        }
    }
}
