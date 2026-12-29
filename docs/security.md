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
- `https://sts.windows.net/{tenant}/` is accepted only for the public cloud; elsewhere v1.0 tokens are accepted only when `Authentication:V1Issuer` is set.
- A failed exchange gets 401, or 503 with `Retry-After: 5` when Entra ID is unreachable. **The server never falls back to its own credential.**

## Credentials and token caching

- Cached tokens are dropped once expired, and the cache holds at most 1024 keys.
- On-Behalf-Of invalidation flags expire after 10 minutes (at most 10,000 are kept).
- When a 401 carries a claims challenge, the token is requested again with the decoded claims.

## Network, Host and Origin

- The HTTP transport listens on localhost by default. A non-loopback `Http:BindAddress` requires authentication and `Http:AllowedHosts`; otherwise startup fails with exit code 1.
- A blank `Http:BindAddress` means `localhost`; IP addresses must be in canonical form. A non-loopback `Kestrel:Endpoints` URL also requires authentication and `Http:AllowedHosts`, and turns that allowlist on.
- `Http:PublicBaseUrl` must be an origin only (no path, query, user info or fragment).
- The `Host` header must be a loopback name for a loopback bind, else one listed in `Http:AllowedHosts`. It is checked as received, before forwarded headers.
- A request whose `Origin` header is neither loopback nor listed in `Http:AllowedOrigins` is rejected with 403.
- `GET /health` is anonymous and is not host filtered.
- `Http:TrustForwardedHeaders` is `false` by default. When `true`, forwarded headers are applied only from `Http:KnownProxies` (IP addresses) and `Http:KnownNetworks` (CIDR). With both empty, any source is trusted and a warning is logged at startup. On an exposed server, a forwarded Host must be listed in `Http:AllowedHosts`.
- The container image runs as a non-root user with authentication enabled; terminate TLS at the ingress.

## Input validation

A workspace or dataset ID that is empty, `.`, `..` or contains `/ \ ? #` is rejected (`Invalid workspace id` / `Invalid dataset id`) before any request.

## Untrusted data delimiters

Text from query, distinct-value, metadata, workspace and dataset list tools, and from the dataset information tools, is sanitized and wrapped in `<<<FABRIC_DATA (untrusted)` ... `FABRIC_DATA>>>` markers so that model text is treated as data. Structured content from query, metadata, workspace and distinct-value tools is capped and sanitized like the text.

Exception text from the data tools and query warnings are sanitized too, very large cells are truncated before sanitizing, and Arrow response bodies and decompressed sizes are bounded.

## Known limitations

- A plain 401 (no claims challenge) may resend the same token when the underlying credential has its own cache.
- The single value returned by `aggregate_data` is sanitized but not delimited.
