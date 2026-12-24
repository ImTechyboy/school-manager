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
}
