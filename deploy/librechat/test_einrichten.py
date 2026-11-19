#!/usr/bin/env python3
import contextlib
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import einrichten


class EinrichtungTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        home = Path(self.temp.name)
        quelle = home / "quelle"
        quelle.mkdir()
        for name in ("compose.yaml", "librechat.yaml"):
            (quelle / name).write_text("test: fixture\n")
        privat = home / ".config/blueprinthub"
        self.patch = patch.multiple(einrichten, HOME=home, PRIVATE=privat,
            RUNTIME=home / ".local/share/blueprinthub/librechat",
            CONFIG=privat / "librechat.json", ENV=privat / "librechat.env", QUELLE=quelle)
        self.patch.start()
        self.addCleanup(self.patch.stop)
        self.compose = patch.object(einrichten, "compose")
        self.compose.start()
        self.addCleanup(self.compose.stop)
        self.ausgabe = contextlib.redirect_stdout(io.StringIO())
        self.ausgabe.__enter__()
        self.addCleanup(self.ausgabe.__exit__, None, None, None)

    def vorbereiten(self):
        einrichten.vorbereiten("registry.example.invalid/librechat:test")

    def test_sichere_dateirechte_und_deaktivierter_anfang(self):
        self.vorbereiten()
        self.assertEqual(einrichten.ENV.stat().st_mode & 0o777, 0o600)
        self.assertEqual(einrichten.CONFIG.stat().st_mode & 0o777, 0o600)
        config = json.loads(einrichten.CONFIG.read_text())["LibreChat"]
        self.assertFalse(config["Aktiv"])
        self.assertEqual(len(config["Verschluesselung"]), 64)
        self.assertTrue(einrichten.RUNTIME.joinpath(".env").is_symlink())
        self.assertEqual(Path(config["SignaturDatei"]).stat().st_mode & 0o777, 0o600)
        env = dict(zeile.split("=", 1) for zeile in einrichten.ENV.read_text().splitlines())
        self.assertNotIn("OPENID_AUDIENCE", env)
        self.assertEqual(env["OPENID_ADMIN_ROLE"], "admin")
        self.assertEqual(env["OPENID_ADMIN_ROLE_PARAMETER_PATH"], "blueprinthub_role")
        self.assertEqual(env["TAVILY_API_KEY"], "user_provided")

    def test_wiederholung_rotiert_keine_schluessel(self):
        self.vorbereiten()
        vorher = einrichten.ENV.read_bytes(), einrichten.CONFIG.read_bytes()
        einrichten.vorbereiten(None)
        self.assertEqual(vorher, (einrichten.ENV.read_bytes(), einrichten.CONFIG.read_bytes()))

    def test_unvollstaendige_konfiguration_wird_nicht_ersetzt(self):
        self.vorbereiten()
        vorher = einrichten.CONFIG.read_bytes()
        einrichten.ENV.unlink()
        with self.assertRaisesRegex(RuntimeError, "Unvollstaendige"):
            einrichten.vorbereiten(None)
        self.assertEqual(vorher, einrichten.CONFIG.read_bytes())

    def test_fremde_env_verknuepfung_wird_abgelehnt(self):
        self.vorbereiten()
        verknuepfung = einrichten.RUNTIME / ".env"
        verknuepfung.unlink()
        verknuepfung.symlink_to(einrichten.RUNTIME / "fremde.env")
        with self.assertRaisesRegex(RuntimeError, "unerwartete"):
            einrichten.vorbereiten(None)


if __name__ == "__main__":
    unittest.main()
