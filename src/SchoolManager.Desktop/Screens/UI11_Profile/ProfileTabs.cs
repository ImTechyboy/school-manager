using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>What is known about the student, in cards.</summary>
internal sealed class DetailsTab : UserControl
{
    /// <param name="link">Links a brother or sister. Null for a role that may not edit students.</param>
    /// <param name="remove">Takes one out of the group. Null for the same roles.</param>
    public DetailsTab(StudentProfile student, Action<Button>? link, Func<StudentSummary, Task>? remove)
    {
        Focusable = false;
        var details = student.Student;
        var cards = new WrapPanel();

        void Card(string heading, StackPanel facts) =>
            cards.Children.Add(new Border { Width = 340, Margin = new Thickness(0, 0, 12, 12), Child = FormParts.Card(heading, facts) });

        var who = new StackPanel();
        FormParts.Facts(
            who,
            ("Full name", details.FullName),
            ("Name in Hindi", details.NameHindi),
            ("Date of birth", Day(details.DateOfBirth)),
            ("Gender", details.Gender?.ToString()),
            ("Admission date", Day(details.AdmissionDate)),
            ("Category", details.Category),
            ("Blood group", details.BloodGroup),
            ("SRN or APAAR ID", details.SrnApaarId),
            ("Address", details.Address),
            ("ID card address", CardAddressFact(details)),
            ("House", student.House),
            ("Previous school", details.PreviousSchool));
        Card("Student", who);

        var parents = new StackPanel();

        foreach (var parent in student.Parents.OrderByDescending(parent => parent.IsMain))
        {
            var name = parent.NameHindi is null ? parent.Name : $"{parent.Name} ({parent.NameHindi})";
            FormParts.Facts(
                parents,
                (parent.IsMain ? $"{parent.Relation}, main contact" : parent.Relation.ToString(), name),
                ("Phone", parent.Phone),
                ("Occupation", parent.Occupation),
                ("Email", parent.Email));
        }

        Card("Parents", parents);

        var place = new StackPanel();
        FormParts.Facts(
            place,
            ("Class", student.Place?.ClassName),
            ("School year", student.Place?.Year),
            ("Roll number", student.Place?.RollNo is { } roll ? IndianFormat.Count(roll) : null),
            ("Joined on", Day(student.Place?.JoinedOn)),
            ("Optional subjects", string.Join(", ", student.OptionalSubjects.Select(subject => subject.Name))),
            ("Left on", Day(student.LeftOn)),
            ("Reason for leaving", student.LeftReason));
        Card("Class", place);

        // A teacher is not told about children of other classes.
        if (student.Siblings is { } siblings)
        {
            var family = new StackPanel();

            foreach (var sibling in siblings)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

                if (remove is not null)
                {
                    var button = FormParts.Button("Remove", "QuietButton", async () => await remove(sibling));
                    button.Name = "RemoveSibling";
                    System.Windows.Automation.AutomationProperties.SetName(button, $"Remove {sibling.Name} from the brothers and sisters");
                    DockPanel.SetDock(button, Dock.Right);
                    row.Children.Add(button);
                }

                var words = new StackPanel();
                words.Children.Add(FormParts.Text(sibling.Name));
                words.Children.Add(FormParts.Text($"{sibling.ClassName}  ·  Admission no. {sibling.AdmissionNo}", "Label"));
                row.Children.Add(words);
                family.Children.Add(row);
            }

            if (siblings.Count == 0)
            {
                family.Children.Add(FormParts.Text("None in this school.", "Label"));
            }

            if (link is not null)
            {
                Button? button = null;
                button = FormParts.Button("Link", "SecondButton", () => link(button!));
                button.Name = "LinkSibling";
                button.HorizontalAlignment = HorizontalAlignment.Left;
                button.Margin = new Thickness(0, 8, 0, 0);
                System.Windows.Automation.AutomationProperties.SetName(button, "Link a brother or sister");
                family.Children.Add(button);
            }

            Card("Brothers and sisters", family);
        }

