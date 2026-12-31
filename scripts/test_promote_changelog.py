"""Tests of promote_changelog.py, run by CI (Core tests job): python3 -m unittest discover -s scripts -p 'test_*.py'

Besides the promotion itself, they check that the section it writes is exactly what the workflows read back: the
awk program that release.yml (release notes, updater notes, verify) and ci.yml use is taken from the workflow files,
so a change on either side that breaks the other fails here.
"""

import re
import shutil
import subprocess
import unittest
from pathlib import Path
from unittest import mock

import promote_changelog
from promote_changelog import promote

ROOT = Path(__file__).resolve().parent.parent
WORKFLOWS = [ROOT / ".github" / "workflows" / "release.yml", ROOT / ".github" / "workflows" / "ci.yml"]
AWK_CALL = re.compile(r"""awk -v v="\$\w+" '([^']*)' CHANGELOG\.md""")

CHANGELOG = """# Changelog

## Unreleased

- **Palette** opens faster.
- Fixed a crash.

## 0.1.0

- First release.
"""


def awk_program() -> str:
    programs = {p for path in WORKFLOWS for p in AWK_CALL.findall(path.read_text(encoding="utf-8"))}
    assert len(programs) == 1, f"the workflows extract CHANGELOG.md sections in different ways: {programs}"
    return programs.pop()


def section(text: str, version: str) -> str:
    """The section of a version as the workflows read it (awk), or as close as Python gets without awk."""
    awk = shutil.which("awk")
    if awk:
        return subprocess.run(
            [awk, "-v", f"v={version}", awk_program()], input=text, capture_output=True, text=True, check=True
        ).stdout
    lines, found, out = text.splitlines(), False, []
    for line in lines:
        if line == f"## {version}":
            found = True
            continue
        if found and line.startswith("## "):
            break
        if found:
            out.append(line)
    return "".join(f"{line}\n" for line in out)


class PromoteTests(unittest.TestCase):
    def test_unreleased_notes_become_the_version_section(self):
        out = promote(CHANGELOG, "0.2.0", "v0.1.0")
        self.assertEqual(
            out,
            "# Changelog\n\n## Unreleased\n\n## 0.2.0\n\n- **Palette** opens faster.\n- Fixed a crash.\n\n"
            "## 0.1.0\n\n- First release.\n",
        )
        self.assertEqual(section(out, "0.2.0").strip(), "- **Palette** opens faster.\n- Fixed a crash.")
        # the new Unreleased is empty and the older version is untouched
        self.assertEqual(section(out, "Unreleased").strip(), "")
        self.assertEqual(section(out, "0.1.0"), section(CHANGELOG, "0.1.0"))

    def test_empty_unreleased_lists_the_commits(self):
        text = "# Changelog\n\n## Unreleased\n\n## 0.1.0\n\n- First release.\n"
        with mock.patch.object(promote_changelog, "commit_notes", return_value=["- Add unit conversions"]) as notes:
            out = promote(text, "0.2.0", "v0.1.0")
        notes.assert_called_once_with("v0.1.0")
        self.assertEqual(section(out, "0.2.0").strip(), "- Add unit conversions")

    def test_empty_unreleased_without_commits_still_has_notes(self):
        text = "# Changelog\n\n## Unreleased\n\n\n"
        with mock.patch.object(promote_changelog, "commit_notes", return_value=[]):
            out = promote(text, "0.2.0", None)
        self.assertEqual(section(out, "0.2.0").strip(), "- Small fixes and improvements.")
        self.assertTrue(out.startswith("# Changelog\n\n## Unreleased\n\n## 0.2.0\n"))

    def test_idempotent(self):
        once = promote(CHANGELOG, "0.2.0", "v0.1.0")
        with mock.patch.object(promote_changelog, "commit_notes", side_effect=AssertionError("not needed")):
            self.assertEqual(promote(once, "0.2.0", "v0.1.0"), once)

    def test_existing_version_is_left_alone(self):
        text = "# Changelog\n\n## Unreleased\n\n- Later.\n\n## 0.2.0\n\n- Done.\n"
        self.assertEqual(promote(text, "0.2.0", "v0.1.0"), text)

    def test_missing_unreleased_goes_before_the_first_version(self):
        text = "# Changelog\n\n## 0.1.0\n\n- First release.\n"
        with mock.patch.object(promote_changelog, "commit_notes", return_value=["- Fix the tray menu"]):
            out = promote(text, "0.2.0", "v0.1.0")
        self.assertEqual(
            out, "# Changelog\n\n## Unreleased\n\n## 0.2.0\n\n- Fix the tray menu\n\n## 0.1.0\n\n- First release.\n"
        )
        self.assertEqual(section(out, "0.2.0").strip(), "- Fix the tray menu")
        self.assertEqual(section(out, "0.1.0").strip(), "- First release.")

    def test_prerelease_version(self):
        out = promote(CHANGELOG, "0.2.0-beta.1", "v0.1.0")
        self.assertEqual(section(out, "0.2.0-beta.1").strip(), "- **Palette** opens faster.\n- Fixed a crash.")


class CommitNotesTests(unittest.TestCase):
    def test_only_user_facing_commits(self):
        log = "feat(palette): add unit conversions (#12)\nchore: bump deps\nfix!: keep the tray icon\nci: lint\n"
        done = subprocess.CompletedProcess([], 0, stdout=log, stderr="")
        with mock.patch.object(promote_changelog.subprocess, "run", return_value=done):
            self.assertEqual(
                promote_changelog.commit_notes("v0.1.0"), ["- Add unit conversions", "- Keep the tray icon"]
            )


if __name__ == "__main__":
    unittest.main()
