#!/usr/bin/env bash
# Moves released entries from "## [Unreleased]" into a "## [<version>] - <date>" section.
#
# Usage: rotate-changelog.sh <changelog> <version> <date> <released-notes-file>
#
# Only lines listed in <released-notes-file> (matched under the same "###" heading) are moved;
# anything added to [Unreleased] after the release stays there. Running it again, or with
# nothing left to move, changes nothing.
set -euo pipefail

if [[ $# -ne 4 ]]; then
  echo "usage: $0 <changelog> <version> <date> <released-notes-file>" >&2
  exit 2
fi

changelog=$1
version=$2
date=$3
notes=$4

for file in "$changelog" "$notes"; do
  if [[ ! -f "$file" ]]; then
    echo "error: $file not found" >&2
    exit 2
  fi
done

if ! grep -q $'^## \\[Unreleased\\]\r\\{0,1\\}$' "$changelog"; then
  echo "error: $changelog has no ## [Unreleased] section" >&2
  exit 1
fi

# Only a heading counts, not prose that quotes one.
version_regex=$(printf '%s' "$version" | sed 's/[][\.*^$+?(){}|]/\\&/g')
if grep -qE -- "^## \[$version_regex\]" "$changelog"; then
  echo "$changelog already has a $version section; nothing to do."
  exit 0
fi

tmp=$(mktemp)
trap 'rm -f "$tmp"' EXIT

status=0
awk -v version="$version" -v date="$date" '
  function clean(line) { sub(/[ \t\r]+$/, "", line); return line }

  # Prints a list of lines without leading, trailing or repeated blank lines.
  function emit(text,    n, i, lines, blank, seen) {
    n = split(text, lines, "\n")
    for (i = 1; i < n; i++) {
      if (clean(lines[i]) == "") { blank = seen; continue }
      if (blank) print ""
      print lines[i]
      blank = 0
      seen = 1
    }
  }

  # Released notes: count each entry under its "###" heading.
  FILENAME == ARGV[1] {
    line = clean($0)
    if (line ~ /^### /) notesHeading = line
    else if (line != "") released[notesHeading SUBSEP line]++
    next
  }

  state == 0 {
    head = head $0 "\n"
    if (clean($0) == "## [Unreleased]") state = 1
    next
  }

  # The section ends at the next release heading or at the link reference list.
  state == 1 && (/^## / || /^\[[^]]+\]: /) { state = 2 }

  state == 1 {
    line = clean($0)
    if (line ~ /^### /) {
      title[++blocks] = $0
      heading = line
      next
    }
    key = heading SUBSEP line
    if (line != "" && released[key] > 0) {
      released[key]--
      moved[blocks] = moved[blocks] $0 "\n"
      total++
    } else {
      kept[blocks] = kept[blocks] $0 "\n"
      if (line != "") remaining[blocks]++
    }
    next
  }

  { tail = tail $0 "\n" }

  END {
    if (!total) exit 3

    printf "%s", head
    for (i = 0; i <= blocks; i++) {
      # Drop a heading only when the move emptied it.
      if (i > 0 && !remaining[i] && moved[i] != "") continue
      if (i == 0 && !remaining[i]) continue
      print ""
      if (i > 0) { print title[i]; if (remaining[i]) print "" }
      emit(kept[i])
    }

    print ""
    print "## [" version "] - " date
    for (i = 0; i <= blocks; i++) {
      if (moved[i] == "") continue
      print ""
      if (i > 0) { print title[i]; print "" }
      emit(moved[i])
    }

    if (tail != "") { print ""; printf "%s", tail }
  }
' "$notes" "$changelog" > "$tmp" || status=$?

case $status in
  0) cat "$tmp" > "$changelog" ;;
  3) echo "No released entries left under [Unreleased]; nothing to do." ;;
  *) exit "$status" ;;
esac
