import re
import unittest
from pathlib import Path

import yaml

import drei_modelle_aktivieren as aktivieren


class EntwicklungsVorgabenTests(unittest.TestCase):
    def test_laufzeitkopie_ohne_entwicklungs_vorgaben(self):
        quelle = (Path(__file__).parent / "librechat.yaml").read_text(encoding="utf-8")
        laufzeit = aktivieren.ohne_entwicklung(quelle)
        self.assertNotRegex(laufzeit, re.compile(r'^    - name: "[a-z0-9]+-entwicklung"', re.M))
        erwartet = yaml.safe_load(quelle)
        erwartet["modelSpecs"]["list"] = [s for s in erwartet["modelSpecs"]["list"]
                                          if not s["name"].endswith("-entwicklung")]
        self.assertEqual(yaml.safe_load(laufzeit), erwartet)
        self.assertEqual([s["name"] for s in erwartet["modelSpecs"]["list"]],
                         ["qwen-zuhause", "devstral-zuhause", "gptoss-zuhause",
                          "qwen235b-zuhause", "kimi-zuhause", "qwen38-zuhause"])

    def test_keine_zuruecksetzende_standard_vorgabe(self):
        # default/prioritize lassen LibreChat jeden neuen Chat auf die Vorgabe zuruecksetzen
        # (Anweisungen, Denkaufwand, Websuche) – das darf es fuer normale Chats nicht geben.
        c = yaml.safe_load((Path(__file__).parent / "librechat.yaml").read_text(encoding="utf-8"))["modelSpecs"]
        self.assertFalse(c["prioritize"])
        self.assertFalse(c["enforce"])
        self.assertIn("Qwen Zuhause", c["addedEndpoints"])
        self.assertFalse(any(s.get("default") or s.get("softDefault") for s in c["list"]))
        self.assertTrue(all(s["name"].endswith(("-entwicklung", "-zuhause")) for s in c["list"]))
        self.assertFalse(any(s["preset"].get("promptPrefix") for s in c["list"]))

    def test_nur_freigegebene_konten(self):
        self.assertEqual(aktivieren.ENTWICKLER, ["test", "adm"])


if __name__ == "__main__":
    unittest.main()
