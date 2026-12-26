#!/usr/bin/env python3
"""Uebernimmt die LibreChat-Auswahl der lokalen Modelle (Standard: Gemma 4 26B).

Der Name des Skripts stammt aus der Zeit, als es genau drei Modelle waren. Seit dem
17.12.2026 sind es sechs (dazu die drei grossen von der M.2); massgeblich ist die Liste
MODELLE unten, nicht die Zahl im Dateinamen. Ihre Reihenfolge muss der Reihenfolge der
Vorgaben in librechat.yaml entsprechen - darauf prueft das Skript.

Aufruf:  python3 drei_modelle_aktivieren.py --pruefen   (nur pruefen, nichts aendern)
         python3 drei_modelle_aktivieren.py             (Laufzeitkopie ersetzen, Freigaben setzen, LibreChat-API neu starten)
Vorher muessen alle Modelle mit modellwechsel.py erfolgreich geladen worden sein.

Die Vorgaben "*-entwicklung" (Website-Entwicklung mit PC-Bruecke) stehen in librechat.yaml, gelangen aber
NICHT in die Laufzeitkopie fuer alle. Nur die LibreChat-Konten in ENTWICKLER bekommen sie, ueber eine
benutzerbezogene Konfiguration in der LibreChat-Datenbank (Sammlung "configs", principalType "user"),
die die komplette Vorgabenliste aus librechat.yaml enthaelt.
"""
import argparse
import json
from pathlib import Path
import re
import subprocess
import time

from websuche_aktivieren import HOME, QUELLE, RUNTIME, neustart, speichern

# Reihenfolge wie in librechat.yaml: erst die "*-zuhause"-Vorgaben, dann die
# "*-entwicklung"-Vorgaben - beide in genau dieser Folge.
MODELLE = [
    "unsloth/gemma-4-26B-A4B-it-GGUF:UD-Q3_K_XL",
    "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K",
    "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M",
    "ggml-org/gpt-oss-120b-GGUF:MXFP4",
    "unsloth/Qwen3-235B-A22B-Instruct-2507-GGUF:UD-Q3_K_XL",
    "unsloth/Kimi-K2-Thinking-GGUF:UD-Q2_K_XL",
    # Qwen3.8 2.4T fehlt: Der festgenagelte llama.cpp-Container kann seinen Datentyp nicht
    # lesen (ggml 66). Sobald das Abbild neuer ist, hier und in librechat.yaml ergaenzen.
]
# LibreChat-Benutzernamen (wie von der Website-Anmeldung uebernommen), die die Entwicklungs-Vorgaben sehen.
ENTWICKLER = ["test", "adm"]
CONTAINER = "blueprinthub-librechat-api-1"

PRUEFUNG = r"""
const fs=require("fs"),yaml=require("js-yaml"),dp=require("librechat-data-provider");
const [quelle,laufzeit,modelle,arbeitsprompt]=JSON.parse(fs.readFileSync(0,"utf8"));
const istEntw=s=>s.name.endsWith("-entwicklung");
const c=dp.configSchema.parse(yaml.load(quelle));
const entw=c.modelSpecs.list.filter(istEntw);
if(JSON.stringify(entw.map(s=>s.preset.model))!==JSON.stringify(modelle)
   ||entw.some(s=>s.preset.promptPrefix||JSON.stringify(s.mcpServers)!==JSON.stringify(["pc-bruecke"])))
  throw new Error("Vorgaben Website-Entwicklung (je Modell eine, mit pc-bruecke, OHNE promptPrefix) fehlen oder weichen ab. "
    +"Die Arbeitsanweisung haengt die Website selbst an (LibreChatEntwicklung.cs), sonst erscheint sie in jedem neuen Chat.");
if(!arbeitsprompt.startsWith("Du entwickelst die Website BlueprintHub")) throw new Error("arbeitsprompt-website-entwicklung.txt unerwartet.");
if(entw.find(s=>s.preset.model.includes("gpt-oss"))?.preset.reasoning_effort!=="high") throw new Error("gpt-oss-Vorgabe braucht reasoning_effort high.");
// Normale Vorgaben "*-zuhause": je Modell eine, ohne Anweisungen und ohne Werkzeuge
const normal=c.modelSpecs.list.filter(s=>!istEntw(s));
if(JSON.stringify(normal.map(s=>s.preset.model))!==JSON.stringify(modelle)
   ||normal.some(s=>!s.name.endsWith("-zuhause")||s.preset.endpoint!=="Qwen Zuhause"||s.preset.promptPrefix||(s.mcpServers||[]).length))
  throw new Error("Normale Vorgaben (je Modell eine \"*-zuhause\", ohne promptPrefix und Werkzeuge) fehlen oder weichen ab.");
if(c.modelSpecs.list.some(s=>s.default||s.softDefault)||c.modelSpecs.prioritize!==false||c.modelSpecs.enforce!==false)
  throw new Error("modelSpecs: kein default/softDefault, prioritize und enforce muessen false sein.");
if(!(c.modelSpecs.addedEndpoints||[]).includes("Qwen Zuhause")) throw new Error("addedEndpoints muss \"Qwen Zuhause\" enthalten.");
const ep=c.endpoints.custom.find(e=>e.name==="Qwen Zuhause");
if(!ep||JSON.stringify(ep.models.default)!==JSON.stringify(modelle)) throw new Error("Endpunkt-Modellliste passt nicht.");
const l=dp.configSchema.parse(yaml.load(laufzeit));
if(JSON.stringify(l.modelSpecs.list.map(s=>s.name))!==JSON.stringify(normal.map(s=>s.name)))
  throw new Error("Laufzeitkopie darf nur die normalen Vorgaben enthalten.");
console.log(JSON.stringify(yaml.load(quelle).modelSpecs));
"""

