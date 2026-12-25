using System.Globalization;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Dates are typed and shown as 24/12/2026 on every PC, whatever its Windows region is
/// (UI_GUIDE.md section 6). Call once, before the first window opens. Money is not formatted here.
/// </summary>
public static class DisplayCulture
{
    public static void Use()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-IN").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy";
        culture.DateTimeFormat.DateSeparator = "/";

        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
