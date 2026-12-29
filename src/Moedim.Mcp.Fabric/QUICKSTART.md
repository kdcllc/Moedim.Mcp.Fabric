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

Use HTTP transport to serve the MCP endpoint at `/mcp`. By default authentication is disabled, the server listens on localhost only, and it rejects requests with an `Origin` header that is neither loopback nor listed in `Http:AllowedOrigins` (403). `GET /health` answers 200 without authentication. The transport is stateless only when `Authentication:Enabled=true` (see [HTTP Mode with Authentication](#http-mode-with-authentication)):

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

### HTTP Mode with Authentication

With `Authentication:Enabled=true`, `/mcp` requires a Microsoft Entra ID bearer token from a single tenant, and Fabric and Power BI are called on behalf of that user (OBO). The server never falls back to its own credential. Set up the app registration first: [AppRegistrationSetup.md](AppRegistrationSetup.md).

```bash
export Authentication__Enabled=true
export Authentication__TenantId="your-tenant-id"
export Authentication__ClientId="your-app-client-id"

# Keep the secret in user secrets. They are loaded only in the Development environment.
dotnet user-secrets set "Authentication:ClientSecret" "your-client-secret" --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
DOTNET_ENVIRONMENT=Development dotnet run --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj --http
```

Configure exactly one client credential: `ClientSecret`, `ClientCertificatePath` (with optional `ClientCertificatePassword`), or `UseManagedIdentity=true` (with optional `ManagedIdentityClientId`).

| Key | Default | Description |
|-----|---------|-------------|
| `Authentication:Enabled` | `false` | Require bearer tokens in HTTP mode |
| `Authentication:Instance` | `https://login.microsoftonline.com/` | Entra ID instance used for the authority and the token exchange |
| `Authentication:V1Issuer` | | Optional `https` issuer for v1.0 tokens outside the public cloud. The public cloud (`login.microsoftonline.com`) derives `https://sts.windows.net/{TenantId}/` and ignores this key; other clouds accept v1.0 tokens only when it is set |
| `Authentication:TenantId` | | Tenant ID (GUID), required when enabled |
| `Authentication:ClientId` | | Application (client) ID, required when enabled |
| `Authentication:Audience` | `api://{ClientId}` | Accepted token audience (the client ID is also accepted) |
| `Authentication:Scope` | `access_as_user` | Delegated scope the token's `scp` claim must contain |
| `Authentication:TokenCacheSizeLimitMb` | `100` | Size limit of the user token cache (1-4096) |
| `Authentication:TokenCacheExpirationMinutes` | `60` | Expiration of user token cache entries (1-1440) |

Responses from `/mcp`:

- Missing or invalid token: 401 with a `WWW-Authenticate` header that carries `resource_metadata`.
- Token without the required scope: 403.
- Token exchange rejected: 401. Entra ID unreachable: 503 with `Retry-After: 5`.
- The protected resource metadata is at `/.well-known/oauth-protected-resource/mcp`.

#### Network settings

| Key | Default | Description |
|-----|---------|-------------|
| `Http:BindAddress` | `localhost` | Also `0.0.0.0`, `*`, `any` or an IP address (dotted-quad IPv4 or IPv6; short forms such as `10.1` are rejected). Blank means `localhost` |
| `Http:AllowedHosts` | | Accepted `Host` names; required for a non-loopback bind |
| `Http:AllowedOrigins` | | Accepted `Origin` values besides loopback |
| `Http:PublicBaseUrl` | | Externally visible origin, for example behind a reverse proxy. No path, query, user info or fragment, otherwise startup fails |
| `Http:TrustForwardedHeaders` | `false` | Apply `X-Forwarded-*` headers, only from `Http:KnownProxies` and `Http:KnownNetworks`. With both empty, any source is trusted and a startup warning is logged |
| `Http:KnownProxies` | | IP addresses of trusted proxies |
| `Http:KnownNetworks` | | Trusted proxy networks in CIDR notation |

A non-loopback `BindAddress` requires authentication and `AllowedHosts`; otherwise the server prints the errors to stderr and exits with code 1. An exposed (non-loopback) `Kestrel:Endpoints` URL requires authentication, and `Host` names are then filtered against `AllowedHosts` even when `BindAddress` is loopback. Otherwise a loopback bind accepts only loopback `Host` names. On an exposed server, forwarded `Host` values must also be in `AllowedHosts`. The `Host` header is checked as received, before forwarded headers, so behind a proxy that rewrites it, list the upstream host. `/health` is not host filtered.

### Docker

The image runs HTTP mode on port 8080 with authentication enabled, binds `0.0.0.0` and expects TLS to terminate at the ingress. Copy `src/Moedim.Mcp.Fabric/.env.sample` to `src/Moedim.Mcp.Fabric/.env`, set `Fabric__WorkspaceId`, `Authentication__TenantId`, `Authentication__ClientId` and one client credential, then run from the repository root:

```bash
docker compose up --build
```

Compose reads the configuration keys from that `.env` file, and shell exports do not override them: put overrides in `.env` or pass `-e KEY=value` to `docker compose run`. The exception is `Http__AllowedHosts__0`, which is taken from the shell or `--env-file` and defaults to `localhost`. For a public host name, either export it or run:

```bash
docker compose --env-file src/Moedim.Mcp.Fabric/.env up --build
``` Use `GET /health` for liveness and readiness probes.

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

In stdio mode, and in HTTP mode with authentication disabled, the server calls Fabric with `DefaultAzureCredential`. With authentication enabled it uses the caller's identity instead (see [HTTP Mode with Authentication](#http-mode-with-authentication)). For local use, ensure you're logged in:

```bash
az login
```

The signed-in identity (the calling user when authentication is enabled) needs:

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
