---
title: "Gap review and 2027 roadmap for Moedim.Mcp.Fabric"
topic: fabric-mcp-gap-review
date: 2026-12-28
status: adopted
recheck_by: 2027-06-30
shipped_in: []
goals: [fabric-mcp-2027-modernization]
supersedes: []
memory: [20261228T144703Z-9603b4cc]
---

# Gap review and 2027 roadmap for Moedim.Mcp.Fabric

## Question

The server was built in January 2026 (MCP C# SDK 0.5.0-preview.1, Power BI JSON
`executeQueries`) and has not changed functionally since. What changed in the MCP
SDK/spec and the Fabric/Power BI APIs during 2026, what is broken or missing, and where
does the project still add value next to Microsoft's own Fabric/Power BI MCP servers?

## Load-bearing conclusions

- MCP C# SDK is at **2.5.0** (verified on NuGet 2026-12-28); it targets net10.0 and requires
  Microsoft.Extensions.* 11.0.1, which still supports net10.0. Upgrade from 0.5.0-preview.1
  is mostly mechanical; `Stateless` is now the HTTP default.
- `get_semantic_model_metadata` is unusable for non-Push models. The fix is
  `EVALUATE INFO.VIEW.TABLES/COLUMNS/MEASURES/RELATIONSHIPS()` — supported on the new Arrow
  `executeDaxQueries` endpoint, **documented as unsupported** on the JSON `executeQueries`
  endpoint we use.
- Query limits: JSON endpoint 100k rows / 1M values / 15 MB; 120 req/min/user, **40/min on
  Pro/PPU**. Our server has no row cap — a real bug for LLM context.
- Throttling: 429 + `Retry-After` (seconds); honour it, bound retries, never retry 400.
- `DefaultAzureCredential` caches per instance; register one singleton `TokenCredential`.
  Our scoped service rebuilding the credential defeats the cache.
- Tool annotations (`ReadOnly`, `Idempotent`, `Destructive`, `OpenWorld`) and structured
  output (`UseStructuredContent`) are available in the SDK and fit a read-only data server.
- Niche: deterministic, read-only, `dnx`-installable DAX runner for Pro/PPU tenants and
  tenants where Microsoft's hosted MCP (Fabric IQ, Power BI Consumption MCP) is unavailable or
  disabled. Don't compete on authoring, OneLake or pipelines.

## Per-question findings

Confidence: **high** = documented by an official source · **medium** = several
independent sources agree · **low** = inferred or single community source.

### A1: C# SDK version and breaking changes

2.5.0 (18 Dec 2026). Relevant breaks: `Stateless` default true; Roots/Sampling/Logging
deprecated (MCP9005 — fails our `TreatWarningsAsErrors` build if used); Tasks moved to
`ModelContextProtocol.Extensions.Tasks`; structured non-object results emitted raw;
net8/9 targets dropped [3][5][9] — confidence: high for version (NuGet-verified), medium for
PR-level details (mirrors).

### A2: MCP spec revisions

2025-06-18 (structured output, elicitation), 2025-11-25 (icons, URL elicitation,
experimental tasks), 2026-07-28 (stateless: no initialize/sessions, `server/discover`,
`Mcp-Method`/`Mcp-Name` headers, Tasks as extension) [48][50] — confidence: high.

### A3: Registry and server.json

Schema `2025-12-11` in registry docs; Microsoft Learn still shows `2025-10-17`. NuGet entries
use `registryType: nuget`, `runtimeHint: dnx`, `environmentVariables` with
`isRequired`/`isSecret` [18][19][60] — confidence: medium.

### B4: Schema metadata for non-Push models

Primary: `INFO.VIEW.*` via `executeDaxQueries` (Read+Build; full expressions may need write
or admin — sources conflict). Opt-in: Fabric `getDefinition` (TMDL), needs read+write and
`SemanticModel.ReadWrite.All`. XMLA out of scope [1][2][22] — confidence: high for endpoint
support, low for exact permission behaviour.

### B5: Query endpoint limits

See load-bearing conclusions. Arrow endpoint returns **HTTP 200 with an error rowset** on
failure; supports `resultSetRowCountLimit`, `queryTimeout`, `schemaOnly`,
`effectiveUsername`, `roles`; needs `Apache.Arrow` + `Apache.Arrow.Compression` [1][20] —
confidence: high.

### B6: Fabric REST endpoints

