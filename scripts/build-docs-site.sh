#!/usr/bin/env bash
# Copies the repository Markdown into docs/ for the GitHub Pages site (single source of truth).
# The generated files are listed in docs/.gitignore and must not be committed.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."

python3 - <<'PY'
import posixpath
import re

REPO = "kdcllc/Moedim.Mcp.Fabric"
BLOB = f"https://github.com/{REPO}/blob/master/"
RAW = f"https://raw.githubusercontent.com/{REPO}/master/"
IMAGES = (".png", ".jpg", ".jpeg", ".gif", ".svg", ".webp")

# source path -> (site page name, title, nav_order)
PAGES = {
    "README.md": ("overview", "Overview", 2),
    "src/Moedim.Mcp.Fabric/QUICKSTART.md": ("quickstart", "Quickstart", 3),
    "src/Moedim.Mcp.Fabric/AppRegistrationSetup.md": ("app-registration", "App Registration", 4),
    "CHANGELOG.md": ("changelog", "Changelog", 8),
}

# Inline link or image targets, HTML href/src attributes and reference definitions.
LINK = re.compile(
    r'(?P<pre>\]\(\s*<?|\b(?:href|src)=["\']|^ {0,3}\[[^\]^]+\]:\s*<?)'
    r'(?P<url>[^)\s"\'>]+)'
)
FENCE = re.compile(r"^\s*(`{3,}|~{3,})")


def rewrite(url, source):
    # Absolute URLs (any scheme or protocol-relative) and same-page anchors stay as they are.
    if re.match(r"[a-zA-Z][a-zA-Z0-9+.-]*:|//|#", url):
        return url
    path, hash_, fragment = url.partition("#")
    if path.startswith("/"):
        target = posixpath.normpath(path.lstrip("/"))
    else:
        target = posixpath.normpath(posixpath.join(posixpath.dirname(source), path))
    suffix = hash_ + fragment
    if target in PAGES:
        return f"{PAGES[target][0]}.html{suffix}"
    base = RAW if target.lower().endswith(IMAGES) else BLOB
    return f"{base}{target}{suffix}"


for source, (name, title, order) in PAGES.items():
    with open(source, encoding="utf-8") as handle:
        lines = handle.read().splitlines()

    fence = None
    body = []
    for line in lines:
        marker = FENCE.match(line)
        if marker:
            if fence is None:
                fence = marker.group(1)
            elif marker.group(1).startswith(fence):
                fence = None
        elif fence is None:
            line = LINK.sub(lambda m: m["pre"] + rewrite(m["url"], source), line)
        body.append(line)

    # The raw tag stops Liquid from interpreting braces in the source documents.
    with open(f"docs/{name}.md", "w", encoding="utf-8") as handle:
        handle.write(f"---\ntitle: {title}\nnav_order: {order}\n---\n\n{{% raw %}}\n")
        handle.write("\n".join(body))
        handle.write("\n{% endraw %}\n")
    print(f"{source} -> docs/{name}.md")
PY