        Content = cards;
    }

    private static string? Day(DateOnly? day) => day is { } date ? IndianFormat.Date(date) : null;

    // A copy that nobody has checked says so, so that it is fixed before the cards are printed (TASK-087).
    private static string? CardAddressFact(StudentDetails details) =>
        string.IsNullOrEmpty(details.IdCardAddress)
            ? details.IdCardAddressCheck ? "Not filled in. Check it." : null
            : details.IdCardAddressCheck ? $"{details.IdCardAddress} (check it)" : details.IdCardAddress;
}

/// <summary>One fee of the table.</summary>
public sealed record FeeLine(StudentFeeLine Fee, DateOnly Today)
{
    public string Type => Fee.FeeType;

    public string Period => Fee.Period;

    public string Due => IndianFormat.Date(Fee.DueOn);

    public string Net => IndianFormat.Rupees(Fee.Net);

    public string Discount => Fee.Discount == Money.Zero ? string.Empty : IndianFormat.Rupees(Fee.Discount);

    public string Paid => IndianFormat.Rupees(Fee.Paid);

    public string Unpaid => IndianFormat.Rupees(Fee.Unpaid);

    public string Status => Fee.StatusOn(Today) switch
    {
        FeeStatus.Paid => "Paid",
        FeeStatus.PartPaid => "Part paid",
        FeeStatus.Overdue => "Overdue",
        FeeStatus.DueToday => "Due today",
        FeeStatus.NotDueYet => "Not due yet",
        _ => "Cancelled",
    };

    public StatusKind Kind => Fee.StatusOn(Today) switch
    {
        FeeStatus.Paid => StatusKind.Success,
        FeeStatus.PartPaid => StatusKind.Warning,
        FeeStatus.Overdue => StatusKind.Danger,
        FeeStatus.DueToday => StatusKind.Info,
        FeeStatus.NotDueYet => StatusKind.Info,
        _ => StatusKind.Neutral,
    };
}

/// <summary>One receipt of the table.</summary>
public sealed record ReceiptLine(StudentReceipt Receipt)
{
    public string Number => Receipt.Number;

    public string Date => IndianFormat.Date(Receipt.Date);

    public string Total => IndianFormat.Rupees(Receipt.Total);

    public string Mode => Receipt.Mode;

    public string Note => string.Join(". ", new[]
    {
        Receipt.Reason,
        Receipt.Refunded == Money.Zero ? null : $"{IndianFormat.Rupees(Receipt.Refunded)} paid back",
    }.Where(part => part is not null));

    public string Status => Receipt.Status;

    public StatusKind Kind => Receipt.Status switch
    {
        "Valid" => StatusKind.Success,
        "Pending" => StatusKind.Warning,
        "Bounced" => StatusKind.Danger,
        _ => StatusKind.Neutral,
    };
}

/// <summary>One discount of the table.</summary>
public sealed record DiscountLine(StudentDiscount Discount)
{
    public string Date => IndianFormat.Date(DateOnly.FromDateTime(Discount.At.LocalDateTime));

    public string Fee => Discount.Fee;

    public string Amount => IndianFormat.Rupees(Discount.Amount);

    public string Reason => Discount.IsFine ? $"Late fine removed: {Discount.Reason}" : Discount.Reason;

    public string By => Discount.ApprovedBy;

    public string Status => Discount.IsCancelled ? "Cancelled" : "Given";

    public StatusKind Kind => Discount.IsCancelled ? StatusKind.Neutral : StatusKind.Success;
}

/// <summary>The discounts given to the student, and what the user may do with them (DEC-67).</summary>
/// <param name="MayCancel">Only the principal.</param>
/// <param name="End">Opens the form that ends the discount, or cancels it when the last part is true.</param>
internal sealed record DiscountButtons(
    IReadOnlyList<GivenDiscount> Given, bool MayCancel, Action<Button> Add, Action<Button, GivenDiscount, bool> End);

