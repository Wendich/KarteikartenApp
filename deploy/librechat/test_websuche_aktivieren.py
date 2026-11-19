from pathlib import Path
import unittest
import websuche_aktivieren as websuche


class WebsucheTests(unittest.TestCase):
    def setUp(self):
        self.config = Path(__file__).with_name("librechat.yaml").read_text()

    def test_aktuelle_konfiguration_bleibt_unveraendert(self):
        self.assertEqual(websuche.aktualisieren(self.config), self.config)

    def test_alte_konfiguration_bekommt_sichtbare_websuche(self):
        alt = self.config.replace("  webSearch: true\n", "").replace(
            "  defaultPinnedTools:\n    - web_search\n", "").replace("      hideBadgeRow: false\n", "")
        self.assertEqual(websuche.aktualisieren(alt), self.config)

    def test_anderer_pin_wird_erhalten(self):
        alt = self.config.replace("    - web_search\n", "    - artifacts\n")
        neu = websuche.aktualisieren(alt)
        self.assertIn("    - web_search\n    - artifacts\n", neu)

    def test_weiteres_modell_bleibt_unveraendert(self):
        zweites = '    - name: "anderes-modell"\n      label: "Andere KI"\n'
        alt = self.config.replace("\nendpoints:", "\n" + zweites + "\nendpoints:")
        self.assertEqual(websuche.aktualisieren(alt), alt)

    def test_fehlendes_preset_wird_nicht_stillschweigend_ersetzt(self):
        alt = self.config.replace('name: "qwen-zuhause"', 'name: "anderes-modell"')
        with self.assertRaisesRegex(RuntimeError, "Qwen-Preset"):
            websuche.aktualisieren(alt)


if __name__ == "__main__":
    unittest.main()
