using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json;
using Apache.Arrow;
using Apache.Arrow.Types;
using AwesomeAssertions;
using Moedim.Mcp.Fabric.Services.Query;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class ArrowDaxQueryExecutorTests
{
    private static async Task<(DaxExecutionResult Result, StubHttpMessageHandler Handler)> RunAsync(
        HttpResponseMessage response, int rowLimit = 10)
    {
        var handler = new StubHttpMessageHandler(response);
        var executor = new ArrowDaxQueryExecutor(new StubHttpClientFactory(handler), TestData.Options());
        var result = await executor.ExecuteAsync(
            new DaxExecutionRequest("ws", "ds", "EVALUATE T", rowLimit), TestContext.Current.CancellationToken);
        return (result, handler);
    }

    private static byte[] Typed() => TestData.Stream(
        [
            new Field("Sales[Amount]", Int64Type.Default, true),
            new Field("Sales[Name]", StringType.Default, true),
            new Field("Ratio", DoubleType.Default, true),
            new Field("Flag", BooleanType.Default, true)
        ],
        [
            new Int64Array.Builder().Append(1).Append(2).AppendNull().Build(),
            new StringArray.Builder().Append("a").Append("b").Append("c").Build(),
            new DoubleArray.Builder().Append(1.5).Append(2).Append(3).Build(),
            new BooleanArray.Builder().Append(true).Append(false).Append(true).Build()
        ],
        3);

    [Fact]
    public async Task ExecuteAsync_WithLz4Stream_DecodesColumnsRowsAndTypes()
    {
        var (result, handler) = await RunAsync(TestData.Arrow(Typed()));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Columns.Should().Equal("Sales[Amount]", "Sales[Name]", "Ratio", "Flag");
        result.Result.Rows.Should().HaveCount(3);
        result.Result.Rows[0]["Sales[Amount]"].Should().Be(1L);
        result.Result.Rows[0]["Sales[Name]"].Should().Be("a");
        result.Result.Rows[0]["Ratio"].Should().Be(1.5);
        result.Result.Rows[0]["Flag"].Should().Be(true);
        result.Result.Rows[2]["Sales[Amount]"].Should().BeNull();
        result.Result.Truncated.Should().BeFalse();
        handler.Requests.Should().ContainSingle().Which.Accept.Should().Be("application/vnd.apache.arrow.stream");
    }

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(3, 3, false)]
    public async Task ExecuteAsync_AtRowLimit_CapsAndRequestsOneExtraRow(int limit, int count, bool truncated)
    {
        var (result, handler) = await RunAsync(TestData.Arrow(Typed()), limit);

        result.Result!.Rows.Should().HaveCount(count);
        result.Result.Truncated.Should().Be(truncated);
        using var body = JsonDocument.Parse(handler.Requests[0].Body);
        body.RootElement.GetProperty("resultSetRowCountLimit").GetInt32().Should().Be(limit + 1);
    }

    [Fact]
    public async Task ExecuteAsync_WithErrorRowsetAfterData_ReturnsFailure()
    {
        var error = TestData.Stream(
            [new Field("ErrorDescription", StringType.Default, true)],
            [new StringArray.Builder().Append("row text").Build()],
            1,
            new Dictionary<string, string> { ["IsError"] = "true", ["FaultString"] = "query blew up" });

        var (result, _) = await RunAsync(TestData.Arrow(Typed(), error));

        result.Success.Should().BeFalse();
        result.Error.Should().Be("query blew up");
        result.Result.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_WithErrorRowsetWithoutFaultString_UsesErrorColumn()
    {
        var error = TestData.Stream(
            [new Field("ErrorDescription", StringType.Default, true)],
            [new StringArray.Builder().Append("row text").Build()],
            1,
            new Dictionary<string, string> { ["IsError"] = "true" });

        var (result, _) = await RunAsync(TestData.Arrow(error));

        result.Error.Should().Be("row text");
    }

    [Fact]
    public async Task ExecuteAsync_WithTruncatedErrorRowsetAfterData_ReturnsFailure()
    {
        var error = TestData.Stream(
            [new Field("ErrorDescription", StringType.Default, true)],
            [new StringArray.Builder().Append("row text").Build()],
            1,
            new Dictionary<string, string> { ["IsError"] = "true", ["FaultString"] = "query blew up" });

        var (result, _) = await RunAsync(TestData.Arrow(Typed(), error[..^16]));

        result.Success.Should().BeFalse();
        result.Error.Should().Be("query blew up");
    }

    [Fact]
    public async Task ExecuteAsync_WithNoRows_SucceedsWithEmptyResult()
    {
        var (result, _) = await RunAsync(TestData.Arrow(TestData.StringStream(["a"])));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().BeEmpty();
        result.Result.Columns.Should().Equal("a");
    }

    private static readonly byte[] EndOfStream = [0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0];

    private static byte[] Junk(string kind) => kind switch
    {
        "text" => Encoding.UTF8.GetBytes("this is not an arrow stream"),
        "short" => [1, 2],
        "huge-length" => [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 1],
        "bad-metadata" => [0xFF, 0xFF, 0xFF, 0xFF, 64, 0, 0, 0, .. Enumerable.Repeat((byte)0x7F, 64)],
        "truncated-stream" => Typed()[..^40],
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    [Theory]
    [InlineData(8)]
    [InlineData(4)]
    public async Task ExecuteAsync_WithEndOfStreamMarkerBeforeData_DecodesFollowingStream(int markerLength)
    {
        var (result, _) = await RunAsync(TestData.Arrow(EndOfStream[^markerLength..], Typed()));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().HaveCount(3);
        result.Result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task ExecuteAsync_WithOnlyEndOfStreamMarker_SucceedsWithEmptyResult()
    {
        var (result, _) = await RunAsync(TestData.Arrow(EndOfStream));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Columns.Should().BeEmpty();
        result.Result.Warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData("text")]
    [InlineData("short")]
    [InlineData("huge-length")]
    [InlineData("bad-metadata")]
    [InlineData("truncated-stream")]
    public async Task ExecuteAsync_WithTrailingJunkAfterResult_ReturnsResultWithWarning(string kind)
    {
        var (result, _) = await RunAsync(TestData.Arrow(Typed(), Junk(kind)));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().HaveCount(3);
        result.Result.Warnings.Should().ContainSingle().Which.Should().Contain("could not be decoded");
    }

    [Theory]
    [InlineData("text")]
    [InlineData("short")]
    [InlineData("huge-length")]
    [InlineData("bad-metadata")]
    public async Task ExecuteAsync_WithOnlyJunk_ReturnsDecodeFailure(string kind)
    {
        var (result, _) = await RunAsync(TestData.Arrow(Junk(kind)));

        result.Success.Should().BeFalse();
        result.Error.Should().Be("The query response could not be decoded");
        result.Result.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_WithErrorStatus_ReturnsFailureWithStatus()
    {
        var (result, _) = await RunAsync(TestData.Json("""{"error":{"message":"denied"}}""", HttpStatusCode.Forbidden));

        result.Success.Should().BeFalse();
        result.StatusCode.Should().Be(403);
        result.Error.Should().Be("denied");
    }

    [Fact]
    public async Task ExecuteAsync_WithEmptyBody_ReturnsFailure()
    {
        var (result, _) = await RunAsync(TestData.Arrow());

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("empty response");
    }

    private static byte[] OneCell(int length, bool compressed)
    {
        var values = new StringArray.Builder().Append(new string('x', length)).Build();
        if (compressed)
        {
            return TestData.Stream([new Field("a", StringType.Default, true)], [values], 1);
        }

        var schema = new Schema([new Field("a", StringType.Default, true)], null);
        using var stream = new MemoryStream();
        using (var batch = new RecordBatch(schema, [values], 1))
        using (var writer = new Apache.Arrow.Ipc.ArrowStreamWriter(stream, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(batch);
            writer.WriteEnd();
        }

        return stream.ToArray();
    }

    // One row and one column give a cap of 64 KiB.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_WithBatchOverSizeCap_FailsToDecode(bool compressed)
    {
        var (result, _) = await RunAsync(TestData.Arrow(OneCell(70_000, compressed)), rowLimit: 1);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("The query response could not be decoded");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_WithBatchUnderSizeCap_Decodes(bool compressed)
    {
        var (result, _) = await RunAsync(TestData.Arrow(OneCell(60_000, compressed)), rowLimit: 1);

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().ContainSingle().Which["a"].Should().Be(new string('x', 60_000));
    }

    [Fact]
    public async Task ExecuteAsync_WithBodyLongerThanRemainingBytes_FailsToDecode()
    {
        var stream = OneCell(1_000, compressed: false);

        var (result, _) = await RunAsync(TestData.Arrow(stream[..^500]));

        result.Success.Should().BeFalse();
        result.Error.Should().Be("The query response could not be decoded");
    }

    // Points the schema message's header_type field far outside the metadata.
    private static byte[] WithOutOfBoundsFieldOffset()
    {
        var bytes = Typed();
        var metadata = bytes.AsSpan(8);
        var table = BinaryPrimitives.ReadInt32LittleEndian(metadata);
        var vtable = table - BinaryPrimitives.ReadInt32LittleEndian(metadata[table..]);
        BinaryPrimitives.WriteUInt16LittleEndian(metadata[(vtable + 6)..], ushort.MaxValue);
        return bytes;
    }

    [Fact]
    public async Task ExecuteAsync_WithOutOfBoundsFieldOffset_FailsToDecode()
    {
        var (result, _) = await RunAsync(TestData.Arrow(WithOutOfBoundsFieldOffset()));

        result.Success.Should().BeFalse();
        result.Error.Should().Be("The query response could not be decoded");
    }

    [Fact]
    public async Task ExecuteAsync_WithOutOfBoundsFieldOffsetAfterResult_ReturnsResultWithWarning()
    {
        var (result, _) = await RunAsync(TestData.Arrow(Typed(), WithOutOfBoundsFieldOffset()));

        result.Success.Should().BeTrue(result.Error);
        result.Result!.Rows.Should().HaveCount(3);
        result.Result.Warnings.Should().ContainSingle().Which.Should().Contain("could not be decoded");
    }
}
