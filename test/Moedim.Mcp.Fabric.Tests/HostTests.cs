using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moedim.Mcp.Fabric.Extensions;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class HostTests
{
    [Fact]
    public void GetToolNames_WithAllTools_ReturnsElevenNamesInOrder()
        => ToolCatalog.GetToolNames().Should().Equal(
            "aggregate_data",
            "get_dataset_datasources",
            "get_dataset_details",
            "get_dataset_parameters",
            "get_dataset_refresh_history",
            "get_dataset_users",
            "get_distinct_values",
            "get_semantic_model_metadata",
            "list_semantic_models",
            "list_workspaces",
            "query_semantic_model");

    private static async Task<(int Status, bool NextCalled)> InvokeAsync(string? origin, string[]? allowedOrigins = null)
    {
        var called = false;
        await using var services = new ServiceCollection().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        if (allowedOrigins is null)
        {
            app.UseLocalOriginGuard();
        }
        else
        {
            app.UseLocalOriginGuard(allowedOrigins);
        }

        app.Run(_ =>
        {
            called = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        await app.Build()(context);
        return (context.Response.StatusCode, called);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:3000")]
    [InlineData("http://127.0.0.1:5000")]
    [InlineData("http://[::1]:5000")]
    public async Task UseLocalOriginGuard_WithLocalOrNoOrigin_CallsNext(string? origin)
    {
        var (status, called) = await InvokeAsync(origin);

        called.Should().BeTrue();
        status.Should().Be(200);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://localhost.evil.example")]
    [InlineData("null")]
    public async Task UseLocalOriginGuard_WithForeignOrigin_Returns403(string origin)
    {
        var (status, called) = await InvokeAsync(origin);

        called.Should().BeFalse();
        status.Should().Be(403);
    }

    [Theory]
    [InlineData("https://app.example")]
    [InlineData("HTTPS://APP.EXAMPLE")]
    [InlineData("https://app.example:443")]
    [InlineData("http://tools.example:8080")]
    [InlineData("http://localhost:3000")]
    public async Task UseLocalOriginGuard_WithAllowedOrLocalOrigin_CallsNext(string origin)
    {
        var (status, called) = await InvokeAsync(origin, ["https://App.Example/", "http://tools.example:8080"]);

        called.Should().BeTrue();
        status.Should().Be(200);
    }

    [Theory]
    [InlineData("http://app.example")]
    [InlineData("https://app.example:8443")]
    [InlineData("https://app.example.evil.example")]
    [InlineData("https://sub.app.example")]
    [InlineData("null")]
    public async Task UseLocalOriginGuard_WithOriginNotInAllowedList_Returns403(string origin)
    {
        var (status, called) = await InvokeAsync(origin, ["https://app.example", "not a uri"]);

        called.Should().BeFalse();
        status.Should().Be(403);
    }
}
