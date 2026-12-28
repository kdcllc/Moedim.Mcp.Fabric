# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- OAuth 2.0 On-Behalf-Of authentication for the HTTP transport, with Entra ID JWT validation and protected resource metadata. Ported from [PR #1](https://github.com/kdcllc/Moedim.Mcp.Fabric/pull/1), with thanks to Miles Barnes.
- Container support: Dockerfile and Docker Compose.
- `Http` configuration section: `BindAddress`, `AllowedHosts`, `AllowedOrigins`, `PublicBaseUrl` and `TrustForwardedHeaders`.
- Azure Monitor / OpenTelemetry telemetry for the HTTP transport, enabled only when a connection string is configured.
- This changelog.

### Changed

- Releases are published only from merges to `master`; previews are published manually from `feat/*`, `feature/*` or `fix/*` branches.
- The package version is derived from commit message prefixes.
- All 11 tools return `CallToolResult`, and every tool failure is reported with `isError`.
- `list_semantic_models` reports `No datasets found` when there are none.

### Security

- The HTTP transport binds to loopback unless authentication is enabled, and enforces a Host header allowlist.
- With authentication enabled, a request without a valid token is rejected; the server's own credential is never used in its place.
- When Entra ID is unreachable during the On-Behalf-Of exchange, the request gets a 503 with `Retry-After`.
- Token cache keys include claims and tenant.
- Text returned by tools is sanitized and delimited as untrusted data (except `aggregate_data`, whose single value is sanitized but not delimited).
- Structured content from query, metadata, workspace and distinct-value tools is capped and sanitized like the text.
- Workspace and dataset IDs are URL-escaped in request paths.

### Fixed

- Arrow decoding of data after end-of-stream, trailing bytes and empty results.
- A token rejected by Fabric is evicted and the request retried once.
- The publish workflow ran twice for each merge, so the second release creation failed.
- Preview versions carried the literal label `useBranchName` instead of the branch name.

## [1.0.1] - 2026-12-28

See the [1.0.1 GitHub release](https://github.com/kdcllc/Moedim.Mcp.Fabric/releases/tag/1.0.1).

## [1.0.0] - 2026-01-04

See the [1.0.0 GitHub release](https://github.com/kdcllc/Moedim.Mcp.Fabric/releases/tag/1.0.0).
