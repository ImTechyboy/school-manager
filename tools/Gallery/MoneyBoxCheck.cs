using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>TEST-044: many amounts typed and pasted into a real MoneyBox in a shown window.</summary>
internal static class MoneyBoxCheck
{
    private static bool PutOnClipboard(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            return Clipboard.ContainsText() && Clipboard.GetText() == text;
        }
        catch (ExternalException)
        {
            return false;
        }
    }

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

        void Type(string keys)
        {
            foreach (var key in keys)
            {
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, key.ToString()));
            }
        }

        // Typed one key at a time and then pasted: nothing is dropped, and leaving the box
        // gives the whole amount or the message, never a different number.
        foreach (var paste in new[] { false, true })
        {
            foreach (var (entered, rupees) in new (string, long?)[]
            {
                ("4000", 4000), ("4,000", 4000), ("₹4,000", 4000), ("4000.50", null), ("1500.00", null),
                ("-5", null), ("4k", null), ("1e3", null), ("४०००", null), ("4 000", null), ("Rs 4000", null),
            })
            {
                Empty();

                if (paste)
                {
                    // The shared Windows clipboard can be busy for a moment: try a few times, and fail only if it never reads back.
                    for (var attempt = 0; attempt < 5; attempt++)
                    {
                        if (attempt > 0)
                        {
                            GalleryCheck.Note($"MoneyBoxCheck: pasting \"{entered}\" did not keep every character, try {attempt + 1} of 5");
                            Thread.Sleep(100);
                            Empty();
                        }

                        if (PutOnClipboard(entered))
                        {
                            box.Paste();
                        }

                        if (box.Text == entered)
                        {
                            break;
                        }
                    }
                }
                else
                {
                    Type(entered);
                }

                var how = paste ? "pasting" : "typing";
                Expect(box.Text == entered, $"{how} \"{entered}\" should keep every character");
                Keyboard.ClearFocus();
                Expect(box.Amount?.Paise == rupees * Money.PaisePerRupee, $"{how} \"{entered}\" gave the wrong amount");
                Expect(field.ShownError == (rupees is null ? IndianFormat.WholeRupeesMessage : string.Empty),
                    $"{how} \"{entered}\" should {(rupees is null ? "show the message" : "show no message")}");
            }
        }

        // BUG-045: a written amount can be corrected.
        Empty();
        Type("4000");
        Keyboard.ClearFocus();
        box.Focus();
        box.CaretIndex = box.Text.Length;
        Type("0");
        Keyboard.ClearFocus();
        Expect(box.Text == "₹40,000" && box.Amount == Money.FromRupees(40000), "adding a 0 to ₹4,000 should give ₹40,000");
        box.Focus();
        box.CaretIndex = box.Text.Length;
        EditingCommands.Backspace.Execute(null, box);
        Keyboard.ClearFocus();
        Expect(box.Text == "₹4,000" && box.Amount == Money.FromRupees(4000), "removing a digit should give ₹4,000");

        // BUG-047: Save checks the box while the cursor is in it, and the amount is corrected after.
        Empty();
        Type("9000");
        Expect(box.Check() && box.Text == "9000", "Save should leave the text alone while the cursor is in the box");
        box.CaretIndex = box.Text.Length;
        EditingCommands.Backspace.Execute(null, box);
        Keyboard.ClearFocus();
        Expect(box.Text == "₹900" && field.ShownError.Length == 0, "correcting after Save should give ₹900");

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
