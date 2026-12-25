using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>What the five forms of UI-20 share. The accountant sees them but cannot change anything.</summary>
public abstract class FeeForm : SettingsSection
{
    private const string OnlyLooking = "Only the principal can change this.";

    protected FeeForm(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        User = user;
        CanEdit = RolePermissions.For(user.Role, SaveFeeTypesAction.Permission) == Grant.Yes;

        if (!CanEdit)
        {
            Fields.Children.Add(Text(OnlyLooking));
        }
    }

    public bool CanEdit { get; }

    /// <summary>The question before unbilled fees are changed. Screen checks answer here.</summary>
    public Func<string, bool>? Confirm { get; set; }

    protected CurrentUser User { get; }

    /// <summary>Adds a part of the form. For the accountant its boxes are off.</summary>
    protected void Add(FrameworkElement part)
    {
        ArgumentNullException.ThrowIfNull(part);
        part.IsEnabled = CanEdit;
        Fields.Children.Add(part);
    }

    /// <summary>Shows how many unbilled fees a change affects, and saves it only after a yes.</summary>
    protected async Task<Result?> AskAndSaveAsync(Func<long?, Task<Result<FeeSave>>> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        var saved = await save(null);

        // Asked again if the number has changed in the meantime.
        while (saved is { IsSuccess: true, Value: { Saved: false } waiting })
        {
            if (!(Confirm?.Invoke(waiting.Question) ?? Ask("Save this change?", waiting.Question, "Save change", "Cancel")))
            {
                return null;
            }

            saved = await save(waiting.Affected);
        }

        return saved;
    }

    /// <summary>Refuses what is in a box, which then gets the cursor.</summary>
    protected Result Refused(Control box, string message)
    {
        Wrong = box;
        return Result.Failure(new AppError(AppErrorKind.Input, message));
    }

    /// <summary>An empty box is ₹0.</summary>
    protected static bool Reads(MoneyBox box, out Money amount)
    {
        ArgumentNullException.ThrowIfNull(box);
        amount = box.Amount ?? Money.Zero;
        return box.Check();
    }

    protected static bool Reads(TextBox box, out int number)
    {
        ArgumentNullException.ThrowIfNull(box);
        number = 0;
        return box.Text.Trim().Length == 0
            || int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>What a money box would save, whether or not its commas are written yet.</summary>
    protected static string Kept(MoneyBox box)
    {
        ArgumentNullException.ThrowIfNull(box);
        return box.Amount is { } amount ? amount.Paise.ToString(CultureInfo.InvariantCulture) : box.Text.Trim();
    }

    protected static string Kept(TextBox percent)
    {
        ArgumentNullException.ThrowIfNull(percent);
        return PercentText.TryRead(percent.Text, out var read)
            ? read.ToString(CultureInfo.InvariantCulture)
            : percent.Text;
    }

    protected static ComboBox Choices(params string[] words)
    {
        var box = new ComboBox();
        box.SetResourceReference(StyleProperty, "DropDown");

        foreach (var word in words)
        {
            box.Items.Add(word);
        }

        box.SelectedIndex = 0;
        return box;
    }
}
