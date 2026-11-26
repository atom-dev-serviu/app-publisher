#!/usr/bin/env python3
"""Safely retire the unchanged Item demonstration, preserving reusable infrastructure."""
import argparse
import datetime as dt
import hashlib
import importlib.util
import json
import pathlib
import re
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
SOURCE = "Templates"
MARKER = "template-example-removed.json"
INIT = "template-initialization.json"
BLOCKS = ("registrations", "endpoint-group", "endpoint-actions", "helpers")

def git(*args, check=True):
    return subprocess.run(["git", *args], check=check, capture_output=True, text=True)

def blob(text):
    data = text.encode("utf-8")
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()

def load_renamer():
    spec = importlib.util.spec_from_file_location("template_renamer", HERE / "rename-template.py")
    mod = importlib.util.module_from_spec(spec)
    before = sys.dont_write_bytecode
    try:
        sys.dont_write_bytecode = True
        spec.loader.exec_module(mod)
    finally:
        sys.dont_write_bytecode = before
    return mod

def rewrite_laws(action, prefix):
    if action == "replace-feature-laws":
        return f"""using System.Reflection;
using VSlices.Work.Laws;

namespace {prefix}.RegressionTests;

public sealed class FeatureModelingLawsTests
{{
    [Fact]
    public void Every_feature_satisfies_framework_modeling_laws()
    {{
        var violations = FeatureModelingLaws.InspectDefinitions(
            Assembly.Load("{prefix}.Work"), "{prefix}.Work.Features");
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }}
}}
"""
    if action == "replace-spaces-laws":
        return f"""using System.Reflection;
using VSlices.Spaces.Laws;

namespace {prefix}.RegressionTests;

public sealed class SpacesModelingLawsTests
{{
    [Fact]
    public void Every_space_definition_satisfies_framework_modeling_laws()
    {{
        var violations = SpaceModelingLaws.InspectDefinitions(
            Assembly.Load("{prefix}.Spaces"), "{prefix}.Spaces.Definitions");
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }}
}}
"""
    raise ValueError("Unknown Laws replacement")

def strip_hosting(content, prefix):
    for name in BLOCKS:
        start = "// BEGIN TEMPLATE EXAMPLE: " + name
        end = "// END TEMPLATE EXAMPLE: " + name
        if content.count(start) != 1 or content.count(end) != 1:
            raise ValueError("Missing or ambiguous hosting marker: " + name)
        a = content.index(start)
        b = content.index(end, a) + len(end)
        content = content[:a] + content[b:]
    for using in (
        f"using {prefix}.Grounding;\n",
        f"using {prefix}.Grounding.DataAccess;\n",
        f"using {prefix}.Spaces.Definitions;\n",
        f"using {prefix}.Work.Items.Features;\n",
        f"using {prefix}.Work.Items;\n",
    ):
        content = content.replace(using, "")
    return content

def main():
    parser = argparse.ArgumentParser(description="Preview or remove untouched Item demonstration.")
    parser.add_argument("--apply", action="store_true", help="Commit the reviewed removal.")
    args = parser.parse_args()
    root = pathlib.Path(git("rev-parse", "--show-toplevel").stdout.strip()).resolve()
    if pathlib.Path.cwd().resolve() != root:
        raise ValueError("Run from repository root.")
    if git("status", "--porcelain", "--untracked-files=all").stdout.strip():
        raise ValueError("Commit or stash all tracked/untracked modifications first.")
    if (root / MARKER).exists():
        print("Example already removed; nothing to do.")
        return 0
    prefix = SOURCE
    if (root / INIT).exists():
        prefix = json.loads((root / INIT).read_text(encoding="utf-8"))["project_prefix"]
    renamer = load_renamer()
    manifest = json.loads((HERE / "template-example-manifest.json").read_text(encoding="utf-8"))
    operations, conflicts, targets = [], [], set()
    for item in manifest["items"]:
        original = item["path"]
        target = renamer.rewrite_path(original, SOURCE, prefix)
        targets.add(target)
        path = root / target
        if not path.is_file() or path.is_symlink():
            conflicts.append(target + ": missing, non-file or symlink")
            continue
        try:
            actual = path.read_text(encoding="utf-8")
        except (UnicodeError, OSError):
            conflicts.append(target + ": unreadable text")
            continue
        canonical = renamer.rewrite_content(target, actual, prefix, SOURCE)
        if blob(canonical) != item["sha"]:
            conflicts.append(target + ": changed from pristine example")
            continue
        if item["action"] == "delete":
            replacement = None
        elif item["action"] == "strip-marked":
            replacement = strip_hosting(actual, prefix)
        else:
            replacement = rewrite_laws(item["action"], prefix)
        operations.append((target, item["action"], replacement))

    # No automatic removal if a consumer file still references example-owned types.
    references = re.compile(r"\b(?:Item|ItemId|ItemName|ItemAlgebra|ItemsDbContext|IItemsRepository|"
                            r"InMemoryItemsRepository|EfItemsRepository|CreateItem|ReadItem|UpdateItem|"
                            r"DeleteItem|TemplateRuntimeFactory|ItemBody|ItemRow)\b")
    for rel in filter(None, git("ls-files", "-z").stdout.split("\0")):
        if rel in targets or not rel.endswith(".cs"):
            continue
        path = root / rel
        if path.is_symlink():
            continue
        try:
            other = path.read_text(encoding="utf-8")
        except (OSError, UnicodeError):
            continue
        if references.search(other):
            conflicts.append(rel + ": code references example-owned type")
    for target, action, _ in operations:
        print(f"{action:22} {target}")
    if conflicts:
        for conflict in conflicts:
            print("CONFLICT", conflict, file=sys.stderr)
        print("No changes made.", file=sys.stderr)
        return 2
    print("PREVIEW:", len(operations), "controlled edits; Authentication remains installed.")
    if not args.apply:
        return 0
    if git("symbolic-ref", "-q", "--short", "HEAD", check=False).returncode:
        raise ValueError("Apply requires a named branch.")
    before = git("rev-parse", "HEAD").stdout.strip()
    backup = ("backup/before-example-removal-" +
              dt.datetime.now(dt.timezone.utc).strftime("%Y%m%dT%H%M%SZ") + "-" + before[:8])
    git("branch", backup, before)
    try:
        for target, action, replacement in operations:
            if action == "delete":
                git("rm", "--", target)
            else:
                (root / target).write_text(replacement, encoding="utf-8")
        (root / MARKER).write_text(json.dumps({
            "example": "Item", "project_prefix": prefix,
            "origin_commit": before, "backup_branch": backup
        }, indent=2) + "\n", encoding="utf-8")
        git("add", "-A")
        git("commit", "-m", "chore: remove pristine Item example while preserving authentication")
    except Exception:
        print("Removal interrupted. Recovery branch:", backup, file=sys.stderr)
        raise
    print("Completed; recovery branch:", backup)
    print("Review documentation for references to the removed example.")
    return 0

if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, ValueError, subprocess.CalledProcessError) as exc:
        print("ERROR:", exc, file=sys.stderr)
        sys.exit(1)
