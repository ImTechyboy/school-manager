using System.Windows;
using System.Windows.Input;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>TEST-044: many amounts typed and pasted into a real MoneyBox in a shown window.</summary>
internal static class MoneyBoxCheck
{
    public static IEnumerable<string> Run(FrameworkElement page)
    {
        var box = (MoneyBox)page.FindName("Money");
        var field = (FieldLabel)box.Parent;
        var problems = new List<string>();

        void Expect(bool holds, string what)
        {
            if (!holds)
            {
                problems.Add($"MoneyBox: {what} (text \"{box.Text}\", amount {box.Amount?.Paise})");
            }
        }

        void Empty()
        {
            box.Clear();
            box.Focus();
        }

        // Typed one key at a time: only digits, commas and ₹ get in.
        foreach (var (typed, kept) in new[]
        {
            ("4000", "4000"), ("₹4,000", "₹4,000"), ("4000.50", "400050"), ("-5", "5"), ("4k", "4"),
            ("1e3", "13"), ("४०००", ""), ("abc ()+", ""),
        })
        {
            Empty();

            foreach (var key in typed)
            {
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, key.ToString()));
            }

            Expect(box.Text == kept, $"typing \"{typed}\" should leave \"{kept}\"");
        }

        Empty();
        var space = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Space)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        };
        box.RaiseEvent(space);
        Expect(space.Handled, "the space bar should type nothing");

        // Pasted: the whole text is taken or refused.
        foreach (var (copied, kept) in new[]
        {
            ("4000", "4000"), ("4,000", "4,000"), ("₹4000", "₹4000"), (" 4000\r\n", "4000"),
            ("4000.50", ""), ("-5", ""), ("4k", ""), ("४०००", ""), ("Rs 4000", ""), ("4 000", ""),
        })
        {
            Empty();
            Clipboard.SetDataObject(copied, true);
            box.Paste();
            Expect(box.Text == kept, $"pasting \"{copied.Trim()}\" should leave \"{kept}\"");
        }

        // Leaving the box writes the amount the Indian way.
        foreach (var (entered, shown, rupees) in new[]
        {
            ("0", "₹0", 0L), ("1", "₹1", 1L), ("4000", "₹4,000", 4000L), ("216400", "₹2,16,400", 216400L),
            ("999999999", "₹99,99,99,999", 999999999L),
        })
        {
            Empty();
            box.Text = entered;
            Expect(box.Amount == Money.FromRupees(rupees), $"{entered} should be read while the cursor is in the box");
            Keyboard.ClearFocus();
            Expect(box.Text == shown && box.Amount == Money.FromRupees(rupees), $"{entered} should become {shown}");
            Expect(field.ShownError.Length == 0, $"{entered} should show no error");
        }

        foreach (var wrong in new[] { "₹", ",", "4,", "4,50", "4000,50", "99999999999999999999" })
        {
            Empty();
            box.Text = wrong;
            Keyboard.ClearFocus();
            Expect(box.Amount is null && box.Text == wrong, $"{wrong} should stay and give no amount");
            Expect(field.ShownError == IndianFormat.WholeRupeesMessage, $"{wrong} should show the message");
        }

        Empty();
        Expect(field.ShownError.Length == 0, "emptying the box should clear the message");
        Keyboard.ClearFocus();
        Expect(box.Check() && box.Amount is null, "an empty box is not an error");

        // An amount given by the screen, as a binding would.
        box.Amount = new Money(1050);
        Expect(box.Text == "₹10.50" && box.Check() && box.Amount == new Money(1050), "a given amount should be shown and kept");
        box.Amount = null;
        Expect(box.Text.Length == 0, "no amount should empty the box");

        return problems;
    }
}
