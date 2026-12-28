using System.Reflection;
using Moedim.Mcp.Fabric.Tools;
using ModelContextProtocol.Server;

namespace Moedim.Mcp.Fabric.Extensions;

/// <summary>
/// Describes the MCP tools exposed by the server.
/// </summary>
public static class ToolCatalog
{
    /// <summary>
    /// Gets the names of the registered MCP tools, found by reflection on <see cref="FabricSemanticModelTools"/>.
    /// </summary>
    /// <returns>The tool names in ordinal order.</returns>
    public static IReadOnlyList<string> GetToolNames() =>
        typeof(FabricSemanticModelTools)
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();
}
