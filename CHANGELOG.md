# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.1.0] - 2026-12-29

### Added

- OAuth 2.0 On-Behalf-Of authentication for the HTTP transport, with Entra ID JWT validation and protected resource metadata. Ported from [PR #1](https://github.com/kdcllc/Moedim.Mcp.Fabric/pull/1), with thanks to Miles Barnes.
- Container support: Dockerfile and Docker Compose.
- `Http` configuration section: `BindAddress`, `AllowedHosts`, `AllowedOrigins`, `PublicBaseUrl` and `TrustForwardedHeaders`.
- Azure Monitor / OpenTelemetry telemetry for the HTTP transport, enabled only when a connection string is configured.
- This changelog.
- `Http:KnownProxies` and `Http:KnownNetworks` to limit which proxies' forwarded headers are applied.
- `Authentication:V1Issuer` to accept v1.0 tokens outside the public cloud.
- GitHub Pages documentation site.
- `scripts/rotate-changelog.sh` and `scripts/gitversion.sh`.

### Changed

- Releases are published only from merges to `master`; previews are published manually from `feat/*`, `feature/*` or `fix/*` branches.
- The package version is derived from commit message prefixes.
- All 11 tools return `CallToolResult`, and every tool failure is reported with `isError`.
- `list_semantic_models` reports `No datasets found` when there are none.
- Docker Compose reads settings from `src/Moedim.Mcp.Fabric/.env`; shell exports do not override them, except `Http__AllowedHosts__0`.
- `Http:PublicBaseUrl` must be an origin only; a path, query, user info or fragment fails startup.
- A blank `Http:BindAddress` means `localhost`, and IP addresses must be in canonical form.
- `list_workspaces` says when an administrator must grant consent for the Fabric API permission.
- Every merge to `master` gets its own release run.

### Security

- The HTTP transport binds to loopback unless authentication is enabled, and enforces a Host header allowlist.
- With authentication enabled, a request without a valid token is rejected; the server's own credential is never used in its place.
- When Entra ID is unreachable during the On-Behalf-Of exchange, the request gets a 503 with `Retry-After`.
- Token cache keys include claims and tenant.
- Text returned by tools is sanitized and delimited as untrusted data (except `aggregate_data`, whose single value is sanitized but not delimited).
- Structured content from query, metadata, workspace and distinct-value tools is capped and sanitized like the text.
- Workspace and dataset IDs are URL-escaped in request paths.
- Empty, `.` and `..` IDs, and IDs containing `/ \ ? #`, are rejected before any request.
- Exception text from the data tools and query warnings are sanitized, and very large cells are truncated before sanitizing.
- Arrow response bodies and decompressed sizes are bounded.
- On-Behalf-Of invalidation flags and the token cache are bounded, expired tokens are dropped, and a Fabric claims challenge requests a new token with those claims.
- `Http:TrustForwardedHeaders` can be restricted to known proxies and networks, and a warning is logged when it is not.

### Fixed

- Arrow decoding of data after end-of-stream, trailing bytes and empty results.
- Malformed Arrow metadata is reported as a decode failure, or as a warning after a good first result.
- JSON query results with no rows keep their column names.
- Empty tool text falls back to the default message.
- A token rejected by Fabric is evicted and the request retried once.
- The publish workflow ran twice for each merge, so the second release creation failed.
- Preview versions carried the literal label `useBranchName` instead of the branch name.

## [1.0.1] - 2026-12-28

See the [1.0.1 GitHub release](https://github.com/kdcllc/Moedim.Mcp.Fabric/releases/tag/1.0.1).

## [1.0.0] - 2026-01-04

See the [1.0.0 GitHub release](https://github.com/kdcllc/Moedim.Mcp.Fabric/releases/tag/1.0.0).
