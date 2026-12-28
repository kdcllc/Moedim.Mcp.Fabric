using AwesomeAssertions;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Extensions;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class TelemetryExtensionsTests
{
    private const string DummyConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddFabricTelemetry_WithoutConnectionString_RegistersNothing(string? connectionString)
    {
        var builder = CreateBuilder(connectionString);
        var countBefore = builder.Services.Count;

        var result = builder.AddFabricTelemetry();

        result.Should().BeSameAs(builder);
        builder.Services.Should().HaveCount(countBefore);
        builder.Services.Should().NotContain(descriptor => IsOpenTelemetry(descriptor));
    }

    [Fact]
    public void AddFabricTelemetry_WithConnectionString_RegistersAzureMonitorExport()
    {
        var builder = CreateBuilder(DummyConnectionString);

        var result = builder.AddFabricTelemetry();

        result.Should().BeSameAs(builder);
        builder.Services.Should().Contain(descriptor => descriptor.ServiceType.Name == "TracerProvider");
        builder.Services.Should().Contain(descriptor => descriptor.ServiceType.Name == "MeterProvider");

        // Resolving options only: no host is started and no exporter is created, so nothing is sent.
        using var provider = builder.Services.BuildServiceProvider();
        provider.GetRequiredService<IOptions<AzureMonitorOptions>>().Value
            .ConnectionString.Should().Be(DummyConnectionString);
    }

    private static WebApplicationBuilder CreateBuilder(string? connectionString)
    {
        var builder = WebApplication.CreateBuilder();

        // Set explicitly so an ambient AzureMonitor__ConnectionString cannot change the outcome.
        builder.Configuration["AzureMonitor:ConnectionString"] = connectionString;
        return builder;
    }

    private static bool IsOpenTelemetry(ServiceDescriptor descriptor) =>
        descriptor.ServiceType.Namespace?.StartsWith("OpenTelemetry", StringComparison.Ordinal) == true;
}
