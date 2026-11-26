"""Black-box tests for generated template lifecycle, against the actual checked-out tree."""
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest

SOURCE = pathlib.Path(__file__).resolve().parents[2]

def run(root, *command, expected=0):
    proc = subprocess.run(command, cwd=root, text=True, capture_output=True)
    if proc.returncode != expected:
        raise AssertionError(f"{command}: expected {expected}, got {proc.returncode}\n{proc.stdout}\n{proc.stderr}")
    return proc

class TemplateLifecycleTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = pathlib.Path(temp.name) / "consumer"
        shutil.copytree(SOURCE, self.root, ignore=shutil.ignore_patterns(
            ".git", "bin", "obj", ".vs", "__pycache__", ".pytest_cache", "artifacts"))
        run(self.root, "git", "init", "-q", "-b", "main")
        run(self.root, "git", "config", "user.name", "Template Verification")
        run(self.root, "git", "config", "user.email", "template@example.invalid")
        run(self.root, "git", "add", "-A")
        run(self.root, "git", "commit", "-qm", "pristine fixture")

    def cmd(self, script, *args, expected=0):
        return run(self.root, sys.executable, "scripts/" + script, *args, expected=expected)

    def test_preview_is_read_only_and_rename_is_scoped(self):
        before = run(self.root, "git", "rev-parse", "HEAD").stdout.strip()
        self.cmd("rename-template.py", "Folder")
        self.cmd("remove-template-example.py")
        self.assertEqual(before, run(self.root, "git", "rev-parse", "HEAD").stdout.strip())
        self.assertFalse((self.root / "template-example-removed.json").exists())
        self.cmd("rename-template.py", "Folder", "--apply")
        self.assertTrue((self.root / "Folders.sln").exists())
        self.assertIn("using Folders", (self.root / "src/Folders.Hosting/Program.cs").read_text())
        self.assertIn("VSlices Service Template", (self.root / "README.md").read_text())
        self.cmd("rename-template.py", "Folder", "--apply")
        self.cmd("rename-template.py", "Other", "--apply", expected=1)

    def test_pristine_renamed_example_can_be_removed_without_deleting_authentication(self):
        self.cmd("rename-template.py", "Folder", "--apply")
        self.cmd("remove-template-example.py")
        self.assertTrue((self.root / "src/Folders.Spaces/Definitions/Item.cs").exists())
        self.cmd("remove-template-example.py", "--apply")
        self.assertFalse((self.root / "src/Folders.Spaces/Definitions/Item.cs").exists())
        host = (self.root / "src/Folders.Hosting/Program.cs").read_text()
        self.assertIn("AddServiuCookieAuthentication", host)
        self.assertIn("UseAuthentication()", host)
        self.assertIn("UseAuthorization()", host)
        self.assertIn('"/healthz"', host)
        self.assertNotIn('"/internal/authentication/context"', host)
        self.assertNotIn('"/internal/items"', host)
        self.assertNotIn("TemplateRuntimeFactory", host)
        features = (self.root / "tests/Folders.RegressionTests/FeatureModelingLawsTests.cs").read_text()
        self.assertIn("FeatureModelingLaws.InspectDefinitions", features)
        self.assertNotIn("CreateItem", features)
        self.assertNotIn("ReadAuthenticationContext", features)
        self.assertTrue((self.root / "scripts/remove-template-example.py").exists())
        self.cmd("remove-template-example.py", "--apply")

    def test_changes_to_demonstration_block_cleanup(self):
        path = self.root / "src/Templates.Spaces/Definitions/Item.cs"
        path.write_text(path.read_text() + "\n// consumer customization\n")
        run(self.root, "git", "add", "-A")
        run(self.root, "git", "commit", "-qm", "consumer edit")
        result = self.cmd("remove-template-example.py", "--apply", expected=2)
        self.assertIn("CONFLICT", result.stderr)
        self.assertTrue(path.exists())
        self.assertFalse((self.root / "template-example-removed.json").exists())

    def test_consumer_references_block_cleanup(self):
        new = self.root / "src/Templates.Hosting/ConsumerCode.cs"
        new.write_text("public class ConsumerCode { public Item Value { get; set; } }\n")
        run(self.root, "git", "add", "-A")
        run(self.root, "git", "commit", "-qm", "consumer dependency")
        result = self.cmd("remove-template-example.py", "--apply", expected=2)
        self.assertIn("ConsumerCode.cs", result.stderr)
        self.assertTrue((self.root / "src/Templates.Spaces/Definitions/Item.cs").exists())

if __name__ == "__main__":
    unittest.main()
