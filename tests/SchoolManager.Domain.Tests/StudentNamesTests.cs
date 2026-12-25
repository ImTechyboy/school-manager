using SchoolManager.Domain.Students;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-066 and the phone rule of RULE-36.</summary>
public sealed class StudentNamesTests
{
    // TEST-066: "क़" as one character, and as क with a dot below.
    [Fact]
    public void Hindi_names_typed_in_two_Unicode_forms_match() =>
        Assert.True(NameMatcher.SameName("\u0958\u092E\u0930", "\u0915\u093C\u092E\u0930"));

    [Theory]
    [InlineData("Asha Rani", "  asha   RANI ", true)]
    [InlineData("Asha", "Asha Rani", false)]
    [InlineData("", "", false)]
    [InlineData(null, "Asha", false)]
    public void Whole_names_ignore_spaces_and_capitals(string? first, string? second, bool same) =>
        Assert.Equal(same, NameMatcher.SameName(first, second));

    [Theory]
    [InlineData("Asha", "asha Rani", true)]
    [InlineData("Asha Rani", "Ashu Rani", false)]
    [InlineData("  ", " ", false)]
    public void First_names_are_the_first_word(string first, string second, bool same) =>
        Assert.Equal(same, NameMatcher.SameFirstName(first, second));

    [Theory]
    [InlineData("9876543210", "9876543210")]
    [InlineData(" 98765 43210 ", "9876543210")]
    [InlineData("+91 98765 43210", "9876543210")]
    [InlineData("098765 43210", "9876543210")]
    [InlineData("+91 098765 43210", "9876543210")]
    [InlineData("9198765432", "9198765432")]
    [InlineData("919876543210", "9876543210")]
    [InlineData("91 98765 43210", "9876543210")]
    [InlineData("98765-43210", "9876543210")]
    [InlineData("98765\u201343210", "9876543210")]
    [InlineData("(+91) 98765.43210", "9876543210")]
    [InlineData("[098765] 43210", "9876543210")]
    public void Phones_become_10_digits(string typed, string digits)
    {
        Assert.True(PhoneNumber.TryDigits(typed, out var found));
        Assert.Equal(digits, found);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("987654321")]
    [InlineData("98765432101")]
    [InlineData("0987654321")]
    [InlineData("+91 0987654321")]
    [InlineData("0000000000")]
    [InlineData("00987654321")]
    [InlineData("+91 00 98765 4321")]
    [InlineData("91 0098765432")]
    [InlineData("91919876543210")]
    [InlineData("91 0987654321")]
    [InlineData("98765/43210")]
    [InlineData("९८७६५४३२१०")]
    public void Anything_else_is_not_a_phone_number(string? typed) =>
        Assert.False(PhoneNumber.TryDigits(typed, out _));
}
