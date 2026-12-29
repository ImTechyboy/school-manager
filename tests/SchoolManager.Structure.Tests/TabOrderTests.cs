using System.Xml.Linq;
using Xunit;

namespace SchoolManager.Structure.Tests;

/// <summary>BUG-018: UI-14 fixes the Tab order. WPF follows the order in the file when no TabIndex is set.</summary>
public sealed class TabOrderTests
{
    [Fact]
    public void Collect_fee_sample_follows_the_UI_14_tab_order()
    {
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var root = XDocument.Load(Path.Combine(Repository.Root, "tools", "Stage0", "CollectFeeSample.xaml")).Root!;
        string[] expected =
        [
            "Student", "Amount received", "Fill ₹4,800", "Cash", "Reference",
            "Also pay January", "Change split (principal only)", "Save and print",
        ];

        var actual = root.Descendants()
            .Where(e => e.Name == wpf + "Button" || e.Name == wpf + "TextBox"
                || e.Name == wpf + "RadioButton" || e.Name == wpf + "CheckBox")
            .Select(e => (string?)e.Attribute("AutomationProperties.Name") ?? (string?)e.Attribute("Content")
                ?? (string?)e.Descendants(wpf + "TextBlock").FirstOrDefault()?.Attribute("Text"))
            .Where(name => expected.Contains(name));

        Assert.DoesNotContain(root.Descendants().Attributes(), a => a.Name.LocalName.EndsWith("TabIndex", StringComparison.Ordinal));
        Assert.Equal(expected, actual);

        // The reference box is not drawn disabled in the file: Tab must reach it for UPI, cheque, card and bank, so the code turns it off for cash only.
        var reference = root.Descendants(wpf + "TextBox").Single(e => (string?)e.Attribute("AutomationProperties.Name") == "Reference");
        Assert.Null(reference.Attribute("IsEnabled"));
        var code = File.ReadAllText(Path.Combine(Repository.Root, "tools", "Stage0", "CollectFeeSample.xaml.cs"));
        Assert.Contains("ReferenceBox.IsEnabled = !Equals(", code, StringComparison.Ordinal);
    }
}
