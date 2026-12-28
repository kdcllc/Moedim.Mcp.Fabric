using Moedim.Mcp.Fabric.Models;

namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// A request to execute a DAX query.
/// </summary>
/// <param name="WorkspaceId">The workspace ID</param>
/// <param name="DatasetId">The dataset ID</param>
/// <param name="Query">The DAX query</param>
/// <param name="RowLimit">The maximum number of rows to return</param>
public sealed record DaxExecutionRequest(string WorkspaceId, string DatasetId, string Query, int RowLimit);

/// <summary>
/// The outcome of a DAX query execution.
/// </summary>
public sealed class DaxExecutionResult
{
    /// <summary>
    /// Gets a value indicating whether the query succeeded.
    /// </summary>
    public bool Success { get; init; }

    /// <summary>
    /// Gets the query result when successful.
    /// </summary>
    public QueryResult? Result { get; init; }

    /// <summary>
    /// Gets the error message when unsuccessful.
    /// </summary>
    public string? Error { get; init; }

    /// <summary>
    /// Gets the HTTP status code, when one was received.
    /// </summary>
    public int? StatusCode { get; init; }
}
