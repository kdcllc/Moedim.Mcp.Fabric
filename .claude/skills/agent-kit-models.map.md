# Model Map — Moedim.Mcp.Fabric (Claude Code)

Model IDs are **configuration, not constants**. This file is the single place they are
defined; re-run `/agent-kit` (or edit here and re-emit) when providers rotate model names.

Verified 2026-12-28 against the Claude Code model-configuration docs (https://code.claude.com/docs/en/model-config): `opus` → Opus 5.6, `sonnet` → Sonnet 5.6, `haiku` → Haiku 5.5 on the Anthropic API; pinned as full IDs `claude-opus-5-6`, `claude-sonnet-5-6`, `claude-haiku-5-5`. Opus 5.6 / Sonnet 5.6 require Claude Code v2.1.354+; installed `claude --version` is 2.1.358 (Haiku 5.5 has no stated floor).

## Tier assignments

| Tier | Roles | Rationale |
|------|-------|-----------|
| `frontier` | orchestrator (main session), `evaluator`, `qa-evaluator`, `diagnostician` | Delegation and evaluation have a capability floor — don't cheap out on the roles that decide and verify; continuation-ladder diagnosis needs frontier-tier reasoning |
| `light` | `implementer`, `test-writer`, `evidence-collector` | Checklist-driven execution retains most quality at a fraction of the cost when the plan and the verification are strong |
| `fast` | `terminal` | Single-command execution and result extraction need no deep reasoning — the cheapest, quickest tier fits |

## Resolved models

| Tier | Claude Code |
|------|-------------|
| `frontier` | claude-opus-5-6 |
| `light` | claude-sonnet-5-6 |
| `fast` | claude-haiku-5-5 |

An install that omits `fast` runs `terminal` on the light model (the `fast` row then
repeats the light ID).

Reasoning-effort pins: evaluators (`evaluator`, `qa-evaluator`) `high`, `diagnostician` `xhigh`, `implementer`/`test-writer`/`evidence-collector` `medium`, `terminal` `low` — Claude Code `effort:` frontmatter. Never quote the YAML `model:` value — a quoted or unresolvable value silently falls back to the parent model.

## Dispatch budgets

| Tier | scaffold | budget_tokens | context_cap (bytes) |
|------|----------|---------------|---------------------|
| `frontier` | full | 40000 | 6000 |
| `light` | full | 20000 | 15000 |
| `fast` | full | 4000 | 2000 |

The numbers are provisional defaults derived from logged spawns (method in the agent-kit `reference/freehand.md`). `log-spawn.sh` only warns when a spawn exceeds them; it never blocks. `scaffold` comes from the optional answers key `scaffold: {frontier, light, fast}` (`thin|full`; default full/full/full).

## Fallback chains

| Tier | Claude Code |
|------|-------------|
| `frontier` | claude-opus-5-6 → claude-opus-5-5 → (omit pin — harness default) |
| `light` | claude-sonnet-5-6 → claude-sonnet-5-5 → (omit pin — harness default) |
| `fast` | claude-haiku-5-5 → claude-sonnet-5-6 → (omit pin — harness default) |

Rules (adapted from bradygaster/squad's model selector):

- **Never fall back UP a tier** — a light role must never silently land on a frontier
  model, and a frontier role never degrades below the standard rung of its chain.
  One carve-out: fast → light is allowed, because light is `terminal`'s baseline tier
  (installs without `fast` run it there).
- Fallbacks are silent to the user but **logged in the orchestration log**.
- Max 3 fallback attempts, then omit the model pin and take the harness default.
- Apply at most **one** complexity adjustment per spawn — no cascading bumps.
- **Cost ceiling policy**: an EXPLICIT human model choice above a plan/admin ceiling →
  warn loudly and honor it; an implicit (auto-selected) choice → downgrade to the
  ceiling; no compliant model at all → fail loud — never silently substitute.
- **Prompts are executable — narrowly**: only tasks that edit `templates/agents/*`
  or `templates/skills/*-criteria/*` (the files that shape every later spawn's
  behavior) use the frontier tier; skills, emitters, drivers, docs, and tests stay
  on the light tier.
- **Every spawn names its model.** The orchestrator passes the tier's resolved ID
  explicitly on every spawn and records `requested` vs the agent's self-reported
  model in the orchestration log; `inherit` is legitimate only for a tier the
  install deliberately left unpinned.

### Loop fallback chain

| Chain (first available wins) | Resolves |
|-------------------------------|----------|
| claude-sonnet-5-6 → claude-opus-5-6 → (omit pin — harness default) | `claude-sonnet-5-6,claude-opus-5-6` |

The loop runs on Claude Code (primary). The light tier is preferred; the frontier entry is the breaker's escalation step. A trip past the last entry clears the model pin and the harness default applies.

## Fix-cycle rotation (after evaluator rejections)

A model blind to its own class of mistake rarely fixes it on retry. Rotate:

| Fix cycle | Implementer model |
|-----------|-------------------|
| 1 | `claude-sonnet-5-6` (normal) |
| 2 | `claude-opus-5-6` — same-family rotation (reduced diversity) |
| 3 | `claude-opus-5-6` |

**Same-family rotation.** When no different-family model at comparable tier is reachable
on a harness, fix cycle 2 may pin a different same-family model (see the table above) and
label the row `same-family rotation (reduced diversity)`. A second harness such as Copilot
or Codex provides cross-family models when targeted. Repeated same-shaped failures across
fix cycle 2 and continuation-ladder rung 4 should escalate to a human sooner.

### After cycle 3 — continuation ladder pins

When fix cycles are exhausted (cycle 3, or earlier on early ladder entry), the continuation ladder (see ORCHESTRATION.md) applies:

| Ladder step | Model pin |
|-------------|-----------|
| Diagnosis-driven implementation attempt (rung 4) | `claude-opus-5-6` |
| Evaluator arbitration mode (rung 5) | `claude-opus-5-6` — same-family arbiter (reduced independence) |

Claude Code runs Anthropic models only, so `frontier_alt_family` equals `frontier` with `arbiter_same_family: true`.

**Same-family arbiter.** When no different-family frontier model is reachable on a
harness, `frontier_alt_family` may equal `frontier` with `arbiter_same_family: true`
in the answers file (emit otherwise warns); the rung-5 row is then labelled
"same-family arbiter (reduced independence)" and the arbiter's verdict header says
`same-family arbiter`. Reusing the fix-cycle-2 alternate (`alt_family`) for
arbitration stays forbidden — when `frontier_alt_family` equals `alt_family` (and
differs from `frontier`), emit warns even with the flag.

## Harness caveats that shape tiering

- **Claude Code env overrides**: `CLAUDE_CODE_SUBAGENT_MODEL` and `CLAUDE_CODE_EFFORT_LEVEL` override frontmatter; org `availableModels` allowlists can cause pins to be ignored.
- **Claude Code is single-provider**: Anthropic models only, so fix-cycle rotation and arbitration are same-family in this install. Repeated same-shaped failures should escalate to a human sooner.
