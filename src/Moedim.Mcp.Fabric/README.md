# Moedim.Mcp.Fabric

A read-only Model Context Protocol (MCP) server that exposes Microsoft Fabric semantic models (Power BI datasets) to AI assistants through DAX queries.

## Requirements

- .NET 10 SDK or later
- Azure credentials usable by `DefaultAzureCredential` (for example, `az login`)
- Read and Build permission on the semantic models
- The tenant setting **Dataset Execute Queries REST API** enabled
- `Workspace.Read.All` for `list_workspaces`

## Configuration

| Key | Default |
|-----|---------|
| `Fabric:WorkspaceId` | required |
| `Fabric:DefaultDatasetId` | none |
| `Fabric:QueryEndpoint` | `Arrow` (`Arrow` or `Json`) |
| `Fabric:MaxRows` | `500` |
| `Fabric:MaxCellLength` | `500` |
| `Fabric:QueryTimeoutSeconds` | `120` |
| `Fabric:ApiBaseUrl` | `https://api.powerbi.com/v1.0/myorg` |
| `Fabric:FabricApiBaseUrl` | `https://api.fabric.microsoft.com/v1` |

Use a double underscore in environment variable names, for example `Fabric__WorkspaceId`. `Fabric:HttpTimeoutSeconds` is deprecated: it is still validated but not applied.

## MCP client wiring

```json
{
  "servers": {
    "Moedim.Mcp.Fabric": {
      "type": "stdio",
      "command": "dnx",
      "args": ["Moedim.Mcp.Fabric@1.0.0", "--yes"],
      "env": {
        "Fabric__WorkspaceId": "your-workspace-id"
      }
    }
  }
}
```

From a source checkout, use the stdio command `dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj`.

`--http` (with optional `--port`, default 5000) serves `http://localhost:5000/mcp`. It listens on localhost only and rejects requests with a non-local `Origin` header.

## Tools

All tools are read-only. `list_semantic_models` and every dataset tool accept an optional `workspaceId`; dataset tools accept an optional `datasetId`.

### Data Query & Exploration

- `query_semantic_model` — execute DAX queries (structured content and text)
- `list_semantic_models` — list datasets in a workspace
- `list_workspaces` — list workspaces the signed-in identity can access
- `get_semantic_model_metadata` — tables, columns, measures and relationships (structured content and text)

### Dataset Information

- `get_dataset_details` — dataset metadata
- `get_dataset_datasources` — datasources of a dataset
- `get_dataset_parameters` — mashup parameters
- `get_dataset_refresh_history` — refresh history
- `get_dataset_users` — principals with access

### Data Aggregation

- `aggregate_data` — SUM, AVG, COUNT, MIN, MAX on a column
- `get_distinct_values` — unique values of a column (structured content and text)

## Behavior

- Query and distinct-value results are limited to `Fabric:MaxRows` rows, with a truncation notice in the text output. Structured distinct-value results also carry `truncated` and `rowLimit`.
- Metadata uses the DAX `INFO.VIEW.*` functions with the `Arrow` endpoint. If that fails, or with `Json`, it uses the REST `/tables` endpoint, which covers Push datasets only.
- Measure expressions may require write permission on the model.

## Pack

```bash
dotnet pack src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj -c Release
```

See [QUICKSTART.md](https://github.com/kdcllc/Moedim.Mcp.Fabric/blob/master/src/Moedim.Mcp.Fabric/QUICKSTART.md) for more.
