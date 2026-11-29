# Websuche (SearXNG + MCP) für LibreChat

- **SearXNG** (`searxng/searxng`, gepinnt mit Digest) läuft nur an `127.0.0.1:8094`, ohne Limiter, JSON-Format an.
- **websuche_mcp.py** (nur Python-Standardbibliothek) ist ein MCP-Server an `127.0.0.1:8095/mcp`.
  Er fragt SearXNG ab, liest die Trefferseiten selbst und liefert Auszüge mit nummerierten Quellen.
- Beide auf NUMA-Knoten 0, mit Speicher- und CPU-Grenzen (zusammen gemessen ca. 350 MB).

## Suchaufwand

| Stufe | Seiten gelesen | Suchtreffer | Textbudget (Zeichen) | Frist |
|---|---|---|---|---|
| 1 | 2 | 4 | 6 000 | 15 s |
| 2 | 3 | 6 | 9 000 | 18 s |
| **3** | **5** | **8** | 15 000 | 20 s |
| 4 | 8 | 12 | 20 000 | 25 s |
| 5 | 12 | 18 | 26 000 | 30 s |
| 6 | 18 | 26 | 32 000 | 40 s |
| 7 | 25 | 36 | 38 000 | 50 s |
| 8 | 35 | 50 | 44 000 | 60 s |
| 9 | 50 | 70 | 52 000 | 75 s |
| 10 | 80 | 110 | 60 000 | 90 s |

Stufe 3 entspricht LibreChats Tavily-Standard (8 Treffer, 5 Seiten gelesen, siehe `@librechat/agents`
`maxSources = 5`, Tavily `numResults = 8`). Ab Stufe 7 wird die Antwort groß (bis ca. 19 000 Tokens);
gpt-oss-120b (16k Kontext) dafür nicht verwenden.

Reihenfolge: Werkzeugparameter `aufwand` (nur wenn der Nutzer ihn nennt) → Nutzereinstellung
`WEBSUCHE_AUFWAND` in LibreChat (Kopfzeile `X-Websuche-Aufwand`) → 3.
LibreChat blendet das Werkzeug erst ein, wenn die Einstellung gesetzt ist.

## Sicherheit

Die Seiten werden nur über öffentliche IP-Adressen geholt (jede Weiterleitung neu geprüft, Verbindung
zur geprüften IP): keine Zugriffe auf 127.0.0.1, Docker-Netze, LAN, Link-Local oder IPv6-intern.
Nur http/https, höchstens 1,5 MB pro Seite, nur HTML/Text.

## Betrieb

Geheimnis einmalig anlegen (nicht im Repo):

    install -m 600 /dev/null ~/.config/blueprinthub/websuche.env
    echo "SEARXNG_SECRET=$(openssl rand -hex 32)" > ~/.config/blueprinthub/websuche.env

Starten bzw. nach Änderungen neu starten (aus dem Produktionsordner):

    docker compose --env-file ~/.config/blueprinthub/websuche.env -f deploy/websuche/compose.yaml up -d
    docker restart blueprinthub-websuche-mcp-1     # nach Änderung an websuche_mcp.py

Tests: `python3 -I deploy/websuche/test_websuche_mcp.py`

In LibreChat: `mcpServers.websuche` und `mcpSettings.allowedAddresses` (127.0.0.1:8095) in
`deploy/librechat/librechat.yaml`, übernehmen mit `python3 deploy/librechat/drei_modelle_aktivieren.py`.
