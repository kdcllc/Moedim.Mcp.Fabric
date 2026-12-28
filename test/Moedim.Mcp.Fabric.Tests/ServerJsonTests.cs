using System.Text.Json;
using AwesomeAssertions;
using Xunit;

namespace Moedim.Mcp.Fabric.Tests;

public class ServerJsonTests
{
    private static JsonElement Load()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Moedim.Mcp.Fabric.sln")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the repository root holds the solution file");
        var path = Path.Combine(directory!.FullName, "src", "Moedim.Mcp.Fabric", ".mcp", "server.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    [Fact]
    public void ServerJson_Schema_Is20251211()
        => Load().GetProperty("$schema").GetString()
            .Should().Be("https://static.modelcontextprotocol.io/schemas/2025-12-11/server.schema.json");

    [Theory]
    [InlineData("Fabric__WorkspaceId", true)]
    [InlineData("Fabric__DefaultDatasetId", false)]
    public void ServerJson_EnvironmentVariable_HasExpectedRequirement(string name, bool required)
    {
        var variable = Load().GetProperty("packages")[0].GetProperty("environmentVariables")
            .EnumerateArray()
            .Single(v => v.GetProperty("name").GetString() == name);

        variable.GetProperty("isRequired").GetBoolean().Should().Be(required);
    }
}
