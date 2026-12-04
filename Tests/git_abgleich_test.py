"""Prüft deploy/git-abgleich.sh mit echtem git in einer Sandbox (ein lokales „GitHub“ als Bare-Repository).

Das echte Projekt und GitHub werden nie angefasst.
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
SKRIPT = ROOT / "deploy" / "git-abgleich.sh"


def git(ordner, *args, check=True):
    return subprocess.run(["git", "-C", str(ordner), *args], check=check, capture_output=True, text=True).stdout.strip()


class GitAbgleich(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="git-abgleich-"))
        self.env = {**os.environ, "GIT_CONFIG_GLOBAL": str(self.tmp / "gitconfig"), "GIT_CONFIG_NOSYSTEM": "1",
                    "BLUEPRINTHUB_GIT_REMOTE": "github"}
        (self.tmp / "gitconfig").write_text("[user]\n\tname = Test\n\temail = test@example.invalid\n[init]\n\tdefaultBranch = main\n")
        os.environ.update({k: self.env[k] for k in ("GIT_CONFIG_GLOBAL", "GIT_CONFIG_NOSYSTEM")})
        self.remote = self.tmp / "github.git"
        self.projekt = self.tmp / "Karteikarten App"
        self.wt = self.tmp / "bh-entwicklung"
        subprocess.run(["git", "init", "-q", "--bare", str(self.remote)], check=True)
        subprocess.run(["git", "init", "-q", "-b", "main", str(self.projekt)], check=True)
        (self.projekt / "deploy").mkdir()
        shutil.copy2(SKRIPT, self.projekt / "deploy" / "git-abgleich.sh")
        self.commit(self.projekt, "a.txt", "1")
        git(self.projekt, "remote", "add", "github", str(self.remote))
        git(self.projekt, "branch", "entwicklung")
        git(self.projekt, "worktree", "add", "-q", str(self.wt), "entwicklung")

    def tearDown(self):
        shutil.rmtree(self.tmp)

    def commit(self, ordner, datei, inhalt):
        (ordner / datei).write_text(inhalt)
        git(ordner, "add", datei)
        git(ordner, "commit", "-q", "-m", f"{datei}={inhalt}")

    def abgleich(self):
        return subprocess.run(["bash", str(self.projekt / "deploy" / "git-abgleich.sh")], capture_output=True, text=True, env=self.env)

    def test_entwicklung_wird_vorgespult_und_beides_hochgeladen(self):
        self.commit(self.projekt, "b.txt", "2")          # Änderung direkt auf main
        r = self.abgleich()
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertEqual(git(self.wt, "rev-parse", "HEAD"), git(self.projekt, "rev-parse", "main"))
        self.assertTrue((self.wt / "b.txt").exists(), "Datei muss im Entwicklungsordner ankommen")
        self.assertEqual(git(self.remote, "rev-parse", "main"), git(self.projekt, "rev-parse", "main"))
        self.assertEqual(git(self.remote, "rev-parse", "entwicklung"), git(self.projekt, "rev-parse", "main"))

    def test_ungespeicherte_aenderungen_bleiben_erhalten(self):
        self.commit(self.projekt, "b.txt", "2")
        (self.wt / "a.txt").write_text("in Arbeit")
        r = self.abgleich()
        self.assertEqual(r.returncode, 1)
        self.assertIn("ungespeicherte Änderungen", r.stderr)
        self.assertEqual((self.wt / "a.txt").read_text(), "in Arbeit")
        self.assertFalse((self.wt / "b.txt").exists())
        self.assertEqual(git(self.remote, "rev-parse", "main"), git(self.projekt, "rev-parse", "main"), "main trotzdem hochladen")

    def test_entwicklung_voraus_wird_nicht_zurueckgesetzt(self):
        self.commit(self.wt, "neu.txt", "x")
        vorher = git(self.wt, "rev-parse", "HEAD")
        r = self.abgleich()
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("weiter als main", r.stdout)
        self.assertEqual(git(self.wt, "rev-parse", "HEAD"), vorher)
        self.assertEqual(git(self.remote, "rev-parse", "entwicklung"), vorher)

    def test_auseinandergelaufen_wird_gemeldet(self):
        self.commit(self.wt, "neu.txt", "x")
        self.commit(self.projekt, "b.txt", "2")
        vorher = git(self.wt, "rev-parse", "HEAD")
        r = self.abgleich()
        self.assertEqual(r.returncode, 1)
        self.assertIn("auseinandergelaufen", r.stderr)
        self.assertEqual(git(self.wt, "rev-parse", "HEAD"), vorher)

    def test_github_nie_erzwungen(self):
        # Auf „GitHub“ liegt ein fremder neuerer Stand → kein --force, Meldung statt Überschreiben
        self.abgleich()
        fremd = self.tmp / "fremd"
        subprocess.run(["git", "clone", "-q", "-b", "main", str(self.remote), str(fremd)], check=True)
        self.commit(fremd, "fremd.txt", "f")
        git(fremd, "push", "-q", "origin", "main")
        fremd_stand = git(self.remote, "rev-parse", "main")
        self.commit(self.projekt, "b.txt", "2")
        r = self.abgleich()
        self.assertEqual(r.returncode, 1)
        self.assertIn("GitHub fehlgeschlagen", r.stderr)
        self.assertEqual(git(self.remote, "rev-parse", "main"), fremd_stand)


if __name__ == "__main__":
    unittest.main()
