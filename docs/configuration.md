---
title: Configuration
nav_order: 5
---

# Configuration

Provide settings in `appsettings.json` or as environment variables. Use a double underscore in environment variable names, for example `Fabric__MaxRows`.

## Fabric

| Key | Default | Description |
|-----|---------|-------------|
| `Fabric:WorkspaceId` | | **Required.** Fabric workspace ID |
| `Fabric:DefaultDatasetId` | | Optional dataset used when a call does not name one |
| `Fabric:ApiBaseUrl` | `https://api.powerbi.com/v1.0/myorg` | Power BI REST API base URL |
| `Fabric:FabricApiBaseUrl` | `https://api.fabric.microsoft.com/v1` | Fabric REST API base URL |
| `Fabric:QueryEndpoint` | `Arrow` | `Arrow` (`executeDaxQueries`) or `Json` (`executeQueries`, for Push or legacy models) |
| `Fabric:MaxRows` | `500` | Maximum rows returned by a query (1-100000) |
| `Fabric:MaxCellLength` | `500` | Maximum length of a string value, in text and structured output (16-100000) |
| `Fabric:QueryTimeoutSeconds` | `120` | DAX query timeout, also the per-attempt HTTP timeout (1-3600) |
| `Fabric:HttpTimeoutSeconds` | `30` | Deprecated: still validated (1-300) but not applied; use `Fabric:QueryTimeoutSeconds` |

## Authentication

Used in HTTP mode. See [App Registration](app-registration.html).

| Key | Default | Description |
|-----|---------|-------------|
| `Authentication:Enabled` | `false` | Require bearer tokens in HTTP mode |
| `Authentication:Instance` | `https://login.microsoftonline.com/` | Entra ID instance used for the authority and the token exchange |
| `Authentication:V1Issuer` | | Optional `https` issuer for v1.0 tokens outside the public cloud. The public cloud (`login.microsoftonline.com`) derives `https://sts.windows.net/{TenantId}/` and ignores this key; other clouds accept v1.0 tokens only when it is set |
| `Authentication:TenantId` | | Tenant ID (GUID), required when enabled; single tenant |
| `Authentication:ClientId` | | Application (client) ID, required when enabled |
| `Authentication:Audience` | `api://{ClientId}` | Accepted token audience (the client ID is also accepted) |
| `Authentication:Scope` | `access_as_user` | Delegated scope the token's `scp` claim must contain |
| `Authentication:TokenCacheSizeLimitMb` | `100` | Size limit of the user token cache (1-4096) |
| `Authentication:TokenCacheExpirationMinutes` | `60` | Expiration of user token cache entries (1-1440) |

When authentication is enabled, configure exactly one client credential:

| Key | Description |
|-----|-------------|
| `Authentication:ClientSecret` | Client secret |
| `Authentication:ClientCertificatePath` | Certificate file, with optional `Authentication:ClientCertificatePassword` |
| `Authentication:UseManagedIdentity` | `true` to use a managed identity; set `Authentication:ManagedIdentityClientId` for a user-assigned identity |

Do not put the secret in `appsettings.json`. For local development use user secrets (loaded only in the Development environment); in deployments use a secret store, a certificate or a managed identity.

## Http

HTTP mode only.

| Key | Default | Description |
|-----|---------|-------------|
| `Http:BindAddress` | `localhost` | Also `0.0.0.0`, `*`, `any` or an IP address (dotted-quad IPv4 or IPv6; short forms such as `10.1` are rejected). Blank means `localhost` |
| `Http:AllowedHosts` | | Accepted `Host` names; required for a non-loopback bind |
| `Http:AllowedOrigins` | | Accepted `Origin` values besides loopback |
| `Http:PublicBaseUrl` | | Externally visible origin, for example behind a reverse proxy. No path, query, user info or fragment, otherwise startup fails |
| `Http:TrustForwardedHeaders` | `false` | Apply `X-Forwarded-*` headers, only from `Http:KnownProxies` and `Http:KnownNetworks`. With both empty, any source is trusted and a startup warning is logged |
| `Http:KnownProxies` | | IP addresses of trusted proxies |
| `Http:KnownNetworks` | | Trusted proxy networks in CIDR notation |

A non-loopback `BindAddress` requires authentication and `AllowedHosts`. An exposed (non-loopback) `Kestrel:Endpoints` URL also requires both, even when `BindAddress` is loopback. On an exposed server, forwarded `Host` values must be in `AllowedHosts`.

## AzureMonitor

| Key | Default | Description |
|-----|---------|-------------|
| `AzureMonitor:ConnectionString` | | Optional; enables OpenTelemetry export to Azure Monitor |
