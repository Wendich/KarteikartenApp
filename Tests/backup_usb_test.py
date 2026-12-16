"""Backup-Skripttests: echte SQLite/tar-Prüfung, ausschließlich simulierte USB-Mounts."""
import fcntl
import io
import os
from pathlib import Path
import shutil
import sqlite3
import subprocess
import tarfile
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]


class UsbBackupTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.keys = tempfile.TemporaryDirectory(prefix="blueprinthub-test-keys-")
        cls.master_home = Path(cls.keys.name)
        result = subprocess.run(
            ["python3", str(ROOT / "deploy/backup/einrichten.py")],
            env={**os.environ, "HOME": str(cls.master_home)}, text=True, capture_output=True)
        if result.returncode:
            raise RuntimeError(result.stderr)

    @classmethod
    def tearDownClass(cls):
        subprocess.run(["gpgconf", "--homedir",
                        str(cls.master_home / ".local/share/blueprinthub-backup-schluessel"),
                        "--kill", "gpg-agent"], check=True)
        cls.keys.cleanup()

    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix="blueprinthub-backup-test-")
        self.addCleanup(self.directory.cleanup)
        self.temp = Path(self.directory.name)
        self.project = self.temp / "Karteikarten App"
        self.app = self.project / "Karteikarten WebApp"
        self.app.mkdir(parents=True)
        shutil.copy2(ROOT / "backup-usb.sh", self.project / "backup-usb.sh")
        self.home = self.temp / "home"
        shutil.copytree(self.master_home, self.home,
                        ignore=shutil.ignore_patterns("S.gpg-agent*"))
        self.addCleanup(subprocess.run, [
            "gpgconf", "--homedir",
            str(self.home / ".local/share/blueprinthub-backup-schluessel"),
            "--kill", "gpg-agent"], check=True)
        self.private = self.home / ".config/blueprinthub"
        for name in ("umami.json", "umami-einrichtung.json"):
            (self.private / name).write_text('{"nurTest": "PRIVATE-ZUGANGSDATEN"}')
        (self.private / "umami.env").write_text("POSTGRES_PASSWORD=PRIVATE-ZUGANGSDATEN")
        protection = self.home / ".aspnet/DataProtection-Keys"
        protection.mkdir(parents=True)
        (protection / "key.xml").write_text("<key>TEST-KEY</key>")
        desktop = self.home / "Schreibtisch"
        desktop.mkdir()
        for name in ("Karteikarten-App.desktop", "Karteikarten-WebApp.desktop"):
            (desktop / name).write_text("[Desktop Entry]\n")
        self.caddy = self.temp / "Caddyfile"
        self.caddy.write_text("test.invalid { reverse_proxy 127.0.0.1:5000 }\n")
        self.tunnel = self.home / ".cloudflared"
        self.tunnel.mkdir()
        self.tunnel_credentials = self.tunnel / "test-tunnel.json"
        self.tunnel_credentials.write_text('{"AccountTag": "PRIVATE-ZUGANGSDATEN"}')
        (self.tunnel / "cert.pem").write_text("PRIVATE-ZUGANGSDATEN\n")
        (self.tunnel / "config.yml").write_text(
            "tunnel: test-tunnel\n"
            f"credentials-file: {self.tunnel_credentials}\n"
            "ingress:\n"
            "  - service: http_status:404\n")
        helpers = self.project / "deploy/backup"
        helpers.mkdir(parents=True)
        collector = (ROOT / "deploy/backup/konfiguration.py").read_text()
        (helpers / "konfiguration.py").write_text(
            collector.replace('Path("/etc/caddy/Caddyfile")',
                              'Path(os.environ["TEST_CADDY"])'))
        (self.app / "Program.cs").write_text("// Testprojekt\n")
        for folder in ("bin", "obj", ".vs", "wwwroot/uploads"):
            (self.app / folder).mkdir(parents=True)
            (self.app / folder / "test.txt").write_text("Inhalt\n")
        for secret in (".env", ".env.local", "umami.env", "umami.json",
                       "umami-einrichtung.json"):
            (self.project / secret).write_text("VERTRAULICHE TEST-ZUGANGSDATEN\n")
        self.connection = sqlite3.connect(self.app / "karteikarten.db")
        self.addCleanup(self.connection.close)
        self.connection.execute("PRAGMA journal_mode=WAL")
        self.connection.execute("CREATE TABLE karte (text TEXT)")
        self.connection.execute("INSERT INTO karte VALUES ('Aktuelle WAL-Daten')")
        self.connection.commit()
        self.stick = self.temp / "USB mit Leerzeichen"
        self.stick.mkdir()
        self.target = self.stick / "Karteikarten"
        self.runtime = self.temp / "runtime"
        self.runtime.mkdir()
        self.mounted = self.temp / "mounted"
        self.mounted.touch()
        commands = self.temp / "commands"
        commands.mkdir()
        mocks = {
            "readlink": """#!/bin/bash
case "${@: -1}" in
    /dev/disk/by-label/*|/dev/backup-test) printf '/dev/backup-test\\n';;
    *) exec /usr/bin/readlink "$@";;
esac
""",
            "findmnt": """#!/bin/bash
[ -f "$TEST_MOUNTED" ] || exit 1
case " $* " in
    *" -S "*)
        case " $* " in
            *" -o TARGET "*) printf '%s\\n' "$TEST_STICK";;
            *) printf '/dev/backup-test\\n';;
        esac;;
    *" -T "*)
        path="$(realpath -e "${@: -3:1}")" || exit 1
        case "$path" in
            "$TEST_STICK"|"$TEST_STICK"/*)
                if [ "${TEST_WRONG_DEVICE:-0}" = 1 ]; then
                    printf '/dev/not-the-usb\\n'
                else
                    printf '/dev/backup-test\\n'
                fi;;
            *) printf '/dev/not-the-usb\\n';;
        esac;;
    *) exit 2;;
esac
""",
            "udisksctl": """#!/bin/bash
if [ "${TEST_MOUNT_FAIL:-0}" = 1 ]; then
    echo 'Mount nicht autorisiert' >&2
    exit 13
fi
touch "$TEST_MOUNTED"
""",
            "tar": """#!/bin/bash
if [ "${TEST_TAR_FAIL:-0}" = 1 ]; then
    echo 'Archivierung fehlgeschlagen' >&2
    exit 2
fi
exec /usr/bin/tar "$@"
""",
            "sync": """#!/bin/bash
if [ "${TEST_SYNC_FAIL:-0}" = 1 ]; then
    echo 'Schreibfehler' >&2
    exit 1
fi
exit 0
""",
            "mv": """#!/bin/bash
if [ "${TEST_COLLISION:-0}" = 1 ]; then exit 0; fi
exec /usr/bin/mv "$@"
""",
            "sudo": """#!/bin/bash
[[ "$*" == "-n /usr/local/sbin/blueprinthub-umami-export" ]] || exit 99
if [ "${TEST_DUMP_FAIL:-0}" = 1 ]; then
    echo 'Umami-Testwiederherstellung fehlgeschlagen' >&2
    exit 1
fi
printf 'PGDMPgepruefter isolierter Testdump'
""",
            "gpg": """#!/bin/bash
if [ "${TEST_GPG_FAIL:-0}" = 1 ]; then
    echo 'Verschlüsselung fehlgeschlagen' >&2
    exit 1
fi
if [ "${TEST_DECRYPT_FAIL:-0}" = 1 ] && [[ " $* " == *" --decrypt "* ]]; then
    echo 'Entschlüsselung fehlgeschlagen' >&2
    exit 1
fi
exec /usr/bin/gpg "$@"
""",
        }
        for name, body in mocks.items():
            path = commands / name
            path.write_text(body)
            path.chmod(0o700)
        self.env = {
            **os.environ, "PATH": str(commands) + ":" + os.environ["PATH"],
            "XDG_RUNTIME_DIR": str(self.runtime),
            "HOME": str(self.home), "TEST_CADDY": str(self.caddy),
            "TEST_STICK": str(self.stick), "TEST_MOUNTED": str(self.mounted),
        }

    def run_backup(self, *args, **env):
        # Nur die Blockgerät-Typprüfung simulieren; alle Datei-/Verzeichnisprüfungen
        # bleiben echt. Mountzuordnung kommt aus dem obigen findmnt-Testdouble.
        bootstrap = """
function [() {
    if [[ "${1-}" == "-b" ]]; then return 0; fi
    if [[ "${1-}" == "!" && "${2-}" == "-x" && "${3-}" == "/usr/local/sbin/blueprinthub-umami-export" ]]; then
        [[ "${TEST_HELPER_MISSING:-0}" == 1 ]]
        return
    fi
    builtin [ "$@"
}
script="$1"
shift
source "$script" "$@"
"""
        return subprocess.run(
            ["bash", "-c", bootstrap, str(self.project / "backup-usb.sh"),
             str(self.project / "backup-usb.sh"), *args],
            env={**self.env, **env}, text=True, capture_output=True, timeout=30)

    def archives(self):
        return list(self.target.glob("*.tar.gz.gpg"))

    def open_archive(self):
        decrypted = subprocess.run(
            ["/usr/bin/gpg", "--homedir",
             str(self.home / ".local/share/blueprinthub-backup-schluessel"),
             "--batch", "--decrypt", str(self.archives()[0])],
            capture_output=True, check=True).stdout
        return tarfile.open(fileobj=io.BytesIO(decrypted), mode="r:gz")

    def assert_failed_cleanly(self, result):
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertNotIn("Vollbackup OK", result.stdout)
        self.assertEqual(self.archives(), [])
        self.assertEqual(list(self.target.glob("*.partial")), [])

    def test_full_archive_encrypts_secrets_and_restores_all_persistent_data(self):
        result = self.run_backup("--voll")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("Umami/PostgreSQL", result.stdout)
        self.assertEqual(len(self.archives()), 1)
        contents = self.archives()[0].read_bytes()
        self.assertNotIn(b"PRIVATE-ZUGANGSDATEN", contents)
        self.assertNotIn(b"VERTRAULICHE TEST-ZUGANGSDATEN", contents)
        with self.open_archive() as archive:
            names = archive.getnames()
            self.assertIn("Karteikarten App/Karteikarten WebApp/bin/test.txt", names)
            self.assertIn("Karteikarten App/Karteikarten WebApp/wwwroot/uploads/test.txt", names)
            self.assertFalse(any("/karteikarten.db" in n for n in names
                                 if not n.startswith("blueprinthub/")))
            for name in (".env", ".env.local", "umami.env", "umami.json",
                         "umami-einrichtung.json"):
                self.assertIn(f"Karteikarten App/{name}", names)
            for name in ("umami.env", "umami.json", "umami-einrichtung.json"):
                self.assertIn(f"blueprinthub/konfiguration/blueprinthub/{name}", names)
            self.assertIn("blueprinthub/konfiguration/DataProtection-Keys/key.xml", names)
            self.assertIn("blueprinthub/konfiguration/Caddyfile", names)
            self.assertEqual(archive.extractfile("blueprinthub/umami.dump").read(),
                             b"PGDMPgepruefter isolierter Testdump")
            self.assertFalse(any("private-keys" in n or "Wiederherstellungsschluessel" in n
                                 for n in names))
            restored = self.temp / "restored.db"
            restored.write_bytes(archive.extractfile("blueprinthub/karteikarten.db").read())
            note = archive.extractfile("blueprinthub/SICHERUNGSUMFANG.txt").read().decode()
            self.assertIn("Umami-PostgreSQL-Custom-Dump mit Testwiederherstellung", note)
        with sqlite3.connect(restored) as database:
            self.assertEqual(database.execute("PRAGMA integrity_check").fetchone()[0], "ok")
            self.assertEqual(database.execute("SELECT text FROM karte").fetchone()[0],
                             "Aktuelle WAL-Daten")

    def test_default_is_also_a_complete_backup_with_build_folders(self):
        result = self.run_backup()
        self.assertEqual(result.returncode, 0, result.stderr)
        with self.open_archive() as archive:
            names = archive.getnames()
            for folder in ("bin", "obj", ".vs"):
                self.assertTrue(any(f"/{folder}/" in n for n in names))

    def test_dump_failure_never_publishes_partial_success(self):
        result = self.run_backup(TEST_DUMP_FAIL="1")
        self.assert_failed_cleanly(result)
        self.assertIn("Kein vollständiges Archiv", result.stderr)

    def test_encryption_failure_never_publishes_plaintext(self):
        self.assert_failed_cleanly(self.run_backup(TEST_GPG_FAIL="1"))

    def test_decryption_failure_prevents_publication(self):
        self.assert_failed_cleanly(self.run_backup(TEST_DECRYPT_FAIL="1"))

    def test_missing_private_configuration_is_a_failure(self):
        (self.private / "umami.env").unlink()
        self.assert_failed_cleanly(self.run_backup())

    def test_missing_key_requires_explicit_setup(self):
        (self.private / "backup-empfaenger.txt").unlink()
        result = self.run_backup()
        self.assert_failed_cleanly(result)
        self.assertIn("Vollbackup noch nicht eingerichtet", result.stderr)

    def test_missing_docker_permission_requires_explicit_setup(self):
        result = self.run_backup(TEST_HELPER_MISSING="1")
        self.assert_failed_cleanly(result)
        self.assertIn("einmalige Administratorfreigabe", result.stderr)

    def test_key_setup_is_repeatable_without_rotating_the_recovery_key(self):
        recovery = self.home / "BlueprintHub-Wiederherstellungsschluessel.asc"
        before = recovery.read_bytes()
        result = subprocess.run(
            ["python3", str(ROOT / "deploy/backup/einrichten.py")],
            env=self.env, text=True, capture_output=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(recovery.read_bytes(), before)
        self.assertEqual(recovery.stat().st_mode & 0o777, 0o600)

    def test_conflicting_recovery_key_is_never_overwritten(self):
        recovery = self.home / "BlueprintHub-Wiederherstellungsschluessel.asc"
        recovery.write_text("ANDERER SCHLUESSEL")
        result = subprocess.run(
            ["python3", str(ROOT / "deploy/backup/einrichten.py")],
            env=self.env, text=True, capture_output=True, timeout=30)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("nicht überschrieben", result.stderr)
        self.assertEqual(recovery.read_text(), "ANDERER SCHLUESSEL")

    def test_external_configuration_symlinks_are_not_silently_omitted(self):
        (self.private / "weiteres.env").symlink_to(self.caddy)
        self.assert_failed_cleanly(self.run_backup())

    def test_server_without_desktop_is_backed_up_completely(self):
        shutil.rmtree(self.home / "Schreibtisch")
        self.assertEqual(self.run_backup("--voll").returncode, 0)
        with self.open_archive() as archive:
            namen = archive.getnames()
        self.assertFalse([n for n in namen if "/desktop/" in n])
        for pflicht in ("blueprinthub/umami.json", "DataProtection-Keys/key.xml",
                        "Caddyfile"):
            self.assertTrue([n for n in namen if n.endswith(pflicht)], pflicht)

    def test_incomplete_desktop_shortcuts_remain_a_failure(self):
        (self.home / "Schreibtisch/Karteikarten-App.desktop").unlink()
        self.assert_failed_cleanly(self.run_backup())

    def test_tunnel_credentials_are_part_of_the_archive(self):
        # Ohne diese Dateien ließe sich die Domain nach einem Datenverlust
        # nicht wiederherstellen; Cloudflare gibt die Zugangsdatei nicht erneut aus.
        self.assertEqual(self.run_backup("--voll").returncode, 0)
        with self.open_archive() as archive:
            names = archive.getnames()
            for name in ("config.yml", "cert.pem", "test-tunnel.json"):
                self.assertIn(f"blueprinthub/konfiguration/cloudflared/{name}", names)
            self.assertEqual(
                archive.extractfile(
                    "blueprinthub/konfiguration/cloudflared/test-tunnel.json").read(),
                b'{"AccountTag": "PRIVATE-ZUGANGSDATEN"}')

    def test_missing_tunnel_credentials_are_a_failure(self):
        self.tunnel_credentials.unlink()
        self.assert_failed_cleanly(self.run_backup())

    def test_tunnel_credentials_outside_the_folder_are_not_omitted(self):
        external = self.home / "woanders.json"
        external.write_text('{"AccountTag": "PRIVATE-ZUGANGSDATEN"}')
        (self.tunnel / "config.yml").write_text(
            f"tunnel: test-tunnel\ncredentials-file: {external}\n")
        self.tunnel_credentials.unlink()
        self.assertEqual(self.run_backup("--voll").returncode, 0)
        with self.open_archive() as archive:
            self.assertIn("blueprinthub/konfiguration/cloudflared/woanders.json",
                          archive.getnames())

    def test_no_decrypted_files_remain_after_success_or_failure(self):
        self.assertEqual(self.run_backup().returncode, 0)
        self.assertEqual(list(self.runtime.rglob("vollbackup.*")), [])
        self.assertNotEqual(self.run_backup(TEST_DUMP_FAIL="1").returncode, 0)
        self.assertEqual(list(self.runtime.rglob("vollbackup.*")), [])

    def test_mount_is_attempted_when_unmounted(self):
        self.mounted.unlink()
        result = self.run_backup()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(self.mounted.exists())

    def test_mount_failure_is_not_swallowed(self):
        self.mounted.unlink()
        result = self.run_backup(TEST_MOUNT_FAIL="1")
        self.assert_failed_cleanly(result)
        self.assertIn("Mount nicht autorisiert", result.stderr)

    def test_existing_but_wrong_mount_directory_is_rejected(self):
        result = self.run_backup(str(self.stick), TEST_WRONG_DEVICE="1")
        self.assert_failed_cleanly(result)
        self.assertIn("nicht auf dem USB-Gerät", result.stderr)
        self.assertFalse(self.target.exists())

    def test_target_outside_usb_is_rejected(self):
        result = self.run_backup(str(self.project))
        self.assert_failed_cleanly(result)
        self.assertFalse((self.project / "Karteikarten").exists())

    def test_redirected_backup_subdirectory_is_rejected(self):
        self.target.symlink_to(self.project, target_is_directory=True)
        result = self.run_backup()
        self.assert_failed_cleanly(result)
        self.assertIn("Backup-Unterordner", result.stderr)

    def test_parallel_run_is_rejected(self):
        lockdir = self.runtime / "blueprinthub"
        lockdir.mkdir()
        with (lockdir / "backup-usb.lock").open("w") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            result = self.run_backup()
        self.assert_failed_cleanly(result)
        self.assertIn("läuft bereits", result.stderr)

    def test_tar_failure_leaves_no_final_or_partial_archive(self):
        self.assert_failed_cleanly(self.run_backup(TEST_TAR_FAIL="1"))

    def test_sync_failure_prevents_publication(self):
        self.assert_failed_cleanly(self.run_backup(TEST_SYNC_FAIL="1"))

    def test_collision_never_reports_success(self):
        result = self.run_backup(TEST_COLLISION="1")
        self.assert_failed_cleanly(result)
        self.assertIn("nichts überschrieben", result.stderr)

    def test_missing_database_does_not_create_empty_source(self):
        self.connection.close()
        for path in self.app.glob("karteikarten.db*"):
            path.unlink()
        result = self.run_backup()
        self.assert_failed_cleanly(result)
        self.assertFalse((self.app / "karteikarten.db").exists())

    def test_unique_names_preserve_both_runs(self):
        first = self.run_backup("--voll")
        self.assertEqual(first.returncode, 0, first.stderr)
        original = self.archives()[0]
        contents = original.read_bytes()
        second = self.run_backup("--voll")
        self.assertEqual(second.returncode, 0, second.stderr)
        self.assertEqual(len(self.archives()), 2)
        self.assertEqual(original.read_bytes(), contents)

    def alte_archive_anlegen(self, anzahl):
        """Legt <anzahl> ältere Archivdateien mit aufsteigender Änderungszeit an."""
        self.target.mkdir(exist_ok=True)
        for minute in range(anzahl):
            name = self.target / f"blueprinthub-voll-2026-10-01_00-{minute:02}-00-ABCDEF.tar.gz.gpg"
            name.write_text("älteres Testarchiv")
            os.utime(name, (1000 + minute, 1000 + minute))

    def test_retention_prunes_to_10_encrypted_backups_and_preserves_older_formats(self):
        # 41 alte plus das neue ergeben 42 Archive: ab 20 bleiben die 10 neuesten übrig.
        self.alte_archive_anlegen(41)
        normal = self.target / "blueprinthub-2026-10-01_00-00.tar.gz"
        normal.write_text("andere Variante")
        unrelated = self.target / "blueprinthub-voll-eigene-notizen.tar.gz"
        unrelated.write_text("nicht löschen")
        result = self.run_backup("--voll")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(len(self.archives()), 10)
        self.assertTrue(normal.exists())
        self.assertEqual(unrelated.read_text(), "nicht löschen")
        self.assertFalse((self.target / "blueprinthub-voll-2026-10-01_00-00-00-ABCDEF.tar.gz.gpg").exists())
        # Das neue Archiv plus die neun jüngsten alten (Minute 32 bis 40) ergeben zehn.
        self.assertTrue((self.target / "blueprinthub-voll-2026-10-01_00-40-00-ABCDEF.tar.gz.gpg").exists())
        self.assertTrue((self.target / "blueprinthub-voll-2026-10-01_00-32-00-ABCDEF.tar.gz.gpg").exists())
        self.assertFalse((self.target / "blueprinthub-voll-2026-10-01_00-31-00-ABCDEF.tar.gz.gpg").exists())

    def test_retention_leaves_everything_below_the_threshold(self):
        # 18 alte plus das neue ergeben 19 Archive: noch unter 20, also wird nichts gelöscht.
        self.alte_archive_anlegen(18)
        result = self.run_backup("--voll")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(len(self.archives()), 19)
        self.assertTrue((self.target / "blueprinthub-voll-2026-10-01_00-00-00-ABCDEF.tar.gz.gpg").exists())


if __name__ == "__main__":
    unittest.main()
