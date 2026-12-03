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
        self.assertEqual(len(erwartet["modelSpecs"]["list"]), 3)

    def test_nur_freigegebene_konten(self):
        self.assertEqual(aktivieren.ENTWICKLER, ["test", "adm"])


if __name__ == "__main__":
    unittest.main()
