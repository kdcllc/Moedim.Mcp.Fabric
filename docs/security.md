---
title: Security
nav_order: 6
---

# Security

## Read-only

The server exposes only read-only tools, annotated read-only and idempotent. It has no write operations.

## Identity and On-Behalf-Of

In stdio mode, and in HTTP mode without authentication, the server calls Fabric with `DefaultAzureCredential`.

With `Authentication:Enabled=true`:

- `/mcp` requires a Microsoft Entra ID token from the configured tenant, with the configured audience and the `Authentication:Scope` scope. A missing or invalid token gets 401; a missing scope gets 403.
- The token is exchanged through the On-Behalf-Of flow, so Power BI and Fabric are called as the signed-in user.
- A failed exchange gets 401, or 503 with `Retry-After: 5` when Entra ID is unreachable. **The server never falls back to its own credential.**

## Network, Host and Origin

- The HTTP transport listens on localhost by default. A non-loopback `Http:BindAddress` requires authentication and `Http:AllowedHosts`; otherwise startup fails with exit code 1.
- The `Host` header must be a loopback name for a loopback bind, else one listed in `Http:AllowedHosts`. It is checked as received, before forwarded headers.
- A request whose `Origin` header is neither loopback nor listed in `Http:AllowedOrigins` is rejected with 403.
- `GET /health` is anonymous and is not host filtered.
- With `Http:TrustForwardedHeaders=true`, forwarded headers from any proxy are trusted. It is `false` by default.
- The container image runs as a non-root user with authentication enabled; terminate TLS at the ingress.

## Untrusted data delimiters

Text from query, distinct-value, metadata, workspace and dataset list tools, and from the dataset information tools, is sanitized and wrapped in `<<<FABRIC_DATA (untrusted)` ... `FABRIC_DATA>>>` markers so that model text is treated as data. Structured content from query, metadata, workspace and distinct-value tools is capped and sanitized like the text.

## Known limitations

- A workspace or dataset ID of `..` is not neutralized by URL escaping and resolves to My workspace, still with the caller's own token.
- The single value returned by `aggregate_data` is sanitized but not delimited.