# Setzt bzw. entfernt die benutzerbezogenen Vorgabenlisten. Eigene Eintraege erkennt es daran, dass
# overrides genau den Schluessel modelSpecs enthaelt. Gibt die vorherigen eigenen Eintraege als JSON aus.
FREIGABE = r"""
const fs=require("fs"),m=require("mongoose");
const {benutzer,modelSpecs,wiederherstellen}=JSON.parse(fs.readFileSync(0,"utf8"));
(async()=>{
  await m.connect(process.env.MONGO_URI);
  const db=m.connection.db, configs=db.collection("configs");
  const eigen={principalType:"user",tenantId:{$exists:false},
    $expr:{$eq:[{$objectToArray:{$ifNull:["$overrides",{}]}},[{k:"modelSpecs",v:"$overrides.modelSpecs"}]]}};
  const vorher=await configs.find(eigen).toArray();
  if(wiederherstellen){
    await configs.deleteMany(eigen);
    for(const d of wiederherstellen){d._id=new m.Types.ObjectId(d._id);d.createdAt=new Date(d.createdAt);d.updatedAt=new Date();await configs.insertOne(d);}
  }else{
    const ids=[];
    for(const name of benutzer){
      const u=await db.collection("users").findOne({username:name});
      if(!u) throw new Error("LibreChat-Konto fehlt: "+name+" (einmal ueber die Website bei LibreChat anmelden)");
      ids.push(u._id.toString());
      const jetzt=new Date();
      await configs.updateOne({principalType:"user",principalId:u._id.toString(),tenantId:{$exists:false}},
        {$set:{principalModel:"User",overrides:{modelSpecs},tombstones:[],priority:10,isActive:true,updatedAt:jetzt},
         $setOnInsert:{createdAt:jetzt,configVersion:0}},{upsert:true});
    }
    await configs.deleteMany({...eigen,principalId:{$nin:ids}});
  }
  console.log("ERGEBNIS "+JSON.stringify(vorher));
  await m.disconnect();
})().catch(e=>{console.error(e.message);process.exit(1)});
"""

# Fragt die tatsaechlich wirksame Vorgabenliste je LibreChat-Konto ab (so wie /api/config sie ausliefert).
WIRKSAM = r"""
require("module-alias").addAlias("~","/app/api"); require("/app/api/config/credentials");
(async()=>{
  const {connectDb}=require("~/db"); await connectDb();
  const m=require("mongoose");
  const {getAppConfig}=require("~/server/services/Config/app");
  const {getAppConfigOptionsFromUser}=require("@librechat/api");
  const out={};
  for(const u of await m.connection.db.collection("users").find({}).toArray()){
    const c=await getAppConfig(getAppConfigOptionsFromUser({id:u._id.toString(),role:u.role}));
    out[u.username]=(c.modelSpecs?.list??[]).map(s=>s.name);
  }
  console.log("ERGEBNIS "+JSON.stringify(out));
  process.exit(0);
})().catch(e=>{console.error(e.message);process.exit(1)});
"""


def node(skript, eingabe, arbeitsordner=None):
    befehl = ["docker", "exec", "-i"] + (["-w", arbeitsordner] if arbeitsordner else []) + [CONTAINER, "node", "-e", skript]
    lauf = subprocess.run(befehl, input=eingabe, text=True, capture_output=True)
    if lauf.returncode != 0:
        raise RuntimeError("LibreChat-Pruefung fehlgeschlagen: " + lauf.stderr.strip().splitlines()[-1][:300]
                           if lauf.stderr.strip() else "LibreChat-Pruefung fehlgeschlagen.")
    return lauf.stdout


