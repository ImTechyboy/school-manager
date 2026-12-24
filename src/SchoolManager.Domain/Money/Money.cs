// The folder is Money/, but a namespace called Money would hide the type called Money.
namespace SchoolManager.Domain.Amounts;

/// <summary>
/// An amount of money in whole paise (RULE-13). It can be below zero, for example a Round-off line.
/// Every sum is checked, so a result that does not fit throws instead of wrapping round.
/// </summary>
public readonly record struct Money(long Paise) : IComparable<Money>
{
    public const long PaisePerRupee = 100;

    public static Money Zero => default;

    public static Money FromRupees(long rupees) => new(checked(rupees * PaisePerRupee));

    public static Money operator +(Money left, Money right) => new(checked(left.Paise + right.Paise));

    public static Money operator -(Money left, Money right) => new(checked(left.Paise - right.Paise));

    public static Money operator *(Money amount, long times) => new(checked(amount.Paise * times));

    public static bool operator <(Money left, Money right) => left.Paise < right.Paise;

    public static bool operator >(Money left, Money right) => left.Paise > right.Paise;

    public static bool operator <=(Money left, Money right) => left.Paise <= right.Paise;

    public static bool operator >=(Money left, Money right) => left.Paise >= right.Paise;

    public int CompareTo(Money other) => Paise.CompareTo(other.Paise);

    public override string ToString() => IndianFormat.Rupees(this);
}
