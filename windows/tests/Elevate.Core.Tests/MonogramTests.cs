using Elevate.Core.Support;
using FluentAssertions;
using Xunit;

namespace Elevate.Core.Tests;

public class MonogramTests
{
    [Theory]
    [InlineData("Contoso Lab", "CL")]
    [InlineData("Fabrikam", "FA")]
    [InlineData("contoso-dev lab", "CD")]
    [InlineData("X", "X")]
    [InlineData("", "")]
    public void InitialsComeFromTheFirstTwoWords(string name, string expected) =>
        Monogram.Initials(name).Should().Be(expected);

    [Fact]
    public void TheColourIsStableAndIgnoresCase()
    {
        // FNV-1a of "a" is 0xE40C292C.
        Monogram.ColorIndex("a", 8).Should().Be((int)(0xE40C292Cu % 8));
        Monogram.ColorIndex("ABC-1", 8).Should().Be(Monogram.ColorIndex("abc-1", 8));
    }
}
