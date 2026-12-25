using System.Windows;
using System.Windows.Controls;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>Asks for a section's or a subject's corrected name. Esc keeps the old one.</summary>
public sealed class RenameBox : Window
{
    private readonly TextBox _name = new() { MaxLength = 50 };
    private readonly TextBox _hindi = new() { MaxLength = 50 };

    public RenameBox(string heading, string name, string? hindi, bool askHindi)
    {
        Title = heading;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Surface");

        var fields = new StackPanel { Margin = new Thickness(24), Width = 320 };
        var title = new TextBlock { Text = heading, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        title.SetResourceReference(StyleProperty, "SectionTitle");
        fields.Children.Add(title);
        _name.Text = name;
        _hindi.Text = hindi ?? string.Empty;
        _name.SetResourceReference(StyleProperty, "InputBox");
        _hindi.SetResourceReference(StyleProperty, "InputBox");
        fields.Children.Add(new FieldLabel { Label = "Name", Content = _name, Margin = new Thickness(0, 0, 0, 8) });

        if (askHindi)
        {
            fields.Children.Add(new FieldLabel { Label = "Name in Hindi", IsOptional = true, Content = _hindi });
        }

        var keep = new Button { Content = "Cancel", IsCancel = true };
        keep.SetResourceReference(StyleProperty, "SecondButton");
        var act = new Button { Content = "Rename", IsDefault = true, Margin = new Thickness(12, 0, 0, 0) };
        act.SetResourceReference(StyleProperty, "MainButton");
        act.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 24, 0, 0),
        };
        buttons.Children.Add(keep);
        buttons.Children.Add(act);
        fields.Children.Add(buttons);
        Content = fields;
        Loaded += (_, _) =>
        {
            _name.Focus();
            _name.SelectAll();
        };
    }

    /// <summary>The new names, or null when the user kept the old ones.</summary>
    public static (string Name, string? Hindi)? Ask(
        Window? owner, string heading, string name, string? hindi = null, bool askHindi = false)
    {
        var box = new RenameBox(heading, name, hindi, askHindi);

        if (owner is { IsVisible: true })
        {
            box.Owner = owner;
        }

        return box.ShowDialog() == true ? (box._name.Text, box._hindi.Text) : null;
    }
}
