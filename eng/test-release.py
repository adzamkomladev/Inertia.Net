"""Offline regression checks for the release gates. Run with python3 eng/test-release.py."""
import io
import os
import runpy
import subprocess
import tempfile
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

root = Path(__file__).resolve().parent
verify = runpy.run_path(root / "verify-packages.py")


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.work = Path(work.name)

    def test_signed_copy_must_match_every_entry(self):
        source, copy = self.work / "input.nupkg", self.work / "copy.nupkg"
        with ZipFile(source, "w") as archive:
            archive.writestr("lib/example", b"tested")
        original = verify["entries"](source, False)
        with ZipFile(copy, "w") as archive:
            archive.writestr(".signature.p7s", b"signature")
            archive.writestr("lib/example", b"tested")
        verify["compare"](original, copy)
        for entries in [[], [("lib/example", "changed")], [("lib/example", "tested"), ("extra", "")]]:
            with ZipFile(copy, "w") as archive:
                archive.writestr(".signature.p7s", b"signature")
                for name, value in entries:
                    archive.writestr(name, value)
            with self.assertRaises(ValueError):
                verify["compare"](original, copy)
        with ZipFile(copy, "a") as archive, self.assertWarns(UserWarning):
            archive.writestr("lib/example", "duplicate")
        with self.assertRaisesRegex(ValueError, "duplicate"):
            verify["compare"](original, copy)

    def test_identity_and_set(self):
        for name in verify["IDS"]:
            with ZipFile(self.work / f"{name}.1.0.0.nupkg", "w") as archive:
                archive.writestr(name + ".nuspec",
                    f"<package><metadata><id>{name}</id><version>1.0.0</version></metadata></package>")
        self.assertEqual(len(list(verify["packages"](self.work, "1.0.0"))), 15)
        extra = self.work / "extra.nupkg"
        extra.touch()
        with self.assertRaises(ValueError):
            list(verify["packages"](self.work, "1.0.0"))
        extra.unlink()
        with ZipFile(self.work / "Inertia.Net.1.0.0.nupkg", "w") as archive:
            archive.writestr("Inertia.Net.nuspec", "<package><metadata><id>other</id></metadata></package>")
        with self.assertRaisesRegex(ValueError, "incorrect id"):
            list(verify["packages"](self.work, "1.0.0"))

    def test_indexing_delay(self):
        responses = [urllib.error.HTTPError("url", 404, "pending", {}, None), io.BytesIO(b"ready")]
        with patch("urllib.request.urlopen", side_effect=responses), patch("time.sleep"):
            verify["fetch"]("url", self.work / "package", float("inf"))
        self.assertEqual((self.work / "package").read_bytes(), b"ready")

    def test_audit_failure_blocks_build_and_preserves_lock(self):
        for name, script in {
            "dotnet": 'mkdir -p "$4"',
            "sleep": "exit 0",
            "npm": '''case "$1" in
                --version) echo test ;;
                install) echo '{}' > package-lock.json ;;
                audit) echo audit >> attempts; echo "$RESULT"; exit 1 ;;
            esac''',
        }.items():
            path = self.work / name
            path.write_text("#!/bin/bash\n" + script)
            path.chmod(0o755)
        for result, attempts in [('{"metadata":{"vulnerabilities":{"high":1,"critical":0}}}', 1), ('{"error":"offline"}', 3)]:
            env = dict(os.environ, PATH=f"{self.work}:{os.environ['PATH']}", RESULT=result)
            run = subprocess.run(["bash", root / "audit-starters.sh", self.work / "logs"],
                                 cwd=self.work, env=env, capture_output=True)
            self.assertNotEqual(run.returncode, 0)
            self.assertTrue((self.work / "logs/FieldNotes.lock.json").exists(), run.stderr)
            log = self.work / "FieldNotes/attempts"
            self.assertEqual(len(log.read_text().splitlines()), attempts)
            log.unlink()


if __name__ == "__main__":
    unittest.main()