/// <summary>Every due with its status, the receipts, the discounts and the fees the student does not pay.</summary>
internal sealed class FeesTab : UserControl
{
    /// <param name="mayOptOut">Only the principal (DEC-61).</param>
    /// <param name="collect">Null for a role that may not take fees (DEC-71).</param>
    /// <param name="manual">Null for a role that may not give discounts.</param>
    /// <param name="editPrevious">Null for all but the principal (DEC-102).</param>
    /// <param name="removeFine">Null for a role that may not remove late fines.</param>
    public FeesTab(
        StudentProfile student, DateOnly today, bool mayOptOut, Action<Button> optOut, Func<StudentOptOut, Task> undo,
        Action? collect, DiscountButtons? manual, Action<Button>? editPrevious, Action<Button, StudentFeeLine>? removeFine)
    {
        Focusable = false;
        var money = student.Money!;
        var page = new StackPanel();
        var due = FormParts.Text(
            $"Due up to today: {Sum(money, fee => fee.DueOn <= today)}   ·   Due later: {Sum(money, fee => fee.DueOn > today)}",
            "SectionTitle");
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };

        if (collect is not null)
        {
            var take = FormParts.Button("Collect fee", "SecondButton", collect);
            take.Name = "CollectFee";
            DockPanel.SetDock(take, Dock.Right);
            top.Children.Add(take);
        }

        top.Children.Add(due);
        page.Children.Add(top);

        var fees = new PagedRows<FeeLine>(money.Fees.Select(fee => new FeeLine(fee, today)))
            .SortBy(nameof(FeeLine.Type), line => line.Type)
            .SortBy(nameof(FeeLine.Period), line => line.Fee.DueOn)
            .SortBy(nameof(FeeLine.Due), line => line.Fee.DueOn)
            .SortBy(nameof(FeeLine.Net), line => line.Fee.Net.Paise)
            .SortBy(nameof(FeeLine.Discount), line => line.Fee.Discount.Paise)
            .SortBy(nameof(FeeLine.Paid), line => line.Fee.Paid.Paise)
            .SortBy(nameof(FeeLine.Unpaid), line => line.Fee.Unpaid.Paise)
            .SortBy(nameof(FeeLine.Status), line => line.Fee.StatusOn(today))
            .TotalOf(nameof(FeeLine.Paid), line => line.Fee.Paid)
            .TotalOf(nameof(FeeLine.Unpaid), line => line.Fee.Unpaid);
        Section(
            page, "Fees", "No fees yet.", fees, ["For", "Due", "Discount", "Status"],
            FormParts.Column("Fee", nameof(FeeLine.Type), 3),
            FormParts.Column("For", nameof(FeeLine.Period), 2, longest: "September 2026"),
            FormParts.Column("Due", nameof(FeeLine.Due), 115, isShare: false),
            FormParts.Column("Amount", nameof(FeeLine.Net), 105, isShare: false, isNumber: true),
            FormParts.Column("Discount", nameof(FeeLine.Discount), 95, isShare: false, isNumber: true),
            FormParts.Column("Paid", nameof(FeeLine.Paid), 105, isShare: false, isNumber: true),
            FormParts.Column("Unpaid", nameof(FeeLine.Unpaid), 105, isShare: false, isNumber: true),
            FormParts.PillColumn("Status", nameof(FeeLine.Status), nameof(FeeLine.Kind), 140));

        if (removeFine is not null)
        {
            Fines(page, money, removeFine);
        }

        Previous(page, money.Previous, editPrevious);

