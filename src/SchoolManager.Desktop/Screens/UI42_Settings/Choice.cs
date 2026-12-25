namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>One line of a drop-down list.</summary>
public sealed record Choice(long? Id, string Name)
{
    public override string ToString() => Name;
}
