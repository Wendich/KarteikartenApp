from pathlib import Path
import unittest

import yaml
import websuche_aktivieren as websuche


class WebsucheTests(unittest.TestCase):
    def setUp(self):
        self.config = Path(__file__).with_name("librechat.yaml").read_text()

    def test_aktuelle_konfiguration_bleibt_unveraendert(self):
        self.assertEqual(websuche.aktualisieren(self.config), self.config)

    def test_alte_konfiguration_bekommt_sichtbare_websuche(self):
        alt = self.config.replace("  webSearch: true\n", "").replace("  defaultPinnedTools:\n    - web_search\n", "")
        # Reihenfolge der Zeilen ist egal, der Inhalt muss stimmen
        self.assertEqual(yaml.safe_load(websuche.aktualisieren(alt)), yaml.safe_load(self.config))

    def test_anderer_pin_wird_erhalten(self):
        alt = self.config.replace("    - web_search\n", "    - artifacts\n")
        neu = websuche.aktualisieren(alt)
        self.assertIn("    - web_search\n    - artifacts\n", neu)

    def test_modell_vorgaben_bleiben_unveraendert(self):
        # Keine feste Standard-Vorgabe einfuegen: die setzt sonst jeden neuen Chat zurueck
        neu = websuche.aktualisieren(self.config)
        self.assertNotIn("default: true", neu)
        self.assertEqual(neu.split("\nmodelSpecs:\n", 1)[1], self.config.split("\nmodelSpecs:\n", 1)[1])

if __name__ == "__main__":
    unittest.main()