        var receipts = new PagedRows<ReceiptLine>(money.Receipts.Select(receipt => new ReceiptLine(receipt)))
            .SortBy(nameof(ReceiptLine.Number), line => ReceiptNumber.Order(line.Number))
            .SortBy(nameof(ReceiptLine.Date), line => line.Receipt.Date)
            .SortBy(nameof(ReceiptLine.Total), line => line.Receipt.Total.Paise)
            .SortBy(nameof(ReceiptLine.Mode), line => line.Mode)
            .SortBy(nameof(ReceiptLine.Note), line => line.Note)
            .SortBy(nameof(ReceiptLine.Status), line => line.Status);
        Section(
            page, "Receipts", "No receipts yet.", receipts, ["Note", "Paid by", "Date"],
            FormParts.Column("Receipt no.", nameof(ReceiptLine.Number), 2),
            FormParts.Column("Date", nameof(ReceiptLine.Date), 115, isShare: false),
            FormParts.Column("Amount", nameof(ReceiptLine.Total), 105, isShare: false, isNumber: true),
            FormParts.Column("Paid by", nameof(ReceiptLine.Mode), 120, isShare: false),
            FormParts.Column("Note", nameof(ReceiptLine.Note), 3),
            FormParts.PillColumn("Status", nameof(ReceiptLine.Status), nameof(ReceiptLine.Kind), 140));

        if (manual is not null)
        {
            Given(page, manual);
        }

        var discounts = new PagedRows<DiscountLine>(money.Discounts.Select(discount => new DiscountLine(discount)))
            .SortBy(nameof(DiscountLine.Date), line => line.Discount.At)
            .SortBy(nameof(DiscountLine.Fee), line => line.Fee)
            .SortBy(nameof(DiscountLine.Amount), line => line.Discount.Amount.Paise)
            .SortBy(nameof(DiscountLine.Reason), line => line.Reason)
            .SortBy(nameof(DiscountLine.By), line => line.By)
            .SortBy(nameof(DiscountLine.Status), line => line.Status);
        Section(
            page, "Discounts and removed fines on each fee", "None.", discounts, ["Approved by", "Reason", "Date"],
            FormParts.Column("Date", nameof(DiscountLine.Date), 115, isShare: false),
            FormParts.Column("Fee", nameof(DiscountLine.Fee), 3),
            FormParts.Column("Amount", nameof(DiscountLine.Amount), 105, isShare: false, isNumber: true),
            FormParts.Column("Reason", nameof(DiscountLine.Reason), 3),
            FormParts.Column("Approved by", nameof(DiscountLine.By), 2),
            FormParts.PillColumn("Status", nameof(DiscountLine.Status), nameof(DiscountLine.Kind), 140));

        page.Children.Add(FormParts.Text("Fees this student does not pay", "SectionTitle", 8));

        if (money.OptOuts.Count == 0)
        {
            page.Children.Add(FormParts.Text("None this year.", "Label", 8));
        }

