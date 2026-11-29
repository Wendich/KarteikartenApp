"""Prüft das automatische Zurück von "entwicklung.sh deploy" in einer Sandbox.

dotnet, systemctl, curl, git und sleep sind Attrappen: die Produktion wird nie angefasst.
Eine Version gilt als lauffähig, wenn ihre DLL den Text "gut" enthält.
"""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]

ATTRAPPEN = {
    "dotnet": """#!/bin/bash
printf 'dotnet %s\\n' "$*" >> "$TEST_LOG"
[ "$TEST_BUILD_FAIL" = 1 ] && exit 1
app="$(dirname "$2")"
mkdir -p "$app/bin/Release/net10.0"
printf '%s' "$TEST_BUILD_CONTENT" > "$app/bin/Release/net10.0/Karteikarten WebApp.dll"
""",
    "systemctl": """#!/bin/bash
printf 'systemctl %s\\n' "$*" >> "$TEST_LOG"
case "$*" in
    *is-active*) exit 0 ;;
    *is-failed*) exit 1 ;;
    *restart*) exit 0 ;;
esac
""",
    "curl": """#!/bin/bash
for a in "$@"; do url="$a"; done
case "$url" in
    http://127.0.0.1:5000/spiele/*) exit 0 ;;
    http://127.0.0.1:5000/*)
        dll="$(readlink -f "$BLUEPRINTHUB_VERSIONEN/aktuell")/Karteikarten WebApp.dll"
        [ "$(cat "$dll" 2>/dev/null)" = gut ] ;;
    *) exit 0 ;;
esac
""",
    "git": """#!/bin/bash
case "$*" in
    *rev-parse*) echo abc1234 ;;
    *status*) : ;;
esac
""",
    "sleep": "#!/bin/bash\nexit 0\n",
}


class DeployZurueckTest(unittest.TestCase):
    def setUp(self):
        self.verzeichnis = tempfile.TemporaryDirectory(prefix="deploy zurueck ")
        self.temp = Path(self.verzeichnis.name)
        self.projekt = self.temp / "Projekt"
        (self.projekt / "Karteikarten WebApp").mkdir(parents=True)
        shutil.copy2(ROOT / "entwicklung.sh", self.projekt / "entwicklung.sh")
        werkzeuge = self.temp / "werkzeuge"
        werkzeuge.mkdir()
        for name, quelle in ATTRAPPEN.items():
            datei = werkzeuge / name
            datei.write_text(quelle)
            datei.chmod(0o700)
        self.versionen = self.temp / "deploy"
        self.env = {
            **os.environ, "PATH": f"{werkzeuge}:{os.environ['PATH']}",
            "HOME": str(self.temp), "BLUEPRINTHUB_VERSIONEN": str(self.versionen),
            "BLUEPRINTHUB_LAUF": str(self.temp / "lauf"), "TEST_LOG": str(self.temp / "aufrufe"),
            "TEST_BUILD_FAIL": "0", "TEST_BUILD_CONTENT": "gut",
        }

    def tearDown(self):
        self.verzeichnis.cleanup()

    def lauf(self, *befehl, **env):
        return subprocess.run(["bash", str(self.projekt / "entwicklung.sh"), *befehl],
                              env={**self.env, **env}, capture_output=True, text=True, timeout=60)

    def aktuell(self):
        return Path(os.readlink(self.versionen / "aktuell")).name

    def versionen_liste(self):
        return sorted(p.name for p in (self.versionen / "versionen").iterdir())

    def bisheriger_stand(self, inhalt="gut"):
        bin_ordner = self.projekt / "Karteikarten WebApp/bin/Release/net10.0"
        bin_ordner.mkdir(parents=True)
        (bin_ordner / "Karteikarten WebApp.dll").write_text(inhalt)

    def test_erste_auslieferung_sichert_bisherigen_stand(self):
        self.bisheriger_stand()
        ergebnis = self.lauf("deploy")
        self.assertEqual(ergebnis.returncode, 0, ergebnis.stdout)
        namen = self.versionen_liste()
        self.assertEqual(len(namen), 2)
        self.assertTrue(namen[0].endswith("-vor-umstellung") or namen[1].endswith("-vor-umstellung"))
        self.assertTrue(self.aktuell().endswith("-abc1234"))

    def test_kaputte_version_wird_automatisch_zurueckgenommen(self):
        self.bisheriger_stand()
        self.assertEqual(self.lauf("deploy").returncode, 0)
        gute = self.aktuell()
        ergebnis = self.lauf("deploy", TEST_BUILD_CONTENT="kaputt")
        self.assertEqual(ergebnis.returncode, 1, ergebnis.stdout)
        self.assertIn("Automatisches Zurück", ergebnis.stdout)
        self.assertIn("Zurück erfolgreich", ergebnis.stdout)
        self.assertEqual(self.aktuell(), gute)
        self.assertTrue(any(n.endswith("-fehlgeschlagen") for n in self.versionen_liste()))

    def test_baufehler_aendert_nichts_und_startet_nicht_neu(self):
        self.bisheriger_stand()
        self.assertEqual(self.lauf("deploy").returncode, 0)
        vorher = self.aktuell()
        (self.temp / "aufrufe").write_text("")
        ergebnis = self.lauf("deploy", TEST_BUILD_FAIL="1")
        self.assertEqual(ergebnis.returncode, 1)
        self.assertEqual(self.aktuell(), vorher)
        self.assertNotIn("restart", (self.temp / "aufrufe").read_text())

    def test_ohne_rueckfallstand_meldet_deploy_den_fehler(self):
        ergebnis = self.lauf("deploy", TEST_BUILD_CONTENT="kaputt")
        self.assertEqual(ergebnis.returncode, 1)
        self.assertIn("Kein Rückfallstand", ergebnis.stdout)

    def test_zurueck_von_hand_und_aufraeumen(self):
        self.bisheriger_stand()
        for _ in range(8):
            self.assertEqual(self.lauf("deploy").returncode, 0)
            # Zeitstempel sind sekundengenau; Namen werden mit -2, -3 … eindeutig gemacht.
        self.assertLessEqual(len(self.versionen_liste()), 7)
        neueste = self.aktuell()
        ergebnis = self.lauf("zurueck")
        self.assertEqual(ergebnis.returncode, 0, ergebnis.stdout)
        self.assertLess(self.aktuell(), neueste)
        self.assertIn("läuft", self.lauf("versionen").stdout)


if __name__ == "__main__":
    unittest.main()
