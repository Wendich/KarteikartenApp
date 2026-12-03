#!/usr/bin/env python3
"""Uebernimmt die LibreChat-Auswahl der drei lokalen Modelle (Qwen 3.5 35B Standard, Devstral Small 2, gpt-oss-120b).

Aufruf:  python3 drei_modelle_aktivieren.py --pruefen   (nur Schema pruefen, nichts aendern)
         python3 drei_modelle_aktivieren.py             (Laufzeitkopie ersetzen und LibreChat-API neu starten)
Vorher muessen alle drei Modelle mit modellwechsel.py erfolgreich geladen worden sein.
"""
import argparse
import json
import subprocess
import time

from websuche_aktivieren import HOME, QUELLE, RUNTIME, neustart, speichern

MODELLE = [
    "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K",
    "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M",
    "ggml-org/gpt-oss-120b-GGUF:MXFP4",
]

PRUEFUNG = r"""
const fs=require("fs"),yaml=require("js-yaml"),dp=require("librechat-data-provider");
const [text,modelle,arbeitsprompt]=JSON.parse(fs.readFileSync(0,"utf8"));
const c=dp.configSchema.parse(yaml.load(text));
const istEntw=s=>s.name.endsWith("-entwicklung");
const entw=c.modelSpecs.list.filter(istEntw);
if(JSON.stringify(entw.map(s=>s.preset.model))!==JSON.stringify(modelle)
   ||entw.some(s=>s.preset.promptPrefix!==arbeitsprompt||JSON.stringify(s.mcpServers)!==JSON.stringify(["pc-bruecke"])))
  throw new Error("Vorgaben Website-Entwicklung (je Modell eine) fehlen oder weichen von arbeitsprompt-website-entwicklung.txt ab.");
const specs=c.modelSpecs.list.filter(s=>!istEntw(s)).map(s=>s.preset.model);
if(JSON.stringify(specs)!==JSON.stringify(modelle)) throw new Error("Modellauswahl passt nicht: "+specs);
const standard=c.modelSpecs.list.filter(s=>s.default);
if(standard.length!==1||standard[0].preset.model!==modelle[0]) throw new Error("Standardmodell muss "+modelle[0]+" sein.");
const ep=c.endpoints.custom.find(e=>e.name==="Qwen Zuhause");
if(!ep||JSON.stringify(ep.models.default)!==JSON.stringify(modelle)) throw new Error("Endpunkt-Modellliste passt nicht.");
console.log("LibreChat-Konfiguration gueltig: drei Modelle, Standard "+modelle[0]+", Vorgaben Website-Entwicklung fuer alle drei Modelle.");
"""


ARBEITSPROMPT = QUELLE.parent / "arbeitsprompt-website-entwicklung.txt"


def pruefen(text):
    prompt = ARBEITSPROMPT.read_text(encoding="utf-8").rstrip("\n")
    subprocess.run(["docker", "exec", "-i", "blueprinthub-librechat-api-1", "node", "-e", PRUEFUNG],
                   input=json.dumps([text, MODELLE, prompt]), text=True, check=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pruefen", action="store_true")
    args = parser.parse_args()
    neu = QUELLE.read_bytes()
    pruefen(neu.decode())
    if args.pruefen:
        return
    ziel = RUNTIME / "librechat.yaml"
    vorher = ziel.read_bytes()
    if vorher == neu:
        print("Laufzeitkopie ist bereits aktuell.")
        return
    sicherung = HOME / ".config/blueprinthub" / f"drei-modelle-vorher-{time.time_ns()}"
    sicherung.mkdir(mode=0o700)
    (sicherung / "librechat.yaml").write_bytes(vorher)
    (sicherung / "librechat.yaml").chmod(0o600)
    try:
        speichern(ziel, neu)
        neustart()
    except (OSError, RuntimeError, subprocess.SubprocessError):
        speichern(ziel, vorher)
        neustart()
        raise
    print(f"Drei Modelle in LibreChat aktiv; Sicherung der alten Datei: {sicherung}")


if __name__ == "__main__":
    main()
