#!/usr/bin/env bash
# Runs GitVersion in Docker as the current user, so no root-owned files are left behind.
#
# Usage: scripts/gitversion.sh [gitversion arguments]   (default: /showvariable SemVer)
set -euo pipefail

args=("$@")
if [[ ${#args[@]} -eq 0 ]]; then
  args=(/showvariable SemVer)
fi

docker run --rm --user "$(id -u):$(id -g)" -v "$PWD":/repo \
  gittools/gitversion:6.5.1-alpine.3.22-10.0 /repo "${args[@]}"
