# App Registration Setup Guide

> Based on the guide contributed by Miles Barnes in PR #1, adapted to the single-tenant implementation in this repository.

This guide sets up the Microsoft Entra ID app registrations needed to run the server in HTTP mode with `Authentication:Enabled=true`. Stdio mode, and HTTP mode without authentication, do not need it.

## Overview

| App registration | Purpose |
|------------------|---------|
| `fabric-mcp-server` | Exposes the MCP server as an API, and exchanges the caller's token On-Behalf-Of (OBO) |
| `fabric-mcp-client` | Used by client applications to obtain tokens for the MCP server |

The names are suggestions. The flow is:

1. The client gets a token for `fabric-mcp-server` with the `access_as_user` scope.
2. The client calls `/mcp` with `Authorization: Bearer <token>`.
3. The server validates the token and exchanges it for tokens for `https://analysis.windows.net/powerbi/api/.default` and `https://api.fabric.microsoft.com/.default`.
4. The server calls Power BI and Fabric as the user.

## Step 1: Server app registration

1. In the [Azure Portal](https://portal.azure.com), go to **Microsoft Entra ID** > **App registrations** > **New registration**.
2. Name it `fabric-mcp-server`, select **Accounts in this organizational directory only (Single tenant)**, leave the redirect URI blank and register.
3. Note the **Application (client) ID** and **Directory (tenant) ID**.

### Expose the API

1. Under **Expose an API**, set the **Application ID URI** to `api://<server-client-id>`. If you use another value, set `Authentication:Audience` to it.
2. **Add a scope** named `access_as_user`, fill in the consent texts and enable it. If you use another name, set `Authentication:Scope` to it.

### API permissions

1. Under **API permissions**, choose **Add a permission** > **APIs my organization uses** > **Power BI Service** > **Delegated permissions**.
2. Select `Dataset.Read.All` and `Workspace.Read.All`.
3. **Grant admin consent** (requires an administrator role).

### Client credential

The server needs exactly one of the following.

- **Client secret**: create it under **Certificates & secrets** and copy the value. Set `Authentication:ClientSecret`.
- **Certificate**: upload the public key under **Certificates & secrets**. Set `Authentication:ClientCertificatePath` to the certificate file (PKCS#12, for example `.pfx`) and, if it has one, `Authentication:ClientCertificatePassword`.
- **Managed identity (federated credential)**: add a federated credential for the managed identity of the host, with audience `api://AzureADTokenExchange`. Set `Authentication:UseManagedIdentity=true`, and `Authentication:ManagedIdentityClientId` for a user-assigned identity (omit it for system-assigned).

## Step 2: Client app registration

1. Register `fabric-mcp-client` as **Single tenant**, with the redirect URI your client type needs.
2. Under **API permissions**, choose **Add a permission** > **My APIs** > `fabric-mcp-server` > **Delegated permissions** > `access_as_user`, then grant admin consent.
3. For desktop, CLI or native clients, set **Allow public client flows** to **Yes** under **Authentication**. Confidential clients create their own secret.
4. Optionally, add the client ID under **Expose an API** > **Authorized client applications** in `fabric-mcp-server`.

Give client developers these values:

| Property | Value |
|----------|-------|
| Client ID | `<client-client-id>` |
| Tenant ID | `<tenant-id>` |
| Authority | `https://login.microsoftonline.com/<tenant-id>` |
| Scope | `api://<server-client-id>/access_as_user` |

## Step 3: Configure the server

```json
{
  "Authentication": {
    "Enabled": true,
    "TenantId": "<tenant-id>",
    "ClientId": "<server-client-id>"
  },
  "Fabric": {
    "WorkspaceId": "<your-fabric-workspace-id>"
  }
}
```

Do not put the secret in `appsettings.json`. For local development use user secrets, which are loaded only in the Development environment:

```bash
dotnet user-secrets set "Authentication:ClientSecret" "<client-secret>" --project src/Moedim.Mcp.Fabric/Moedim.Mcp.Fabric.csproj
```

Outside the public cloud, also set `Authentication:Instance` (an `https` URI) to your cloud's Entra ID instance. It is used for the authority and the token exchange. v1.0 tokens are rejected there unless you set `Authentication:V1Issuer` (an `https` URI) to their issuer. In the public cloud (`login.microsoftonline.com`) the v1.0 issuer is derived from the tenant ID. The On-Behalf-Of token scopes are still the public-cloud resources (`https://analysis.windows.net/powerbi/api/.default`, `https://api.fabric.microsoft.com/.default`), so only token validation and the Entra ID authority are sovereign-aware; end-to-end sovereign-cloud use is not supported yet.

In deployments use a secret store, a certificate or a managed identity. All settings are listed in [QUICKSTART.md](QUICKSTART.md#http-mode-with-authentication).

Each calling user also needs Read and Build permission on the semantic models they query, and the tenant setting **Dataset Execute Queries REST API** must be enabled.

## Verify

```bash
# Health check (no authentication)
curl -i http://localhost:5000/health

# Without a token: expect 401 with a WWW-Authenticate header
curl -i -X POST http://localhost:5000/mcp

# Get a token (Azure CLI must be allowed to request the scope of fabric-mcp-server)
az account get-access-token --scope api://<server-client-id>/access_as_user
```

## Troubleshooting

| Symptom | Check |
|---------|-------|
| Server exits at startup | The messages on stderr name the missing or invalid setting |
| 401 on `/mcp` | Token audience (`Authentication:Audience` or the client ID), issuer tenant (`Authentication:TenantId`) and expiry |
| 403 on `/mcp` | The token's `scp` claim lacks `Authentication:Scope` |
| 401, and the server log shows `On-Behalf-Of exchange failed` | Admin consent and the client credential; the server log shows the error code |
| `list_workspaces` returns `Fabric API access was not granted for this user. ...` | An administrator must grant consent for the Fabric API delegated permission of `fabric-mcp-server` ([API permissions](#api-permissions)). Sign-in checks only the Power BI exchange, so other tools can work while this one fails |
| 503 with `Retry-After` | Entra ID is unreachable; retry |
