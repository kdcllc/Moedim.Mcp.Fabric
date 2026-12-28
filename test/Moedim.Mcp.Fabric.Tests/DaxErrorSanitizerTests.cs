using AwesomeAssertions;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class DaxErrorSanitizerTests
{
    [Fact]
    public void Sanitize_WithUrlBearerAndJwt_RemovesThem()
    {
        var text = DaxErrorSanitizer.Sanitize(
            "see https://api.powerbi.com/v1.0/x?y=1 header Bearer abc.def-ghi raw eyJhbGci.eyJzdWIi.sig");

        text.Should().Be("see [url removed] header [token removed] raw [token removed]");
    }

    [Theory]
    [InlineData("""{"error":{"code":"x","pbi.error":{"details":[{"detail":{"value":"column missing"}}]}}}""")]
    [InlineData("""{"error":{"pbi":{"error":{"details":[{"detail":{"value":"column missing"}}]}}}}""")]
    public void Sanitize_WithPbiErrorDetail_ExtractsDetail(string raw)
        => DaxErrorSanitizer.Sanitize(raw).Should().Be("column missing");

    [Fact]
    public void Sanitize_WithPlainErrorMessage_ExtractsMessage()
        => DaxErrorSanitizer.Sanitize("""{"error":{"message":"nope"}}""").Should().Be("nope");

    [Theory]
    [InlineData(1000, 1000)]
    [InlineData(1001, 1000)]
    public void Sanitize_AtLengthBoundary_CapsAt1000(int input, int expected)
        => DaxErrorSanitizer.Sanitize(new string('a', input)).Should().HaveLength(expected);

    [Fact]
    public void Sanitize_WithBlankInput_ReturnsGenericMessage()
        => DaxErrorSanitizer.Sanitize(" ").Should().Be("Query failed");
}
