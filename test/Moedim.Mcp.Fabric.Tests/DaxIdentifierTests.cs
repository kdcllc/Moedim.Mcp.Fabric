using AwesomeAssertions;
using Moedim.Mcp.Fabric.Services;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class DaxIdentifierTests
{
    [Fact]
    public void Table_WithSingleQuote_DoublesIt()
        => DaxIdentifier.Table("O'Brien").Should().Be("'O''Brien'");

    [Fact]
    public void Column_WithClosingBracket_DoublesIt()
        => DaxIdentifier.Column("a]) + [b").Should().Be("[a]]) + [b]");

    [Fact]
    public void Column_WithTableAndColumn_EscapesBoth()
        => DaxIdentifier.Column("x'y", "c]d").Should().Be("'x''y'[c]]d]");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Identifiers_WithBlankName_Throw(string? name)
    {
        var table = () => DaxIdentifier.Table(name!);
        var column = () => DaxIdentifier.Column(name!);

        table.Should().Throw<ArgumentException>();
        column.Should().Throw<ArgumentException>();
    }
}