        foreach (var one in money.OptOuts)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left };

            if (mayOptOut)
            {
                var again = FormParts.Button("Undo opt-out", "SecondButton", async () => await undo(one));
                again.VerticalAlignment = VerticalAlignment.Center;
                again.Margin = new Thickness(16, 0, 0, 0);
                DockPanel.SetDock(again, Dock.Right);
                row.Children.Add(again);
            }

            var words = new StackPanel();
            words.Children.Add(FormParts.Text($"{one.FeeType}: {one.Reason}"));
            words.Children.Add(FormParts.Text($"{FormParts.Moment(one.At)}, {one.By}", "Label"));
            row.Children.Add(words);
            page.Children.Add(row);
        }

        if (mayOptOut && money.CanOptOut.Count > 0)
        {
            Button? button = null;
            button = FormParts.Button("Opt out of a fee", "SecondButton", () => optOut(button!));
            button.Name = "OptOut";
            button.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(button);
        }

        Content = page;
    }

    private static void Fines(StackPanel page, StudentMoney money, Action<Button, StudentFeeLine> remove)
    {
        foreach (var fine in money.Fees.Where(fee => fee.IsLateFine && fee.Unpaid > Money.Zero))
        {
            Button? button = null;
            button = FormParts.Button("Remove fine", "SecondButton", () => remove(button!, fine));
            button.Name = "RemoveFine";
            System.Windows.Automation.AutomationProperties.SetName(
                button, $"Remove the late fine due on {IndianFormat.Date(fine.DueOn)}");
            page.Children.Add(Line(
                $"Late fine due on {IndianFormat.Date(fine.DueOn)}: {IndianFormat.Rupees(fine.Unpaid)} unpaid", button));
        }
    }

    private static void Previous(StackPanel page, PreviousDues previous, Action<Button>? edit)
    {
        page.Children.Add(FormParts.Text("Previous dues", "SectionTitle", 8));
        var words = previous.Amount == Money.Zero
            ? "None."
            : $"{IndianFormat.Rupees(previous.Amount)} from before the school's fees started.";

        if (edit is null || previous.IsPaidTowards)
        {
            page.Children.Add(FormParts.Text(words, below: edit is null ? 16 : 4));

            // In place of Edit, for the one who would have it.
            if (edit is not null)
            {
                page.Children.Add(FormParts.Text(PreviousDuesAction.AlreadyPaid, "Label", 16));
            }

            return;
        }

        Button? button = null;
        button = FormParts.Button("Edit", "SecondButton", () => edit(button!));
        button.Name = "EditPreviousDues";
        System.Windows.Automation.AutomationProperties.SetName(button, "Edit previous dues");
        page.Children.Add(Line(words, button));
    }

    private static DockPanel Line(string words, Button button)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 16), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left };
        button.Margin = new Thickness(16, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var text = FormParts.Text(words);
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        return row;
    }

    private static void Given(StackPanel page, DiscountButtons manual)
    {
        page.Children.Add(FormParts.Text("Discounts", "SectionTitle", 8));

        if (manual.Given.Count == 0)
        {
            page.Children.Add(FormParts.Text("No discounts.", "Label", 8));
        }

        foreach (var one in manual.Given)
        {
            var buttons = FormParts.Row();
            buttons.VerticalAlignment = VerticalAlignment.Center;

            if (one.IsEnded)
            {
                buttons.Children.Add(new StatusPill { Content = "Ended", Kind = StatusKind.Neutral, VerticalAlignment = VerticalAlignment.Center });
            }

            void Add(string text, bool cancel)
            {
                Button? button = null;
                button = FormParts.Button(text, "SecondButton", () => manual.End(button!, one, cancel));
                button.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(button);
            }

            if (one.CanEnd)
            {
                Add("End discount", cancel: false);
            }

            if (one.CanCancel && manual.MayCancel)
            {
                Add("Cancel discount", cancel: true);
            }

            var words = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            words.Children.Add(FormParts.Text(DiscountEndForm.Describe(one)));
            words.Children.Add(FormParts.Text(
                $"{one.Reason}  ·  Given on {IndianFormat.Date(one.GivenOn)} by {one.GivenBy}  ·  Takes off {IndianFormat.Rupees(one.TakenOff)} in all",
                "Label"));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(words);
            page.Children.Add(row);
        }

        Button? add = null;
        add = FormParts.Button("Add discount", "SecondButton", () => manual.Add(add!));
        add.Name = "AddDiscount";
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Margin = new Thickness(0, 0, 0, 16);
        page.Children.Add(add);
    }

    private static string Sum(StudentMoney money, Func<StudentFeeLine, bool> which) =>
        IndianFormat.Rupees(money.Fees.Where(which).Aggregate(Money.Zero, (sum, fee) => sum + fee.Unpaid));

    /// <param name="spare">The headings of the columns that go first when a side panel leaves the table too little room.</param>
    private static void Section(
        StackPanel page, string heading, string none, IPagedRows rows, string[] spare, params DataGridColumn[] columns)
    {
        page.Children.Add(FormParts.Text(heading, "SectionTitle", 8));

        if (rows.Count == 0)
        {
            page.Children.Add(FormParts.Text(none, "Label", 16));
            return;
        }

        // As high as its rows: the page scrolls, not the table, so the table passes the wheel on.
        var table = new ListTable { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };

        foreach (var column in columns)
        {
            table.Columns.Add(column);
        }

        foreach (var name in spare)
        {
            table.Spare.Add(columns.Single(column => Equals(column.Header, name)));
        }

        table.Source = rows;
        page.Children.Add(table);
        page.Children.Add(rows.PageCount > 1
            ? new Pager { Source = rows, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 16) }
            : new Border { Height = 16 });
    }
}

