"""Vertragstests für Umami-Exporter und seine einmalige Administratorfreigabe.

Vollständig isoliert: echtes Docker wird durch ein Testdouble ersetzt, es werden
keine Systemdateien geschrieben und keine sudo-Regeln angelegt.
"""
import importlib.util
import os
from pathlib import Path
import shutil
import stat
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
INSTALLER = ROOT / "deploy/backup/umami-installieren.py"

DOCKER_DOUBLE = r"""#!/bin/bash
# Testdouble für Docker. Schreibt jeden Aufruf mit und beantwortet nur die
# Kommandos, die der Exporter tatsächlich verwendet.
printf '%s\n' "$*" >> "$TEST_LOG"
unterkommando="$1"
werkzeug=""
datenbank=""
vorher=""
for arg in "$@"; do
    case "$arg" in
    psql|pg_dump|pg_restore) [ -z "$werkzeug" ] && werkzeug="$arg" ;;
    esac
    if [ "$vorher" = "-d" ] && [ -z "$datenbank" ]; then datenbank="$arg"; fi
    vorher="$arg"
done
sql="${!#}"
case "$unterkommando" in
ps)
    printf '%s\n' ${TEST_CONTAINERS-}
    ;;
exec)
    case "$werkzeug" in
    psql)
        case "$sql" in
        *information_schema.tables*)
            case "$datenbank" in
            umami_pruefung_*) printf '%s\n' ${TEST_TABELLEN_PRUEFUNG-${TEST_TABELLEN-}} ;;
            *) printf '%s\n' ${TEST_TABELLEN-} ;;
            esac
            ;;
        CREATE\ DATABASE*)
            [ "${TEST_CREATE_FAIL:-0}" = 1 ] && { echo 'CREATE DATABASE fehlgeschlagen' >&2; exit 1; }
            ;;
        DROP\ DATABASE*) ;;
        *) echo "unerwartetes SQL: $sql" >&2; exit 90 ;;
        esac
        ;;
    pg_dump)
        [ "${TEST_DUMP_FAIL:-0}" = 1 ] && { echo 'pg_dump fehlgeschlagen' >&2; exit 1; }
        printf '%s' "${TEST_DUMP_INHALT-PGDMPtestdump}"
        ;;
    pg_restore)
        cat > "${TEST_RESTORE_EINGABE:-/dev/null}"
        [ "${TEST_RESTORE_FAIL:-0}" = 1 ] && { echo 'pg_restore fehlgeschlagen' >&2; exit 1; }
        ;;
    *) echo "unerwartetes Werkzeug" >&2; exit 91 ;;
    esac
    ;;
*) echo "unerwartetes docker-Unterkommando: $unterkommando" >&2; exit 92 ;;
esac
exit 0
"""


def installer_laden():
    spezifikation = importlib.util.spec_from_file_location("umami_installieren", INSTALLER)
    modul = importlib.util.module_from_spec(spezifikation)
    spezifikation.loader.exec_module(modul)
    return modul


class ExporterTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.installer = installer_laden()

    def setUp(self):
        self.verzeichnis = tempfile.TemporaryDirectory(prefix="blueprinthub-exporter-test-")
        self.addCleanup(self.verzeichnis.cleanup)
        self.temp = Path(self.verzeichnis.name)
        self.docker = self.temp / "docker"
        self.docker.write_text(DOCKER_DOUBLE)
        self.docker.chmod(0o700)
        self.exporter = self.temp / "blueprinthub-umami-export"
        self.exporter.write_text(
            self.installer.EXPORTER_VORLAGE
            .replace("@DOCKER@", str(self.docker))
            .replace("@PROJEKT@", self.installer.COMPOSE_PROJEKT))
        self.exporter.chmod(0o700)
        self.log = self.temp / "docker-aufrufe"
        self.log.touch()
        self.env = {
            **os.environ,
            "TEST_LOG": str(self.log),
            "TEST_CONTAINERS": "blueprinthub-umami-db-1",
            "TEST_TABELLEN": "session website website_event",
            "TEST_RESTORE_EINGABE": str(self.temp / "restore-eingabe"),
        }

    def exportieren(self, *argumente, **umgebung):
        # Der Exporter besteht auf root; für den Test wird genau diese eine
        # Prüfung über eine Hülle umgangen, der Rest läuft unverändert.
        huelle = (
            "import os, runpy, sys\n"
            "os.geteuid = lambda: 0\n"
            f"sys.argv = [{str(self.exporter)!r}, *{list(argumente)!r}]\n"
            f"runpy.run_path({str(self.exporter)!r}, run_name='__main__')\n")
        return subprocess.run(["python3", "-c", huelle], env={**self.env, **umgebung},
                              capture_output=True, timeout=60)

    def aufrufe(self):
        return self.log.read_text().splitlines()

    def test_geprueftes_dump_landet_unveraendert_auf_der_standardausgabe(self):
        ergebnis = self.exportieren()
        self.assertEqual(ergebnis.returncode, 0, ergebnis.stderr.decode())
        self.assertEqual(ergebnis.stdout, b"PGDMPtestdump")
        self.assertEqual(ergebnis.stderr, b"")

    def test_pruefwiederherstellung_nutzt_eine_eigene_temporaere_datenbank(self):
        self.assertEqual(self.exportieren().returncode, 0)
        aufrufe = self.aufrufe()
        angelegt = [a for a in aufrufe if "CREATE DATABASE" in a]
        geloescht = [a for a in aufrufe if "DROP DATABASE" in a]
        self.assertEqual(len(angelegt), 1)
        self.assertEqual(len(geloescht), 1)
        self.assertIn("umami_pruefung_", angelegt[0])
        self.assertIn("TEMPLATE template0", angelegt[0])
        # Niemals in die produktive Datenbank zurückspielen.
        for aufruf in aufrufe:
            if "pg_restore" in aufruf:
                self.assertIn("umami_pruefung_", aufruf)
                self.assertNotIn("-d umami ", aufruf + " ")
        self.assertEqual((self.temp / "restore-eingabe").read_bytes(), b"PGDMPtestdump")

    def test_temporaere_datenbank_wird_auch_nach_fehler_geloescht(self):
        ergebnis = self.exportieren(TEST_RESTORE_FAIL="1")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")
        self.assertTrue(any("DROP DATABASE" in a for a in self.aufrufe()))

    def test_abweichender_tabellenbestand_verhindert_die_ausgabe(self):
        ergebnis = self.exportieren(TEST_TABELLEN_PRUEFUNG="session website")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")
        self.assertIn("Tabellenbestand", ergebnis.stderr.decode())

    def test_fremdformat_wird_nicht_ausgegeben(self):
        ergebnis = self.exportieren(TEST_DUMP_INHALT="SQL statt Custom-Dump")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")
        self.assertIn("Custom-Dump", ergebnis.stderr.decode())

    def test_leeres_dump_wird_nicht_ausgegeben(self):
        ergebnis = self.exportieren(TEST_DUMP_INHALT="")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")

    def test_dump_fehler_wird_nicht_verschluckt(self):
        ergebnis = self.exportieren(TEST_DUMP_FAIL="1")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")

    def test_fehlender_container_ist_ein_klarer_fehler(self):
        ergebnis = self.exportieren(TEST_CONTAINERS="")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertIn("Umami-Stack", ergebnis.stderr.decode())
        self.assertEqual(self.aufrufe(), [a for a in self.aufrufe() if a.startswith("ps ")])

    def test_mehrdeutiger_container_wird_abgelehnt(self):
        ergebnis = self.exportieren(TEST_CONTAINERS="eins zwei")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertIn("Mehrere", ergebnis.stderr.decode())

    def test_container_wird_ueber_compose_label_gesucht(self):
        self.exportieren()
        gesucht = next(a for a in self.aufrufe() if a.startswith("ps "))
        self.assertIn(f"com.docker.compose.project={self.installer.COMPOSE_PROJEKT}", gesucht)
        self.assertIn("com.docker.compose.service=db", gesucht)
        self.assertIn("status=running", gesucht)

    def test_argumente_werden_abgelehnt(self):
        ergebnis = self.exportieren("--alles")
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")
        self.assertEqual(self.aufrufe(), [])

    def test_aufruf_ohne_root_wird_abgelehnt(self):
        ergebnis = subprocess.run(["python3", str(self.exporter)], env=self.env,
                                  capture_output=True, timeout=60)
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertEqual(ergebnis.stdout, b"")
        self.assertIn("sudo", ergebnis.stderr.decode())

    def test_umgebung_kann_den_docker_socket_nicht_umbiegen(self):
        fremd = self.temp / "fremder-docker"
        fremd.write_text("#!/bin/bash\nexit 77\n")
        fremd.chmod(0o700)
        ergebnis = self.exportieren(DOCKER_HOST="tcp://127.0.0.1:1",
                                    DOCKER_CONTEXT="fremd", PGHOST="fremd")
        self.assertEqual(ergebnis.returncode, 0, ergebnis.stderr.decode())
        self.assertEqual(ergebnis.stdout, b"PGDMPtestdump")

    def test_dump_liegt_waehrend_der_pruefung_nicht_offen_im_projekt(self):
        quelle = self.exporter.read_text()
        self.assertIn("/var/tmp", quelle)
        self.assertIn("shutil.rmtree", quelle)


class InstallerTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.installer = installer_laden()

    def test_sudo_regel_erlaubt_ausschliesslich_den_argumentlosen_aufruf(self):
        regel = self.installer.SUDOERS_VORLAGE.format(
            benutzer="testbenutzer", exporter=self.installer.EXPORTER)
        zeile = [z for z in regel.splitlines() if not z.startswith("#")][-1]
        self.assertEqual(
            zeile,
            f'testbenutzer ALL=(root) NOPASSWD: {self.installer.EXPORTER} ""')
        self.assertNotIn("docker", regel)
        self.assertNotIn("ALL)", regel.replace("(root)", ""))

    @unittest.skipUnless(shutil.which("visudo"), "visudo nicht vorhanden")
    def test_sudo_regel_ist_syntaktisch_gueltig(self):
        with tempfile.NamedTemporaryFile("w", suffix=".sudoers", delete=False) as datei:
            datei.write(self.installer.SUDOERS_VORLAGE.format(
                benutzer="testbenutzer", exporter=self.installer.EXPORTER))
            pfad = datei.name
        self.addCleanup(os.unlink, pfad)
        os.chmod(pfad, 0o440)
        ergebnis = subprocess.run(["visudo", "--check", "--quiet", "--file", pfad],
                                  capture_output=True, text=True)
        self.assertEqual(ergebnis.returncode, 0, ergebnis.stderr or ergebnis.stdout)

    def test_installation_ohne_root_aendert_nichts(self):
        if os.geteuid() == 0:
            self.skipTest("Test läuft absichtlich nur als normaler Benutzer.")
        exporter = Path(self.installer.EXPORTER)
        vorher = exporter.stat().st_mtime_ns if exporter.exists() else None
        ergebnis = subprocess.run(["python3", str(INSTALLER)], capture_output=True,
                                  text=True, timeout=60)
        self.assertNotEqual(ergebnis.returncode, 0)
        self.assertIn("sudo", ergebnis.stderr)
        nachher = exporter.stat().st_mtime_ns if exporter.exists() else None
        self.assertEqual(nachher, vorher)

    def test_installer_verlangt_einen_echten_aufrufenden_benutzer(self):
        for umgebung in ({}, {"SUDO_USER": "root"}):
            with self.subTest(umgebung=umgebung):
                os.environ.pop("SUDO_USER", None)
                umgebungskopie = dict(os.environ)
                umgebungskopie.update(umgebung)
                with self.assertRaises(RuntimeError):
                    alt = os.environ.get("SUDO_USER")
                    os.environ.update(umgebung)
                    try:
                        self.installer.aufrufenden_benutzer()
                    finally:
                        if alt is None:
                            os.environ.pop("SUDO_USER", None)
                        else:
                            os.environ["SUDO_USER"] = alt

    def test_exporter_wird_mit_festem_docker_pfad_erzeugt(self):
        self.assertIn("@DOCKER@", self.installer.EXPORTER_VORLAGE)
        gerendert = self.installer.EXPORTER_VORLAGE.replace("@DOCKER@", "/usr/bin/docker")
        self.assertIn('DOCKER = "/usr/bin/docker"', gerendert)
        self.assertNotIn('shutil.which("docker")', gerendert)

    def test_exporter_quelle_ist_gueltiges_python(self):
        compile(self.installer.EXPORTER_VORLAGE
                .replace("@DOCKER@", "/usr/bin/docker")
                .replace("@PROJEKT@", self.installer.COMPOSE_PROJEKT),
                "exporter", "exec")

    def test_root_datei_schreiben_setzt_rechte_erst_nach_vollstaendigem_inhalt(self):
        with tempfile.TemporaryDirectory() as ordner:
            ziel = Path(ordner) / "datei"
            if os.geteuid() != 0:
                # os.chown auf fremde Eigentümer ist nur root erlaubt.
                self.skipTest("Schreibtest benötigt root.")
            self.installer.root_datei_schreiben(ziel, "inhalt\n", 0o755)
            self.assertEqual(ziel.read_text(), "inhalt\n")
            self.assertEqual(stat.S_IMODE(ziel.stat().st_mode), 0o755)
            self.assertEqual(ziel.stat().st_uid, 0)
            self.assertEqual(list(Path(ordner).glob("*.neu")), [])


if __name__ == "__main__":
    unittest.main(verbosity=2)
