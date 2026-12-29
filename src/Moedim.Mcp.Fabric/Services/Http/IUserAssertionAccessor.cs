namespace Moedim.Mcp.Fabric.Services.Http;

/// <summary>
/// Provides the validated incoming bearer token of the current request.
/// </summary>
public interface IUserAssertionAccessor
{
    /// <summary>
    /// Gets the validated incoming bearer token.
    /// </summary>
    /// <returns>The token for the current request, or null.</returns>
    string? GetUserAssertion();
}
