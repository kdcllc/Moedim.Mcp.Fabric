# Moedim.Mcp.Fabric

> Model Context Protocol (MCP) server that exposes Microsoft Fabric semantic models, tables, and DAX queries to AI assistants.

[![NuGet](https://img.shields.io/nuget/v/Moedim.Mcp.Fabric.svg)](https://www.nuget.org/packages/Moedim.Mcp.Fabric)
[![Build](https://img.shields.io/badge/build-passing-brightgreen.svg)](https://github.com/kdcllc/Moedim.Mcp.Fabric/actions)

Documentation site: <https://kdcllc.github.io/Moedim.Mcp.Fabric/>

![Stand With Israel](img/IStandWithIsrael.png)

> "Moedim" is a Hebrew word that translates to "feast" or "appointed time." The feasts are signals and signs to help us know what is on the heart of HaShem.

## Hire me

Please send [email](mailto:info@kingdavidconsulting.com) if you consider to **hire me**.

[![buymeacoffee](https://www.buymeacoffee.com/assets/img/custom_images/orange_img.png)](https://www.buymeacoffee.com/vyve0og)

## Give a Star! :star:

If you like or are using this project to learn or start your solution, please give it a star. Thanks!

## Features

- **Semantic Model Discovery**: List workspaces and datasets, and read tables, columns, measures and relationships.
- **DAX Execution**: Run DAX queries against Fabric semantic models with optional dataset overrides.
- **Aggregations & Distincts**: Built-in helpers for SUM/AVG/COUNT/MIN/MAX and distinct values.
- **Typed Responses**: Formatted text from every tool, plus structured content for queries, metadata, and distinct values.
- **HTTP Authentication**: Optional Entra ID token validation with the On-Behalf-Of flow, so Fabric is called as the signed-in user.
- **Bounded Output**: Row and cell limits with truncation notices, and escaped DAX identifiers.
- **MCP-Ready Tools**: Eleven read-only MCP tools with full metadata/description attributes for better LLM guidance.

## Quick Start

### Installation

```bash
dotnet add package Moedim.Mcp.Fabric
```

### Configuration

Provide configuration via appsettings.json or environment variables:

- `Fabric:WorkspaceId` *(required)*
- `Fabric:DefaultDatasetId` *(optional)*
- `Fabric:ApiBaseUrl` (default: `https://api.powerbi.com/v1.0/myorg`)
- `Fabric:FabricApiBaseUrl` (default: `https://api.fabric.microsoft.com/v1`)
- `Fabric:QueryEndpoint` (`Arrow` or `Json`, default: `Arrow`)
- `Fabric:MaxRows` (default: `500`, range: 1-100000)
- `Fabric:MaxCellLength` (default: `500`, range: 16-100000)
- `Fabric:QueryTimeoutSeconds` (default: `120`, range: 1-3600)
- `Fabric:HttpTimeoutSeconds` *(deprecated)*: still validated (1-300) but no longer applied; use `Fabric:QueryTimeoutSeconds`

HTTP mode only:

- `Http:BindAddress` (default: `localhost`; also an IP address, `0.0.0.0`, `*` or `any`)
- `Http:AllowedHosts` (accepted `Host` names; required for a non-loopback bind)
- `Http:AllowedOrigins` (accepted `Origin` values besides loopback)
- `Http:PublicBaseUrl` (externally visible base URL, for example behind a reverse proxy; an origin only, with no path, query, user info or fragment, or startup fails)
- `Http:TrustForwardedHeaders` (default: `false`; when `true`, forwarded headers are applied only from `Http:KnownProxies` and `Http:KnownNetworks`; if both are empty, any source is trusted and a warning is logged at startup)
- `Http:KnownProxies` (proxy IP addresses, default: empty)
- `Http:KnownNetworks` (proxy networks in CIDR notation, default: empty)
- `Authentication:Enabled` (default: `false`)
- `Authentication:TenantId` and `Authentication:ClientId` (required when enabled; single tenant)
- Exactly one of `Authentication:ClientSecret`, `Authentication:ClientCertificatePath` (with `Authentication:ClientCertificatePassword`) or `Authentication:UseManagedIdentity` (with `Authentication:ManagedIdentityClientId` for a user-assigned identity)
- `Authentication:Instance` (default: `https://login.microsoftonline.com/`)
- `Authentication:V1Issuer` *(optional https URI)*: outside the public cloud, v1.0 tokens are accepted only when this is set; the public cloud derives `https://sts.windows.net/{TenantId}/` itself
- `Authentication:Audience` (default: `api://{ClientId}`)
- `Authentication:Scope` (default: `access_as_user`)
- `Authentication:TokenCacheSizeLimitMb` (default: `100`)
- `Authentication:TokenCacheExpirationMinutes` (default: `60`)
- `AzureMonitor:ConnectionString` *(optional)*: enables OpenTelemetry export to Azure Monitor

Use a double underscore in environment variable names, for example `Fabric__MaxRows`.

`Arrow` runs queries through the Power BI `executeDaxQueries` endpoint. Set `Json` to use `executeQueries`, for example for Push or legacy models.

### Authentication and Permissions

In stdio mode, and in HTTP mode without authentication, the server authenticates with `DefaultAzureCredential` (for example, after `az login`). With `Authentication:Enabled=true`, it calls Fabric on behalf of the user who sent the request. The identity used needs:

- Read and Build permission on the semantic models it queries.
- The tenant setting **Dataset Execute Queries REST API** enabled.
- `Workspace.Read.All` for `list_workspaces`.

On behalf of a user, if consent for the Fabric API delegated permission is missing, `list_workspaces` returns `Fabric API access was not granted for this user. An administrator must grant consent for the Fabric API delegated permission (see AppRegistrationSetup.md).`

Measure expressions in metadata may require write permission on the model. Without it, the rest of the metadata is still returned where the service allows.

### Transport Modes

The server supports two transport modes:

#### Stdio Mode (Default)

Use stdio transport for local development with VS Code MCP extension:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
```

Or configure in your MCP client:

```json
{
  "servers": {
    "Moedim.Mcp.Fabric": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["run", "--project", "Moedim.Mcp.Fabric.csproj"],
      "cwd": "${workspaceFolder}/src/Moedim.Mcp.Fabric"
    }
  }
}
```

Or use the published package via `dnx` (useful when you prefer not to build locally):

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

Ensure the required environment variables are populated either in the `env` block above or in your shell before launching the MCP client:

```bash
export Fabric__WorkspaceId="your-workspace-id"
export Fabric__DefaultDatasetId="optional-default-dataset-id"
```

#### HTTP Mode

Use HTTP transport to serve the endpoint at `/mcp`. By default it listens on the local machine without authentication:

```bash
# Default port 5000
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http

# Custom port
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http --port 8080
```

Or configure in your MCP client:

```json
{
  "servers": {
    "Moedim.Mcp.Fabric": {
      "type": "http",
      "url": "http://localhost:5000/mcp"
    }
  }
}
```

By default the HTTP endpoint listens on localhost only and has no authentication of its own. A non-loopback `Http:BindAddress` requires `Authentication:Enabled=true` and `Http:AllowedHosts`; otherwise startup fails with exit code 1.

- The `Host` header must be a loopback name for a loopback bind, else one listed in `Http:AllowedHosts`. It is checked before forwarded headers, so behind a proxy that rewrites `Host`, list the host the server receives.
- A request whose `Origin` header is neither loopback nor listed in `Http:AllowedOrigins` is rejected with 403.
- `GET /health` is anonymous and is not subject to host filtering.

##### Authentication

With `Authentication:Enabled=true`:

- `/mcp` requires a Microsoft Entra ID token from the configured tenant, with the configured audience and the `Authentication:Scope` scope. A missing or invalid token gets 401 with a `WWW-Authenticate` header pointing to the protected resource metadata at `/.well-known/oauth-protected-resource/mcp`; a missing scope gets 403.
- The token is exchanged through the On-Behalf-Of flow for Power BI and Fabric tokens. A failed exchange gets 401, or 503 with `Retry-After: 5` when Entra ID is unreachable. The server's own credential is never used instead.
- The transport is stateless.

See [AppRegistrationSetup.md](src/Moedim.Mcp.Fabric/AppRegistrationSetup.md) to create the app registration.

Workspace and dataset IDs that are empty, `.`, `..` or contain `/`, `\`, `?` or `#` are rejected (`Invalid workspace id` or `Invalid dataset id`) before any request is sent.

##### Containers

The `Dockerfile` runs the server as a non-root user in HTTP mode on port 8080, bound to `0.0.0.0` with authentication enabled and HTTPS redirection disabled (terminate TLS at the ingress). Docker Compose reads the configuration keys from `src/Moedim.Mcp.Fabric/.env`:

```bash
docker compose up --build
```

Shell exports do not override these values; put overrides in `.env`, or pass `-e KEY=value` to `docker compose run`. The exception is `Http__AllowedHosts__0`, which is taken from the shell or `--env-file` and defaults to `localhost`. For another host, export it or set it in `.env` and run:

```bash
docker compose --env-file src/Moedim.Mcp.Fabric/.env up --build
```

For complete details on command-line options and environment variables, run:

```bash
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --help
```

Or see [QUICKSTART.md](src/Moedim.Mcp.Fabric/QUICKSTART.md).

## Available MCP Tools

The server exposes 11 tools for interacting with Microsoft Fabric semantic models. All are annotated read-only and idempotent. `list_semantic_models` and every dataset tool accept an optional `workspaceId`, and dataset tools accept an optional `datasetId`.

Failures set `isError` with an `Error: ...` message. `query_semantic_model`, `get_semantic_model_metadata` and `get_distinct_values` return structured content as well as text.

### Data Query & Exploration

- **`query_semantic_model`** — Execute ad-hoc DAX queries against semantic models with optional dataset override
- **`list_semantic_models`** — Enumerate all datasets in the configured Fabric workspace
- **`list_workspaces`** — List the Fabric workspaces the signed-in identity can access
- **`get_semantic_model_metadata`** — Retrieve tables, columns, measures and relationships

### Dataset Information

- **`get_dataset_details`** — Get comprehensive dataset metadata (name, owner, created date, storage mode, refresh settings, security, scale-out config)
- **`get_dataset_datasources`** — List all datasources configured for a dataset
- **`get_dataset_parameters`** — Retrieve mashup parameters defined in the dataset
- **`get_dataset_refresh_history`** — View refresh history entries with status and timing information
- **`get_dataset_users`** — List principals and their access rights to a dataset

### Data Aggregation

- **`aggregate_data`** — Perform aggregation operations (SUM, AVG, COUNT, MIN, MAX) on columns
- **`get_distinct_values`** — Retrieve unique values from a specified column, up to `Fabric:MaxRows`

### Metadata

With the default `Arrow` endpoint, metadata comes from the DAX `INFO.VIEW.*` functions, so the model does not have to be a Push dataset. If the tables query fails, or `Fabric:QueryEndpoint` is `Json`, the tool uses the REST `/tables` endpoint, which covers Push datasets only. A failed columns, measures or relationships query is reported as a warning. Query results can also carry warnings.

### Output Limits

Query and distinct-value results keep at most `Fabric:MaxRows` rows, and text output says when rows were omitted. Structured query and distinct-value results also carry `truncated` and `rowLimit`. `Fabric:MaxCellLength` shortens string values in both the text output and the structured content. Text from query, distinct-value, metadata, workspace and dataset list tools, and from the dataset information tools (details, datasources, parameters, refresh history, users), is wrapped in `<<<FABRIC_DATA (untrusted)` ... `FABRIC_DATA>>>` markers so that model text is treated as data.

## Local Development

```bash
dotnet build
dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
```

Debugging in VS Code: use the `.NET: Debug MCP Server` launch profile.

## Packaging

- The NuGet package embeds the project README and uses the icon at `img/icon.png`.
- Pack with `dotnet pack -c Release` to produce the MCP server package.

## Releases and Versioning

- Pull requests target `master`. There is no `dev` branch. A change under `src/` needs a `CHANGELOG.md` entry unless the pull request is labelled `skip-changelog`.
- Releases are published only by a merge to `master`, with notes from the `[Unreleased]` section of `CHANGELOG.md`.
- Previews are published by running the publish workflow manually from a `feat/`, `feature/` or `fix/` branch. They get a prerelease version such as `X.Y.Z-<branch-name-without-prefix>.N`; an optional `version` input overrides it and must also be a prerelease.
- Commit prefixes set the version increment: `BREAKING CHANGE:` major, `CHANGE:` minor, others patch.
- Every merge to `master` gets its own release run.
- `scripts/gitversion.sh` prints the local version using GitVersion in Docker, run as the current user.

## License

MIT License. See LICENSE.

## References

- [text](https://github.com/modelcontextprotocol/csharp-sdk)
- [Model Context Protocol .NET Samples](https://github.com/microsoft/mcp-dotnet-samples)
- [Create a minimal MCP server using C# and publish to NuGet](https://learn.microsoft.com/en-us/dotnet/ai/quickstarts/build-mcp-server)
- [modelcontextprotocol/csharp-sdk](https://github.com/modelcontextprotocol/csharp-sdk)
