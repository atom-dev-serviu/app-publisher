#!/usr/bin/env python3
"""Destructively replace all tracked files with a tagged template snapshot."""
import argparse
import datetime as dt
import pathlib
import re
import subprocess
import sys

TEMPLATE_URL = "https://github.com/atom-dev-serviu/template-service.git"

def git(*args, check=True):
    return subprocess.run(["git", *args], check=check, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)

def main():
    p = argparse.ArgumentParser(description="DANGER: replace the complete tracked tree from a template tag.")
    p.add_argument("version", help="Immutable SemVer tag, e.g. v0.1.0")
    p.add_argument("--apply", action="store_true", help="Actually replace tracked files and commit (default: preview)")
    a = p.parse_args()
    if not re.fullmatch(r"v[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?", a.version):
        p.error("Specify a SemVer tag, e.g. v0.1.0")
    root = pathlib.Path(git("rev-parse", "--show-toplevel").stdout.strip()).resolve()
    if pathlib.Path.cwd().resolve() != root:
        raise ValueError("Run this command from repository root.")
    if git("status", "--porcelain", "--untracked-files=all").stdout.strip():
        raise ValueError("Working tree must be clean, including untracked files.")
    if git("symbolic-ref", "-q", "--short", "HEAD", check=False).returncode:
        raise ValueError("Detached HEAD not supported.")
    origin = git("remote", "get-url", "origin", check=False)
    if origin.returncode == 0 and re.search(r"(?:^|[/:])atom-dev-serviu/template-service(?:\.git)?$", origin.stdout.strip(), re.I):
        raise ValueError("Refusing to replace the source template repository.")
    before = git("rev-parse", "HEAD").stdout.strip()
    # Explicit tag reference; does not change the repository's remote.
    git("fetch", "--no-tags", TEMPLATE_URL, "refs/tags/" + a.version)
    target = git("rev-parse", "--verify", "FETCH_HEAD^{commit}").stdout.strip()
    tree = git("rev-parse", "--verify", target + "^{tree}").stdout.strip()
    diff = git("diff", "--name-status", before, tree).stdout
    print(f"Source: {TEMPLATE_URL} | Tag: {a.version} | Source SHA: {target}")
    print(f"Current HEAD: {before}")
    # Never overwrite ignored/untracked files when materializing a tagged tree.
    source_paths = set(filter(None, git("ls-tree", "-r", "--name-only", "-z", tree).stdout.split("\\0")))
    local_only = set(filter(None, git("ls-files", "--others", "--ignored", "--exclude-standard", "-z").stdout.split("\\0")))
    collisions = source_paths & local_only
    if collisions:
        raise ValueError("Tagged tree would overwrite ignored/local files: " + ", ".join(sorted(collisions)[:20]))
    print("REPLACEMENTS / DELETIONS OF TRACKED FILES:")
    print(diff or "(identical trees)")
    if not a.apply:
        print("PREVIEW ONLY: add --apply to perform destructive replacement and commit.")
        return
    if not diff:
        print("Already matches tag: no commit created.")
        return
    backup = "backup/before-template-switch-" + dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + before[:8]
    git("branch", backup, before)
    print("Recovery branch:", backup)
    try:
        # Replaces index/worktree from tag tree. Git metadata and ignored files are not deleted.
        git("read-tree", "--reset", "-u", tree)
        git("commit", "-m", f"chore: replace repository with template {a.version}",
            "-m", f"Template: {TEMPLATE_URL}\nTemplate commit: {target}\nPrevious state: {backup}")
    except Exception:
        git("reset", "--hard", before, check=False)
        raise
    print("Snapshot committed. Previous HEAD preserved at:", backup)
    print("This script may no longer exist if absent from the selected tag.")

if __name__ == "__main__":
    try:
        main()
    except (ValueError, subprocess.CalledProcessError) as exc:
        print("ERROR:", exc, file=sys.stderr)
        if isinstance(exc, subprocess.CalledProcessError) and exc.stderr:
            print(exc.stderr, file=sys.stderr)
        sys.exit(1)