`GET /v1/workspaces`, `GET /v1/workspaces/{id}/items?type=SemanticModel` need the Fabric
audience `https://api.fabric.microsoft.com/.default` and `Workspace.Read.All` [24][25] —
confidence: high.

### B7: Throttling

429 + `Retry-After`, one-minute windows, no remaining-quota header [26][68] — confidence: high.

### C8: Ecosystem

Microsoft ships Power BI Authoring MCP (R/W), Fabric IQ MCP (hosted, read-only,
recommended), Power BI Consumption MCP (hosted preview, legacy), Microsoft Fabric MCP Server
(`Microsoft.Fabric.Mcp`, local, MIT, R/W) [72][74][76] — confidence: high.

### C9: Security

Treat returned data as untrusted; cap rows, bytes and cell length; escape DAX identifiers
(`'`→`''`, `]`→`]]`); authenticate or remove `--http`; audit-log to stderr [80][72] —
confidence: medium-high.

### D10: Tests

xUnit v3 4.0.x defaults to MTP v2; migrate. FluentAssertions 8+ is commercially licensed;
AwesomeAssertions (Apache-2.0) is the drop-in replacement [31][32][33] — confidence: medium.

### D11: Resilience and tokens

`AddStandardResilienceHandler()` defaults (10 s attempt / 30 s total) are too short for DAX;
tune and exclude 400. Singleton credential [27][29][92] — confidence: high for token caching,
medium for resilience defaults.

## Decisions

- **Adopted (goal fabric-mcp-2027-modernization):** SDK 2.5.0; Arrow `executeDaxQueries` default with Json switch; INFO.VIEW metadata cascade; read-only annotations; structured output on 3 data tools; row/cell caps + FABRIC_DATA delimiters; DAX identifier escaping; singleton cached credential + per-audience auth handlers; standard resilience (Retry-After, no 400 retry); list_workspaces via Fabric Core; Origin guard; server.json 2025-12-11; xUnit v3/MTP + AwesomeAssertions.
- **Rejected:** write tools (refresh, getDefinition/TMDL) — read-only positioning; OAuth/bearer on HTTP and non-localhost binding; XMLA.

## Open questions

- INFO.VIEW.* behaviour for Viewer+Build vs write vs admin identities — blocks acceptance of the
  metadata rewrite; needs a live-tenant test.
- Does `executeDaxQueries` work on Pro/shared capacity in practice?
- Registry `registryBaseUrl` for NuGet and preview status — validate with `mcp-publisher`.
- Which MCP protocol revision do Claude Code / VS Code negotiate today?

## Sources

Numbering follows the full report at `_memory/work/research/fabric-mcp-gap-review/report.md`
(scratch); key first-party sources:

1. [Datasets - Execute Dax Queries](https://learn.microsoft.com/en-us/rest/api/power-bi/datasets/execute-dax-queries) — Microsoft Learn, accessed 2026-12-28
2. [Datasets - Execute Queries](https://learn.microsoft.com/en-us/rest/api/power-bi/datasets/execute-queries) — Microsoft Learn, accessed 2026-12-28
3. [csharp-sdk releases](https://github.com/modelcontextprotocol/csharp-sdk/releases) — GitHub, accessed 2026-12-28
22. [Get Semantic Model Definition](https://learn.microsoft.com/en-us/rest/api/fabric/semanticmodel/items/get-semantic-model-definition) — Microsoft Learn, accessed 2026-12-28
24. [Items - List Items](https://learn.microsoft.com/en-us/rest/api/fabric/core/items/list-items) — Microsoft Learn, accessed 2026-12-28
26. [Fabric REST API throttling](https://learn.microsoft.com/en-us/rest/api/fabric/articles/throttling) — Microsoft Learn, accessed 2026-12-28
29. [DefaultAzureCredential.GetToken](https://learn.microsoft.com/en-us/dotnet/api/azure.identity.defaultazurecredential.gettoken) — Microsoft Learn, accessed 2026-12-28
48. [MCP 2026-07-28 Key Changes](https://modelcontextprotocol.io/specification/2026-07-28/changelog) — modelcontextprotocol.io, accessed 2026-12-28
72. [Overview of the MCP Servers - Power BI](https://learn.microsoft.com/en-us/power-bi/developer/mcp/mcp-servers-overview) — Microsoft Learn, accessed 2026-12-28
80. [OWASP MCP Security Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/MCP_Security_Cheat_Sheet.html) — OWASP, accessed 2026-12-28
