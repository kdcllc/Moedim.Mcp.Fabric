# Quickstart

## Installation

1. Install tools

```bash
dotnet tool restore
```

1. Restore dependencies

```bash
dotnet restore
```

## Running the MCP Server

The server supports two transport modes: **stdio** (default) and **HTTP/SSE**.

### Stdio Mode (Default)

Use stdio transport for local development with VS Code MCP extension:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
```

Or with explicit flag:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --stdio
```

### HTTP Mode

Use HTTP transport for a stateless endpoint on the local machine. It listens on localhost only and rejects requests with a non-local `Origin` header (403):

```bash
# Default port 5000
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http

# Custom port
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http --port 8080

# Disable HTTPS redirection (useful behind reverse proxy)
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http --disable-https-redirect
```

### Environment Variables

Set transport and port via environment variables:

```bash
# Enable HTTP mode
UseHttp=true dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj

# Set custom port
PORT=8080 dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http
```

**Note**: Command-line arguments take precedence over environment variables.

### Get Help

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --help
```

## Configuration

### Required Configuration

Set the Fabric workspace ID in `appsettings.json` or via environment variables:

```json
{
  "Fabric": {
    "WorkspaceId": "your-workspace-id",
    "DefaultDatasetId": "optional-default-dataset-id"
  }
}
```

Or using environment variables:

```bash
export Fabric__WorkspaceId="your-workspace-id"
export Fabric__DefaultDatasetId="optional-default-dataset-id"
```

### Optional Configuration

| Key | Default | Description |
|-----|---------|-------------|
| `Fabric:QueryEndpoint` | `Arrow` | `Arrow` (`executeDaxQueries`) or `Json` (`executeQueries`, for Push or legacy models) |
| `Fabric:MaxRows` | `500` | Maximum rows returned by a query (1-100000) |
| `Fabric:MaxCellLength` | `500` | Maximum length of a value in text output (16-100000) |
| `Fabric:QueryTimeoutSeconds` | `120` | DAX query timeout, also the per-attempt HTTP timeout (1-3600) |
| `Fabric:ApiBaseUrl` | `https://api.powerbi.com/v1.0/myorg` | Power BI REST API base URL |
| `Fabric:FabricApiBaseUrl` | `https://api.fabric.microsoft.com/v1` | Fabric REST API base URL |
| `Fabric:HttpTimeoutSeconds` | `30` | Deprecated: still validated (1-300) but not applied |

### Authentication

The server uses `DefaultAzureCredential` for authentication. Ensure you're logged in:

```bash
az login
```

The signed-in identity needs:

- Read and Build permission on the semantic models it queries.
- The tenant setting **Dataset Execute Queries REST API** enabled.
- `Workspace.Read.All` for `list_workspaces`.

Measure expressions in metadata may require write permission on the model. Without it, the rest of the metadata is still returned where the service allows.

## VS Code MCP Client Configuration

### Configure Stdio Transport

Copy the stdio configuration to activate stdio transport:

```bash
cp .vscode/mcp.stdio.local.json .vscode/mcp.json
```

The stdio mode is the default configuration and requires no additional setup.

### Configure HTTP Local Transport

1. Start the server in HTTP mode:

   ```bash
   dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http
   ```

1. Copy the HTTP local configuration:

   ```bash
   cp .vscode/mcp.http.local.json .vscode/mcp.json
   ```

### Configure VS Code with dnx (packaged server)

Use the published package via `dnx` instead of building locally:

```json
{
    "servers": {
      "Moedim.Mcp.Fabric": {
        "type": "stdio",

        "command": "dnx",
        "args": [
          "Moedim.Mcp.Fabric@1.0.0",
          "--yes"
        ],
        "env": {
          "Fabric__WorkspaceId": "${input:FabricWorkSpaceId}",
          "Fabric__DefaultDatasetId": "${input:FabricDefaultDatasetId}"
        }
      }
    },
    "inputs": [
        {
            "id": "FabricWorkSpaceId",
            "type": "promptString",
            "description": "Microsoft Fabric Workspace Id"
        },
        {
            "id": "FabricDefaultDatasetId",
            "type": "promptString",
            "description": "Microsoft Fabric Default Dataset Id"
        }
    ]
}
```

Ensure your environment variables are set before launching the MCP client. You can either set them in the `env` block above or export them in your shell:

```bash
export Fabric__WorkspaceId="your-workspace-id"
export Fabric__DefaultDatasetId="optional-default-dataset-id"
```

## Available MCP Tools

The server provides the following tools for interacting with Microsoft Fabric Semantic Models:

- `query_semantic_model` - Execute DAX queries against semantic models
- `list_semantic_models` - List all available semantic models in the workspace
- `list_workspaces` - List Fabric workspaces the signed-in identity can access
- `get_semantic_model_metadata` - Retrieve tables, columns, measures and relationships
- `get_dataset_details` - Get detailed dataset information
- `get_dataset_datasources` - List datasources configured for a dataset
- `get_dataset_parameters` - List mashup parameters for a dataset
- `get_dataset_refresh_history` - Retrieve refresh history entries
- `get_dataset_users` - List users with access to a dataset
- `aggregate_data` - Perform aggregation operations (SUM, AVG, COUNT, MIN, MAX)
- `get_distinct_values` - Retrieve distinct values from a column

All tools are read-only. `list_semantic_models` and every dataset tool accept an optional `workspaceId`.

## Troubleshooting

### Authentication Issues

If you encounter authentication errors, verify you're logged into Azure CLI:

```bash
az login
az account show
```

### Query Errors on Push or Legacy Models

Set `Fabric__QueryEndpoint=Json` and restart the server.

### Configuration Errors

Ensure `Fabric:WorkspaceId` is configured:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
# Check startup logs for configuration validation errors
```

### HTTP Port Already in Use

If port 5000 is in use, specify a different port:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http --port 8080
```
