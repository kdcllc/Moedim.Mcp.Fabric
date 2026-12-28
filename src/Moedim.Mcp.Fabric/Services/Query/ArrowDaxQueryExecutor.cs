using Microsoft.Extensions.Options;
using Moedim.Mcp.Fabric.Configuration;

namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// Executes DAX queries and reads Apache Arrow results. Not implemented yet.
/// </summary>
public sealed class ArrowDaxQueryExecutor : IDaxQueryExecutor
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ArrowDaxQueryExecutor"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Factory for creating HTTP clients</param>
    /// <param name="options">Fabric configuration options</param>
    public ArrowDaxQueryExecutor(IHttpClientFactory httpClientFactory, IOptions<FabricOptions> options)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
    }

    /// <inheritdoc />
    public Task<DaxExecutionResult> ExecuteAsync(DaxExecutionRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new DaxExecutionResult { Success = false, Error = "not implemented" });
}
