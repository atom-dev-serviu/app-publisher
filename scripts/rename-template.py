#!/usr/bin/env python3
"""Initialize project identities without rewriting unrelated prose or identifiers."""
import argparse
import datetime as dt
import json
import pathlib
import re
import subprocess
import sys

PARTS = ("Spaces", "Work", "Grounding", "Hosting", "RegressionTests")
MODULES = "|".join(PARTS)
SOURCE_PREFIX = "Templates"
MARKER = "template-initialization.json"


def git(*args, check=True):
    return subprocess.run(["git", *args], check=check, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, text=True)


def project_name(name):
    return name if name.endswith("s") else name + "s"


def rewrite_path(path, old_prefix, new_prefix):
    result = re.sub(r"^" + re.escape(old_prefix) + r"\.sln$", new_prefix + ".sln", path)
    result = re.sub(r"(?<=/)" + re.escape(old_prefix) + r"\.(?:" + MODULES + r")(?=/|\.csproj$)",
                    lambda m: new_prefix + m.group()[len(old_prefix):], result)
    return result


def rewrite_content(path, text, old_prefix, new_prefix):
    """Only named technical surfaces; prose and other C# identifiers stay unchanged."""
    if path.endswith(".cs"):
        text = re.sub(r"(?m)^(\s*(?:global\s+)?using\s+(?:static\s+)?|\s*namespace\s+)"
                      + re.escape(old_prefix) + r"(?=\.)",
                      lambda m: m.group(1) + new_prefix, text)
        if path.endswith("/DataAccess/ItemsDbContext.cs"):
            text = text.replace('HasDefaultSchema("' + old_prefix + '")',
                                'HasDefaultSchema("' + new_prefix + '")')
        return text
    if path.endswith(".csproj") or path.endswith(".sln"):
        return re.sub(r"\b" + re.escape(old_prefix) + r"\.(?:" + MODULES + r")\b",
                      lambda m: new_prefix + m.group()[len(old_prefix):], text)
    if path in ("Dockerfile", ".github/workflows/verify.yml",
                ".github/workflows/serviu-windows-release.yml",
                ".github/workflows/railway-staging-manual-deploy.yml"):
        text = re.sub(r"\b" + re.escape(old_prefix) + r"\.(?:" + MODULES + r")\b",
                      lambda m: new_prefix + m.group()[len(old_prefix):], text)
        if path.endswith("verify.yml") or path.endswith("serviu-windows-release.yml"):
            text = text.replace(old_prefix + ".sln", new_prefix + ".sln")
        return text
    return text


def main():
    parser = argparse.ArgumentParser(description="Preview/apply scoped project initialization.")
    parser.add_argument("name", help="Module name (singular, e.g. Folder); project prefix becomes Folders")
    parser.add_argument("--apply", action="store_true", help="Apply with a recovery branch and commit")
    args = parser.parse_args()
    if not re.fullmatch(r"[A-Za-z_][A-Za-z_0-9]*", args.name):
        parser.error("Expected an ASCII C# identifier")
    prefix = project_name(args.name)
    if prefix == SOURCE_PREFIX:
        parser.error("Provide a name other than Templates")

    root = pathlib.Path(git("rev-parse", "--show-toplevel").stdout.strip()).resolve()
    if pathlib.Path.cwd().resolve() != root:
        raise ValueError("Run from repository root")
    if git("status", "--porcelain", "--untracked-files=all").stdout.strip():
        raise ValueError("Commit/stash tracked and untracked changes first")

    paths = [pathlib.Path(p) for p in git("ls-files", "-z").stdout.split("\0") if p]
    if (root / MARKER).exists():
        current = json.loads((root / MARKER).read_text(encoding="utf-8"))
        if current.get("project_prefix") != prefix:
            raise ValueError("Already initialized as " + str(current.get("project_prefix")))
        print("Already initialized as", prefix, "; no changes.")
        return

    if not (root / (SOURCE_PREFIX + ".sln")).is_file():
        raise ValueError("Expected an original Templates.sln; refusing to rename an existing service")

    changes = []
    for path in paths:
        original = path.as_posix()
        if original.startswith("scripts/"):
            continue
        destination = rewrite_path(original, SOURCE_PREFIX, prefix)
        if (root / path).is_symlink():
            if destination != original:
                raise ValueError("Symlink rename needs manual review: " + original)
            continue
        raw = (root / path).read_bytes()
        if b"\0" in raw:
            if destination != original:
                raise ValueError("Binary rename needs manual review: " + original)
            continue
        try:
            text = raw.decode("utf-8")
        except UnicodeDecodeError:
            if destination != original:
                raise ValueError("Non-UTF8 rename needs manual review: " + original)
            continue
        updated = rewrite_content(original, text, SOURCE_PREFIX, prefix)
        if original != destination or updated != text:
            changes.append((original, destination, updated))

    changed_sources = {src for src, _, _ in changes}
    unchanged = {p.as_posix().casefold() for p in paths if p.as_posix() not in changed_sources}
    destinations = [dest.casefold() for _, dest, _ in changes]
    if len(set(destinations)) != len(destinations) or unchanged.intersection(destinations):
        raise ValueError("Destination collision detected")
    for src, dest, updated in changes:
        print(src + (" -> " + dest if dest != src else " (technical references only)"))
    print("PREVIEW:", len(changes), "files; documentation prose stays unchanged.")
    if not args.apply:
        return
    if git("symbolic-ref", "-q", "--short", "HEAD", check=False).returncode:
        raise ValueError("Apply requires a named branch, not detached HEAD")
    before = git("rev-parse", "HEAD").stdout.strip()
    backup = "backup/before-template-rename-" + dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + before[:8]
    git("branch", backup, before)
    try:
        for src, dest, updated in changes:
            if src != dest:
                (root / dest).parent.mkdir(parents=True, exist_ok=True)
                git("mv", "--", src, dest)
            (root / dest).write_text(updated, encoding="utf-8")
        (root / MARKER).write_text(json.dumps({
            "source_template": "atom-dev-serviu/template-service",
            "name": args.name, "project_prefix": prefix,
            "original_commit": before
        }, indent=2) + "\n", encoding="utf-8")
        git("add", "-A")
        git("commit", "-m", "chore: initialize service as " + prefix,
            "-m", "Recovery branch: " + backup)
    except Exception:
        git("reset", "--hard", before, check=False)
        raise
    print("Committed. Recovery branch:", backup)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as exc:
        print("ERROR:", exc, file=sys.stderr)
        sys.exit(1)
