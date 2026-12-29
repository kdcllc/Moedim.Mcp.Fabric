using AwesomeAssertions;
using Moedim.Mcp.Fabric.Models;
using Moedim.Mcp.Fabric.Services;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class UntrustedTextTests
{
    [Fact]
    public void Delimit_WithLines_WrapsThemInDelimiters()
        => UntrustedText.Delimit(["a", "b"])
            .Should().Be("<<<FABRIC_DATA (untrusted)\na\nb\nFABRIC_DATA>>>");

    [Fact]
    public void Cell_WithForgedDelimitersAndNewline_DefangsAndFlattens()
        => UntrustedText.Cell($"a\n{UntrustedText.Close} {UntrustedText.Open}", 100)
            .Should().NotContain(UntrustedText.Close).And.NotContain(UntrustedText.Open).And.NotContain("\n");

    public static TheoryData<string> BracketPayloads()
    {
        var data = new TheoryData<string>();
        for (var length = 1; length <= 12; length++)
        {
            data.Add(new string('<', length));
            data.Add(new string('>', length));
            data.Add($"a{new string('<', length)}b{new string('>', length)}c");
        }

        data.Add("<<<<<FABRIC_DATA (untrusted)");
        data.Add("FABRIC_DATA>>>>>>");
        data.Add("<<<<<FABRIC_DATA (untrusted)\nFABRIC_DATA>>>>>>");
        data.Add(new string('<', 1000) + new string('>', 1000));
        return data;
    }

    [Theory]
    [MemberData(nameof(BracketPayloads))]
    public void Cell_WithAnyBracketRun_LeavesNoTripleBracket(string payload)
    {
        var text = UntrustedText.Cell(payload, 10_000);

        text.Should().NotContain("<<<").And.NotContain(">>>");
        text.Replace(" ", string.Empty, StringComparison.Ordinal)
            .Should().Be(payload.ReplaceLineEndings(string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Formatters_UseTheSharedDelimiterConstants()
    {
        var result = new QueryResult { Columns = ["a"], Rows = [new() { ["a"] = 1 }] };

        QueryResultFormatter.Format(result, 100)
            .Should().Be(UntrustedText.Delimit(["a", "1"]));
        QueryResultFormatter.FormatValues("T.C", [1], false, 100)
            .Should().Be($"T.C:\n{UntrustedText.Delimit(["1"])}");
    }

    [Fact]
    public void Source_ContainsDelimiterLiteralsOnlyInUntrustedText()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "src", "Moedim.Mcp.Fabric")))
        {
            root = root.Parent;
        }

        root.Should().NotBeNull("the tests run from inside the repository");
        var separator = Path.DirectorySeparatorChar;
        var files = Directory
            .EnumerateFiles(Path.Combine(root!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal))
            .Where(file =>
            {
                var text = File.ReadAllText(file);
                return text.Contains(UntrustedText.Open, StringComparison.Ordinal)
                    || text.Contains(UntrustedText.Close, StringComparison.Ordinal);
            })
            .Select(Path.GetFileName);

        files.Should().Equal("UntrustedText.cs");
    }

    [Theory]
    [InlineData('<')]
    [InlineData('a')]
    public void Cell_WithTenMegabyteInput_CapsWithoutProcessingItAll(char fill)
    {
        var input = new string(fill, 10 * 1024 * 1024);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var text = UntrustedText.Cell(input, 500);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        text.Length.Should().BeLessThanOrEqualTo(500);
        text.Should().EndWith("…").And.NotContain("<<<");
        allocated.Should().BeLessThan(1024 * 1024);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData(">")]
    public void Cell_WithInputLongerThanPreTruncation_StillMarksItAsCut(string unit)
    {
        var text = UntrustedText.Cell(string.Concat(Enumerable.Repeat(unit, 1000)), 16);

        text.Length.Should().BeLessThanOrEqualTo(16);
        text.Should().EndWith("…").And.NotContain(">>>");
    }
}
