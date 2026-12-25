using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

/// <summary>"Copy to USB" (UI-41): the USB drives by name. One without enough free space cannot be chosen.</summary>
public partial class UsbBox : Window
{
    private readonly Func<IReadOnlyList<UsbDrive>> _find;
    private readonly long _needed;

    /// <param name="needed">The free bytes a backup needs.</param>
    public UsbBox(Func<IReadOnlyList<UsbDrive>> find, long needed)
    {
        _find = find;
        _needed = needed;
        InitializeComponent();
        Again.Click += (_, _) => Look();
        Copy.Click += (_, _) => DialogResult = true;
        Loaded += (_, _) => Look();
    }

    public UsbDrive? Chosen { get; private set; }

    private void Look()
    {
        var last = Chosen?.Root;
        var drives = _find();
        var fitting = drives.Where(drive => drive.FreeBytes >= _needed).ToList();
        Chosen = null;
        Drives.Children.Clear();
        Words.Text = drives.Count == 0
            ? "No USB drive was found. Plug one in, then press Look again."
            : fitting.Count == 0
                ? $"There is not enough free space. A copy needs {FileSize.Text(_needed)}."
                : "Choose where to copy the backup.";

        foreach (var drive in drives)
        {
            var fits = fitting.Contains(drive);
            var free = $"{FileSize.Text(drive.FreeBytes)} free";
            var line = new RadioButton
            {
                Content = $"{drive.Name}, {free}{(fits ? string.Empty : ", not enough")}",
                IsEnabled = fits,
                GroupName = "Drives",
            };
            line.SetResourceReference(StyleProperty, "Dot");
            line.Checked += (_, _) => Chosen = drive;
            Drives.Children.Add(line);
            line.IsChecked = fits && drive == (fitting.FirstOrDefault(one => one.Root == last) ?? fitting[0]);
        }

        Copy.IsEnabled = Chosen is not null;

        if (Copy.IsEnabled)
        {
            Copy.Focus();
        }
        else
        {
            Again.Focus();
        }
    }
}
