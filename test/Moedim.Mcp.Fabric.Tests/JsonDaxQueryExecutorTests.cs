using System.Net;
using AwesomeAssertions;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class JsonDaxQueryExecutorTests
{
    private const string TwoRows =
        """{"results":[{"tables":[{"rows":[{"Sales[Amount]":1,"Sales[Name]":"a"},{"Sales[Amount]":2.5,"Sales[Name]":null}]}]}]}""";

    private static async Task<(DaxExecutionResult Result, StubHttpMessageHandler Handler)> RunAsync(
        HttpResponseMessage response, int rowLimit = 10)
    {
        var handler = new StubHttpMessageHandler(response);
        var executor = new JsonDaxQueryExecutor(new StubHttpClientFactory(handler), TestData.Options());
        var result = await executor.ExecuteAsync(
            new DaxExecutionRequest("ws", "ds", "EVALUATE T", rowLimit), TestContext.Current.CancellationToken);
        return (result, handler);
    }

    [Fact]
    public async Task ExecuteAsync_WithRows_ParsesValuesAndKeepsColumnNames()
    {
        var (result, handler) = await RunAsync(TestData.Json(TwoRows));

        result.Success.Should().BeTrue();
        result.Result!.Columns.Should().Equal("Sales[Amount]", "Sales[Name]");
        result.Result.Rows[0]["Sales[Amount]"].Should().Be(1L);
        result.Result.Rows[1]["Sales[Amount]"].Should().Be(2.5m);
        result.Result.Rows[1]["Sales[Name]"].Should().BeNull();
        result.Result.Truncated.Should().BeFalse();
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Uri.AbsoluteUri.Should().EndWith("/groups/ws/datasets/ds/executeQueries");
        request.Body.Should().Contain("\"includeNulls\":true");
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2, 2, false)]
    public async Task ExecuteAsync_AtRowLimit_CapsAndFlagsTruncation(int limit, int count, bool truncated)
    {
        var (result, _) = await RunAsync(TestData.Json(TwoRows), limit);

        result.Result!.Rows.Should().HaveCount(count);
        result.Result.Truncated.Should().Be(truncated);
    }

    [Fact]
    public async Task ExecuteAsync_WithErrorStatus_ReturnsFailureWithStatusAndMessage()
    {
        var (result, _) = await RunAsync(TestData.Json("""{"error":{"message":"bad column"}}""", HttpStatusCode.BadRequest));

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        result.Error.Should().Be("bad column");
    }

    [Fact]
    public async Task ExecuteAsync_WithErrorInsideOkResult_ReturnsFailure()
    {
        var (result, _) = await RunAsync(TestData.Json("""{"results":[{"error":{"message":"inner"}}]}"""));

        result.Success.Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"results":[]}""")]
    [InlineData("""{"results":[{"tables":[]}]}""")]
    [InlineData("""{"results":[{"tables":[{"rows":[]}]}]}""")]
    public async Task ExecuteAsync_WithEmptyResult_SucceedsWithNoRows(string json)
    {
        var (result, _) = await RunAsync(TestData.Json(json));

        result.Success.Should().BeTrue();
        result.Result!.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_WithMalformedBody_ReturnsFailure()
    {
        var (result, _) = await RunAsync(TestData.Json("not json"));

        result.Success.Should().BeFalse();
        result.Error.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("""{"results":[{"tables":[{"columns":[{"name":"a"},{"name":"b"}],"rows":[]}]}]}""", new[] { "a", "b" })]
    [InlineData("""{"results":[{"tables":[{"columns":[{"name":"a"}]}]}]}""", new[] { "a" })]
    [InlineData("""{"results":[{"tables":[{"rows":[]}]}]}""", new string[0])]
    public async Task ExecuteAsync_WithNoRows_KeepsColumnNamesFromMetadata(string json, string[] columns)
    {
        var (result, _) = await RunAsync(TestData.Json(json));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().BeEmpty();
        result.Result.Columns.Should().Equal(columns);
    }
}
