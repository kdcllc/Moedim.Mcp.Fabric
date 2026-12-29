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

Every merge gets its own release run. After the release, `scripts/rotate-changelog.sh` moves only the released entries into a section for that version; anything added to `[Unreleased]` since stays there. Its tests are `scripts/tests/rotate-changelog.test.sh`.

## Previews

Previews are published by running the publish workflow manually from a `feat/`, `feature/` or `fix/` branch. They get a prerelease version such as `X.Y.Z-<branch-name-without-prefix>.N`; an optional `version` input overrides it and must also be a prerelease.

## Versioning

Commit prefixes set the version increment:

| Prefix | Increment |
|--------|-----------|
| `BREAKING CHANGE:` | major |
| `CHANGE:` | minor |
| others | patch |

To print the local version, run `scripts/gitversion.sh` from the repository root. It runs GitVersion in Docker as the current user.

See the [Changelog](changelog.html) for what each release contains.

## Documentation site

The site at <https://kdcllc.github.io/Moedim.Mcp.Fabric/> is built and deployed by `.github/workflows/pages.yml` on pushes to `master` that touch the docs. To build it locally (output in `docs/_site/`), run from the repository root:

```bash
bash scripts/build-docs-site.sh
docker run --rm --user $(id -u):$(id -g) -v "$PWD":/github/workspace -w /github/workspace -e GITHUB_WORKSPACE=/github/workspace -e INPUT_SOURCE=docs -e INPUT_DESTINATION=docs/_site -e INPUT_FUTURE=false -e INPUT_BUILD_REVISION=local -e INPUT_VERBOSE=true -e INPUT_TOKEN= ghcr.io/actions/jekyll-build-pages:v1.0.13
```
