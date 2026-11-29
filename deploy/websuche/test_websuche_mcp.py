#!/usr/bin/env python3
"""Tests ohne Netz: Stufen, Adresssperre, Textauszug, MCP-Protokoll.  Aufruf: python3 -I test_websuche_mcp.py"""
import sys
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))
import websuche_mcp as w  # noqa: E402


class Stufen(unittest.TestCase):
    def test_stufe_drei_ist_tavily_standard(self):
        seiten, treffer, _, _ = w.STUFEN[3]
        self.assertEqual((seiten, treffer), (5, 8))

    def test_stufen_steigen(self):
        werte = [w.STUFEN[i] for i in range(1, 11)]
        for a, b in zip(werte, werte[1:]):
            self.assertLess(a[0], b[0])
            self.assertLessEqual(a[0], a[1])

    def test_stufe_lesen(self):
        self.assertEqual(w.stufe_lesen(None, "{{WEBSUCHE_AUFWAND}}"), 3)
        self.assertEqual(w.stufe_lesen(None, " 7 "), 7)
        self.assertEqual(w.stufe_lesen(9, "2"), 9)
        self.assertEqual(w.stufe_lesen(0, 11, "abc"), 3)
        self.assertEqual(w.stufe_lesen(11, "10"), 10)


class Adresssperre(unittest.TestCase):
    def _mit(self, ip):
        familie = 10 if ":" in ip else 2
        return mock.patch("socket.getaddrinfo", return_value=[(familie, 1, 6, "", (ip, 443))])

    def test_interne_adressen_gesperrt(self):
        for ip in ["127.0.0.1", "10.0.0.5", "192.168.1.10", "172.17.0.1", "169.254.169.254",
                   "100.64.0.1", "0.0.0.0", "::1", "fe80::1", "fc00::1", "::ffff:127.0.0.1", "224.0.0.1"]:
            with self._mit(ip), self.assertRaises(w.Gesperrt, msg=ip):
                w.oeffentliche_ip("beispiel.test", 443)

    def test_oeffentliche_adresse_erlaubt(self):
        with self._mit("93.184.215.14"):
            self.assertEqual(w.oeffentliche_ip("beispiel.test", 443)[1][0], "93.184.215.14")

    def test_nur_http(self):
        for url in ["file:///etc/passwd", "ftp://x.de/", "http://user:pw@x.de/", "gopher://x/"]:
            with self.assertRaises(w.Gesperrt, msg=url):
                w.seite_holen(url)


class Text(unittest.TestCase):
    HTML = """<html><head><title> Mein  Titel </title><style>.x{}</style></head><body>
    <nav>Menü Menü Menü Menü Menü Menü Menü Menü Menü Menü</nav>
    <p>Der Passwort-Generator erzeugt sichere Passwörter mit crypto.getRandomValues im Browser.</p>
    <script>var geheim = "das darf nicht in den Text, auf keinen Fall, wirklich nicht";</script>
    <p>Ein ganz anderer Absatz über Kuchenrezepte und Backzeiten im Herbst.</p>
    <footer>Impressum Impressum Impressum Impressum Impressum</footer></body></html>"""

    def test_absaetze(self):
        titel, liste = w.absaetze(self.HTML)
        self.assertEqual(titel, "Mein Titel")
        self.assertEqual(len(liste), 2)
        self.assertNotIn("geheim", " ".join(liste))
        self.assertNotIn("Menü", " ".join(liste))

    def test_auszug_bevorzugt_passendes(self):
        _, liste = w.absaetze(self.HTML)
        text = w.auszug(liste, "sichere Passwörter erzeugen", 100)
        self.assertIn("Passwort", text)
        self.assertNotIn("Kuchen", text)
        self.assertLessEqual(len(text), 110)


class Protokoll(unittest.TestCase):
    def test_initialize(self):
        a = w.rpc({"jsonrpc": "2.0", "id": 1, "method": "initialize",
                   "params": {"protocolVersion": "2025-03-26"}}, None)
        self.assertEqual(a["result"]["protocolVersion"], "2025-03-26")
        self.assertIn("tools", a["result"]["capabilities"])

    def test_benachrichtigung_ohne_antwort(self):
        self.assertIsNone(w.rpc({"jsonrpc": "2.0", "method": "notifications/initialized"}, None))

    def test_tools_list(self):
        a = w.rpc({"jsonrpc": "2.0", "id": 2, "method": "tools/list"}, None)
        self.assertEqual(a["result"]["tools"][0]["name"], "websuche")

    def test_aufruf_nutzt_kopfstufe(self):
        with mock.patch.object(w, "websuche", return_value="ok") as such:
            w.rpc({"jsonrpc": "2.0", "id": 3, "method": "tools/call",
                   "params": {"name": "websuche", "arguments": {"anfrage": "test"}}}, "6")
            such.assert_called_once_with("test", 6, None)
            w.rpc({"jsonrpc": "2.0", "id": 4, "method": "tools/call",
                   "params": {"name": "websuche", "arguments": {"anfrage": "test", "aufwand": 2}}}, "6")
            such.assert_called_with("test", 2, None)


if __name__ == "__main__":
    unittest.main(verbosity=1)
