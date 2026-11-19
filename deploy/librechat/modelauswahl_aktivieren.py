#!/usr/bin/env python3
from pathlib import Path
import argparse
import json
import subprocess
import time

from websuche_aktivieren import HOME, QUELLE, RUNTIME, neustart, speichern


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--pruefen", action="store_true")
    args = parser.parse_args()
    quelle = Path(__file__).resolve().parent
    vorher = (quelle / "librechat-modelle.vorher.yaml").read_bytes()
    neu = (quelle / "librechat-modelle.neu.yaml").read_bytes()
    paths = [QUELLE, RUNTIME / "librechat.yaml"]
    originals = {path: path.read_bytes() for path in paths}
    if any(data not in (vorher, neu) for data in originals.values()):
        raise RuntimeError("LibreChat-YAML wurde zwischenzeitlich geaendert; nicht ueberschrieben.")
    code = r"""
const fs=require("fs"),yaml=require("js-yaml"),dp=require("librechat-data-provider");
const [before,after]=JSON.parse(fs.readFileSync(0,"utf8"));
const old=dp.configSchema.parse(yaml.load(before));
const c=dp.configSchema.parse(yaml.load(after));
const neu=c.modelSpecs.list.find(s=>s.name==="qwen-zuhause");
const alt=c.modelSpecs.list.find(s=>s.name==="qwen-zuhause-35b");
if(!neu || !alt || !neu.default || neu.hideBadgeRow!==false || alt.hideBadgeRow!==false ||
   neu.preset.model!=="unsloth/Qwen3.5-122B-A10B-GGUF:UD-Q4_K_XL" ||
   alt.preset.model!=="unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K" ||
   !c.interface.defaultPinnedTools.includes("web_search") || c.interface.webSearch!==true) {
 throw new Error("Modellauswahl oder Websuche nicht korrekt");
}
function unchanged(config) {
 config.modelSpecs.list=[];
 for(const endpoint of config.endpoints.custom) {
  if(endpoint.name!=="Qwen Zuhause") continue;
  endpoint.models.default=[];
  delete endpoint.modelDisplayLabel;
 }
 return JSON.stringify(config);
}
if(unchanged(old)!==unchanged(structuredClone(c))) {
 throw new Error("Nicht zur Modellauswahl gehoerende Konfiguration wurde geaendert");
}
console.log("Zwei getrennte Qwen-Presets, neues Standardmodell und Websuche validiert.");
"""
    subprocess.run(["docker", "exec", "-i", "blueprinthub-librechat-api-1", "node", "-e", code],
                   input=json.dumps([vorher.decode(), neu.decode()]), text=True, check=True)
    if args.pruefen:
        return
    backup = HOME / ".config/blueprinthub" / f"modelauswahl-vorher-{time.time_ns()}"
    backup.mkdir(mode=0o700)
    for i, data in enumerate(originals.values()):
        file = backup / f"konfiguration-{i}.yaml"
        file.write_bytes(data)
        file.chmod(0o600)
    try:
        for path in paths:
            speichern(path, neu)
        neustart()
    except (OSError, RuntimeError, subprocess.SubprocessError):
        for path, data in originals.items():
            speichern(path, data)
        neustart()
        raise
    print("Zwei Qwen-Modellauswahlen installiert; persoenliche Schluessel unveraendert.")


if __name__ == "__main__":
    main()