/// <summary>The papers kept with the student.</summary>
internal sealed class DocumentsTab : UserControl
{
    /// <param name="add">Null for a role that may only look.</param>
    public DocumentsTab(
        IReadOnlyList<StudentDocument> documents, Action<Button>? add, Action<Button, StudentDocument> view,
        Action<StudentDocument> copy)
    {
        Focusable = false;
        var page = new StackPanel();

        if (documents.Count == 0)
        {
            page.Children.Add(FormParts.Text("No documents yet.", below: 12));
        }

        foreach (var document in documents)
        {
            var buttons = FormParts.Row();
            buttons.VerticalAlignment = VerticalAlignment.Center;

            if (document.IsPicture)
            {
                Button? look = null;
                look = FormParts.Button("View", "SecondButton", () => view(look!, document));
                look.Margin = new Thickness(16, 0, 0, 0);
                buttons.Children.Add(look);
            }

            var save = FormParts.Button("Save a copy", "SecondButton", () => copy(document));
            save.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(save);
            DockPanel.SetDock(buttons, Dock.Right);

            var words = new StackPanel();
            words.Children.Add(FormParts.Text(document.Title));
            words.Children.Add(FormParts.Text(
                $"{document.FileName}  ·  Added on {IndianFormat.Date(DateOnly.FromDateTime(document.AddedAt.LocalDateTime))}", "Label"));
            var row = new DockPanel();
            row.Children.Add(buttons);
            row.Children.Add(words);
            var line = new Border
            {
                Child = row, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), MaxWidth = 800,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            line.SetResourceReference(Border.BackgroundProperty, "Surface");
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            page.Children.Add(line);
        }

        if (add is not null)
        {
            Button? button = null;
            button = FormParts.Button("Add document", "SecondButton", () => add(button!));
            button.Name = "AddDocument";
            button.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(button);
        }

        page.HorizontalAlignment = HorizontalAlignment.Left;
        page.MinWidth = 560;
        Content = page;
    }
}

/// <summary>Who changed what, the newest first, 50 on a page.</summary>
internal sealed class HistoryTab : UserControl
{
    private readonly StackPanel _lines = new();
    private readonly PagedRows<StudentHistoryLine> _rows;

    public HistoryTab(IReadOnlyList<StudentHistoryLine> history)
    {
        Focusable = false;
        _rows = new PagedRows<StudentHistoryLine>(history);
        _rows.Changed += (_, _) =>
        {
            Show();
            BringIntoView();
        };
        var page = new StackPanel { MaxWidth = 800, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.Add(_lines);

        if (_rows.PageCount > 1)
        {
            page.Children.Add(new Pager { Source = _rows, HorizontalAlignment = HorizontalAlignment.Left });
        }

        Content = page;
        Show();
    }

    private void Show()
    {
        _lines.Children.Clear();

        foreach (var line in _rows.Rows.Cast<StudentHistoryLine>())
        {
            var words = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
            words.Children.Add(FormParts.Text($"{FormParts.Moment(line.At)}, {line.By}", "Label"));
            var what = FormParts.Text(line.What);
            what.FontWeight = FontWeights.SemiBold;
            words.Children.Add(what);

            if (line.Reason is not null)
            {
                words.Children.Add(FormParts.Text($"Reason: {line.Reason}"));
            }

            foreach (var detail in line.Details)
            {
                words.Children.Add(FormParts.Text(detail));
            }

            _lines.Children.Add(words);
        }
    }
}
