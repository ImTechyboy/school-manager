using SchoolManager.Domain.Students;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class TextCleanerTests
{
    [Theory]
    [InlineData("  Asha   Verma  ", "Asha Verma")]
    [InlineData("Asha\t\r\nVerma", "Asha Verma")]
    [InlineData("Asha\u00A0\u00A0Verma", "Asha Verma")]
    [InlineData("आशा   वर्मा", "आशा वर्मा")]
    // e followed by a separate accent becomes the single letter.
    [InlineData("Rene\u0301", "Ren\u00E9")]
    // The two ways of typing the Devanagari letter NNNA end up the same.
    [InlineData("\u0928\u093C", "\u0929")]
    // The zero-width joiner shapes Hindi letters and must stay.
    [InlineData("क\u094D\u200Dष", "क\u094D\u200Dष")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Typed_text_is_tidied(string? typed, string saved) =>
        Assert.Equal(saved, TextCleaner.Clean(typed));

    // TEST-206. The texts are built here, because an attribute cannot hold half of a character.
    [Fact]
    public void Invisible_and_broken_characters_are_handled()
    {
        Assert.Equal("Asha Verma", TextCleaner.Clean("As\u200Bha Ver\uFEFFma"));
        Assert.Equal("क\u094D\u200Dष क\u094D\u200Cष", TextCleaner.Clean("क\u094D\u200Dष क\u094D\u200Cष"));
        Assert.Equal("Asha", TextCleaner.Clean("Asha\uD83D"));
        Assert.Equal("x", TextCleaner.Clean("\uDE00x"));
        Assert.Equal("Asha", TextCleaner.Clean("\uFFFEAsha\uD800"));
        Assert.Equal("", TextCleaner.Clean("\u200B \uFEFF"));

        // Whole pairs and a real replacement character stay.
        Assert.Equal("\U0001F600 \uFFFD", TextCleaner.Clean("\U0001F600 \uFFFD"));

        // A removed character must not keep a letter and its mark apart.
        Assert.Equal("Ren\u00E9", TextCleaner.Clean("Rene\u200B\u0301"));
    }
}
