#!/usr/bin/env bash
# Fixture tests for scripts/rotate-changelog.sh.
set -euo pipefail

script="$(cd "$(dirname "$0")/.." && pwd)/rotate-changelog.sh"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
passed=0
failed=0

check() { # <name> <expected-file> <actual-file>
  if diff -u "$2" "$3"; then
    echo "PASS: $1"
    passed=$((passed + 1))
  else
    echo "FAIL: $1"
    failed=$((failed + 1))
  fi
}

rotate() { bash "$script" "$1" 1.2.0 2026-01-02 "$2" > /dev/null; }

cat > "$work/notes.md" <<'MD'

### Added

- Feature A.

### Fixed

- Bug B.

MD

cat > "$work/plain.md" <<'MD'
# Changelog

## [Unreleased]

### Added

- Feature A.

### Fixed

- Bug B.

## [1.1.0] - 2025-12-01

- Old entry.
MD

cat > "$work/plain.expected" <<'MD'
# Changelog

## [Unreleased]

## [1.2.0] - 2026-01-02

### Added

- Feature A.

### Fixed

- Bug B.

## [1.1.0] - 2025-12-01

- Old entry.
MD

cp "$work/plain.md" "$work/case.md"
rotate "$work/case.md" "$work/notes.md"
check "plain rotation" "$work/plain.expected" "$work/case.md"

rotate "$work/case.md" "$work/notes.md"
check "idempotent re-run" "$work/plain.expected" "$work/case.md"

cat > "$work/later.md" <<'MD'
# Changelog

## [Unreleased]

### Added

- Feature A.
- Feature C, added after the release.

### Fixed

- Bug B.

### Security

- Hardening D, added after the release.

## [1.1.0] - 2025-12-01

- Old entry.
MD

cat > "$work/later.expected" <<'MD'
# Changelog

## [Unreleased]

### Added

- Feature C, added after the release.

### Security

- Hardening D, added after the release.

## [1.2.0] - 2026-01-02

### Added

- Feature A.

### Fixed

- Bug B.

## [1.1.0] - 2025-12-01

- Old entry.
MD

rotate "$work/later.md" "$work/notes.md"
check "entries added after the release stay unreleased" "$work/later.expected" "$work/later.md"

# Entries an earlier rotation already filed must not be repeated.
cp "$work/plain.expected" "$work/repeat.md"
bash "$script" "$work/repeat.md" 1.3.0 2026-01-03 "$work/notes.md" > /dev/null
check "already released entries are not repeated" "$work/plain.expected" "$work/repeat.md"

# Prose that quotes the version heading is not a release section.
sed 's/^- Old entry\.$/- Old entry, see "## [1.2.0]"./' "$work/plain.md" > "$work/quoted.md"
sed 's/^- Old entry\.$/- Old entry, see "## [1.2.0]"./' "$work/plain.expected" > "$work/quoted.expected"
rotate "$work/quoted.md" "$work/notes.md"
check "a quoted heading in prose does not block rotation" "$work/quoted.expected" "$work/quoted.md"

printf '# Changelog\n\n## [1.1.0] - 2025-12-01\n\n- Old entry.\n' > "$work/missing.md"
cp "$work/missing.md" "$work/missing.expected"
if rotate "$work/missing.md" "$work/notes.md" 2> /dev/null; then
  echo "FAIL: missing [Unreleased] section must exit non-zero"
  failed=$((failed + 1))
else
  check "missing [Unreleased] section fails without changes" "$work/missing.expected" "$work/missing.md"
fi

echo "$passed passed, $failed failed"
[[ $failed -eq 0 ]]
