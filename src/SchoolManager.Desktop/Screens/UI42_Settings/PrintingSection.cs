using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>"Printing" on UI-42: this PC's printer and layout, and the Hindi names on receipts.</summary>
public sealed class PrintingSection : SettingsSection
{
    public const string ChooseAgain = "Choose the printer again: the one saved for this PC is not there any more.";

    private readonly IUnitOfWorkFactory _work;
    private readonly IPcSettings _pc;
    private readonly IReceiptPrinter _printer;
    private readonly CurrentUser _user;
    private readonly ComboBox _printers = new() { Name = "Printer" };
    private readonly ComboBox _layout = new() { Name = "Layout" };
    private readonly CheckBox _hindi = Tick("Show Hindi names on receipts");
    private readonly Button _test = Second("Print a test page");
    private readonly TextBlock _untested = Text("80mm printing is not yet tested on a real printer.");
    private string? _savedPrinter;

    public PrintingSection(IUnitOfWorkFactory work, IPcSettings pc, IReceiptPrinter printer, CurrentUser user)
    {
        _work = work;
        _pc = pc;
        _printer = printer;
        _user = user;
        _printers.SetResourceReference(StyleProperty, "DropDown");
        _layout.SetResourceReference(StyleProperty, "DropDown");
        _layout.Items.Add("A4");
        _layout.Items.Add("80mm thermal");
        _layout.SelectionChanged += (_, _) =>
            _untested.Visibility = Layout == ReceiptLayout.Thermal ? Visibility.Visible : Visibility.Collapsed;
        _untested.Visibility = Visibility.Collapsed;
        _test.Name = "Test";
        _test.HorizontalAlignment = HorizontalAlignment.Left;
        _test.Click += async (_, _) => await TestAsync();
        Fields.Children.Add(Row(Field("Printer for this PC", _printers), Field("Receipt layout on this PC", _layout, 200)));
        Fields.Children.Add(_untested);
        Fields.Children.Add(_hindi);
        Fields.Children.Add(_test);
    }

    private ReceiptLayout Layout => _layout.SelectedIndex == 1 ? ReceiptLayout.Thermal : ReceiptLayout.A4;

    private string? Chosen => _printers.SelectedItem as string;

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadPrintingAction(_work, _pc, _printer).RunAsync(_user);

        if (!read.IsSuccess)
        {
            return read;
        }

        var (saved, layout, hindi, printers) = read.Value;
        _savedPrinter = saved;
        _printers.Items.Clear();

        foreach (var name in printers)
        {
            _printers.Items.Add(name);
        }

        _printers.SelectedItem = printers.FirstOrDefault(name => string.Equals(name, saved, StringComparison.OrdinalIgnoreCase));
        _layout.SelectedIndex = layout == ReceiptLayout.Thermal ? 1 : 0;
        _hindi.IsChecked = hindi;

        if (saved is not null && Chosen is null)
        {
            Refuse(ChooseAgain);
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        // A printer that is away is not forgotten just because something else is saved.
        var settings = new PcSettings(Chosen ?? _savedPrinter, Layout);

        return await new SavePrintingAction(_work, _pc).RunAsync(_user, settings, _hindi.IsChecked == true);
    }

    protected override string Snapshot() => $"{Chosen}|{Layout}|{_hindi.IsChecked}";

    private async Task TestAsync()
    {
        Clear();

        if (Chosen is not { } printer)
        {
            Refuse(_savedPrinter is null ? "Choose a printer first." : ChooseAgain);
            return;
        }

        var layout = Layout;
        var had = KeyboardPlace.IsOn(_test);
        _test.IsEnabled = false;
        var (printers, result) = await Task.Run(() =>
        {
            var there = _printer.Printers();

            return there.Contains(printer, StringComparer.OrdinalIgnoreCase)
                ? (there, _printer.PrintTestPage(layout, printer))
                : (there, null);
        });
        _test.IsEnabled = true;

        if (had)
        {
            KeyboardPlace.Return(_test, _test);
        }

        if (result is null)
        {
            Refuse(ChooseAgain);
        }
        else if (result.Printed)
        {
            Say(result.Message);
        }
        else
        {
            Refuse(result.Message);
        }
    }
}
