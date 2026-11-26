"""Create a consumer from the real template, remove the example and compile it."""
import pathlib
import shutil
import subprocess
import sys
import tempfile

SOURCE = pathlib.Path(__file__).resolve().parents[2]

def run(root, *args):
    print("+", " ".join(args), flush=True)
    subprocess.run(args, cwd=root, check=True)

with tempfile.TemporaryDirectory() as temp:
    root = pathlib.Path(temp) / "consumer"
    shutil.copytree(SOURCE, root, ignore=shutil.ignore_patterns(
        ".git", "bin", "obj", "__pycache__", ".vs", "artifacts", ".pytest_cache"))
    run(root, "git", "init", "-q", "-b", "main")
    run(root, "git", "config", "user.name", "Template Verification")
    run(root, "git", "config", "user.email", "template@example.invalid")
    run(root, "git", "add", "-A")
    run(root, "git", "commit", "-qm", "consumer source")
    run(root, sys.executable, "scripts/rename-template.py", "Folder", "--apply")
    run(root, sys.executable, "scripts/remove-template-example.py", "--apply")
    run(root, "dotnet", "restore", "Folders.sln")
    run(root, "dotnet", "build", "Folders.sln", "-c", "Release", "--no-restore")
    run(root, "dotnet", "run", "--project", "tests/Folders.RegressionTests/Folders.RegressionTests.csproj",
        "-c", "Release", "--no-build", "--", "--filter-not-trait", "Category=SqlServer")
    print("Generated consumer verified; no SQL integration used in this lifecycle check.")
