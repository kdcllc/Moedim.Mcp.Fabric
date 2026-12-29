---
title: Releases
nav_order: 7
---

# Releases and Versioning

## Branching

- Pull requests target `master`. There is no `dev` branch.
- A change under `src/` needs a `CHANGELOG.md` entry unless the pull request is labelled `skip-changelog`.

## Releases

Releases are published only by a merge to `master`, with notes from the `[Unreleased]` section of `CHANGELOG.md`.

## Previews

Previews are published by running the publish workflow manually from a `feat/`, `feature/` or `fix/` branch. They get a prerelease version such as `X.Y.Z-<branch-name-without-prefix>.N`; an optional `version` input overrides it and must also be a prerelease.

## Versioning

Commit prefixes set the version increment:

| Prefix | Increment |
|--------|-----------|
| `BREAKING CHANGE:` | major |
| `CHANGE:` | minor |
| others | patch |

See the [Changelog](changelog.html) for what each release contains.
