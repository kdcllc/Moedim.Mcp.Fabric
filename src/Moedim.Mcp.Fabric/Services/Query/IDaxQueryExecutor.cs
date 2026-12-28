namespace Moedim.Mcp.Fabric.Services.Query;

/// <summary>
/// Executes DAX queries against a semantic model.
/// </summary>
public interface IDaxQueryExecutor
{
    /// <summary>
    /// Executes a DAX query.
    /// </summary>
    /// <param name="request">The query to execute</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The execution result</returns>
    Task<DaxExecutionResult> ExecuteAsync(DaxExecutionRequest request, CancellationToken cancellationToken = default);
}