def ohne_entwicklung(text):
    """Entfernt die Listeneintraege '- name: "*-entwicklung"' samt ihrer eingerueckten Zeilen."""
    zeilen = text.splitlines(keepends=True)
    ergebnis, weg = [], False
    for zeile in zeilen:
        if re.match(r'^    - name: ', zeile):
            weg = re.match(r'^    - name: "[a-z0-9]+-entwicklung"\s*$', zeile) is not None
        elif not zeile.startswith("     ") and zeile.strip():
            weg = False
        if not weg:
            ergebnis.append(zeile)
    # Bleibt keine Vorgabe übrig, muss die Liste ausdrücklich leer sein (sonst liest YAML „null“).
    return re.sub(r'^(  list:)[ \t]*\n(?!    - )', r'\1 []\n', "".join(ergebnis), flags=re.M)


def pruefen(quelle, arbeitsprompt):
    laufzeit = ohne_entwicklung(quelle)
    prompt = arbeitsprompt.read_text(encoding="utf-8").rstrip("\n")
    ausgabe = node(PRUEFUNG, json.dumps([quelle, laufzeit, MODELLE, prompt]))
    return laufzeit, json.loads(ausgabe.strip().splitlines()[-1])


def ergebnis(ausgabe):
    zeile = [z for z in ausgabe.splitlines() if z.startswith("ERGEBNIS ")]
    return json.loads(zeile[-1][len("ERGEBNIS "):])


def freigeben(model_specs=None, wiederherstellen=None):
    eingabe = json.dumps({"benutzer": ENTWICKLER, "modelSpecs": model_specs, "wiederherstellen": wiederherstellen},
                         default=str)
    return ergebnis(node(FREIGABE, eingabe, "/app/api"))


def wirksam_pruefen():
    sicht = ergebnis(node(WIRKSAM, "", "/app/api"))
    for name, specs in sicht.items():
        entw = [s for s in specs if s.endswith("-entwicklung")]
        normal = [s for s in specs if s.endswith("-zuhause")]
        soll = len(MODELLE) if name in ENTWICKLER else 0
        if len(entw) != soll or len(normal) != len(MODELLE) or len(specs) != len(entw) + len(normal):
            raise RuntimeError(f"Konto {name} sieht {specs}, erwartet {len(MODELLE)} normale "
                               f"und {soll} Entwicklungs-Vorgaben.")
    return sicht


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--pruefen", action="store_true")
    parser.add_argument("--quelle", type=Path, default=QUELLE,
                        help="librechat.yaml (Vorgabe: Produktionsordner)")
    args = parser.parse_args()
    quelle = args.quelle.read_text(encoding="utf-8")
    laufzeit, model_specs = pruefen(quelle, args.quelle.parent / "arbeitsprompt-website-entwicklung.txt")
    print(f"LibreChat-Konfiguration gueltig: {len(MODELLE)} normale Vorgaben fuer alle, "
          "Endpunkt \"Qwen Zuhause\"; Entwicklungs-Vorgaben nur fuer " + ", ".join(ENTWICKLER) + ".")
    if args.pruefen:
        return
    ziel = RUNTIME / "librechat.yaml"
    vorher = ziel.read_bytes()
    sicherung = HOME / ".config/blueprinthub" / f"drei-modelle-vorher-{time.time_ns()}"
    sicherung.mkdir(mode=0o700)
    (sicherung / "librechat.yaml").write_bytes(vorher)
    (sicherung / "librechat.yaml").chmod(0o600)
    alte_freigaben = freigeben(model_specs)
    (sicherung / "freigaben.json").write_text(json.dumps(alte_freigaben, default=str))
    (sicherung / "freigaben.json").chmod(0o600)
    try:
        speichern(ziel, laufzeit.encode())
        neustart()
        sicht = wirksam_pruefen()
    except (OSError, RuntimeError, subprocess.SubprocessError):
        speichern(ziel, vorher)
        freigeben(wiederherstellen=alte_freigaben)
        neustart()
        raise
    for name, specs in sicht.items():
        print(f"  {name}: {', '.join(specs)}")
    print(f"{len(MODELLE)} Modelle in LibreChat aktiv; Sicherung der alten Einstellungen: {sicherung}")


if __name__ == "__main__":
    main()
