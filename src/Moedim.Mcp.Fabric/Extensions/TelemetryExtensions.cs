using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Extension methods for configuring optional telemetry in HTTP mode.
/// </summary>
public static class TelemetryExtensions
{
    private const string ConnectionStringKey = "AzureMonitor:ConnectionString";

    /// <summary>
    /// Enables OpenTelemetry with Azure Monitor export when <c>AzureMonitor:ConnectionString</c> is configured.
    /// Telemetry is off by default: without a connection string nothing is registered.
    /// </summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The same builder for chaining.</returns>
    public static WebApplicationBuilder AddFabricTelemetry(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var connectionString = builder.Configuration[ConnectionStringKey];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return builder;
        }

        builder.Services
            .AddOpenTelemetry()
            .UseAzureMonitor(options => options.ConnectionString = connectionString);

        return builder;
    }
}
