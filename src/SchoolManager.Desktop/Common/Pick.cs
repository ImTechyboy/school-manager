namespace SchoolManager.Desktop.Common;

/// <summary>A line of a drop-down list.</summary>
public sealed record Pick<T>(T Value, string Name)
{
    public override string ToString() => Name;
}
