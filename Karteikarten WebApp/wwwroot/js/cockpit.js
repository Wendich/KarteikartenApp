'use strict';
/* Master-Cockpit (Pages/Statistik/Cockpit.cshtml, Services/Cockpit.cs): holt alle drei Sekunden den Stand, solange die Seite sichtbar ist. */
(() => {
  const TAKT = 3000, $ = id => document.getElementById(id);
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const zahl = (x, n = 0) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: n, maximumFractionDigits: n }).format(x);
  const dauer = s => (s < 60 ? `${Math.max(0, Math.round(s))} s` : s < 3600 ? `${Math.floor(s / 60)} Min` : s < 172800 ? `${Math.floor(s / 3600)} Std ${Math.floor(s % 3600 / 60)} Min` : `${Math.floor(s / 86400)} Tage`);
  const vor = s => (s < 60 ? 'gerade eben' : `vor ${dauer(s)}`);
  const balken = (p, name) => `<div class="progress" style="height:8px" role="progressbar" aria-label="${esc(name)}" aria-valuenow="${Math.round(p)}" aria-valuemin="0" aria-valuemax="100"><div class="progress-bar" style="width:${Math.max(0, Math.min(100, p))}%"></div></div>`;
  const ART = { laeuft: ['läuft', 'text-bg-success'], wartet: ['wartet', 'text-bg-warning'], pause: ['angehalten', 'text-bg-secondary'] };
  const kachel = (titel, wert, text, p) => `<div class="col-md-4"><div class="card h-100"><div class="card-body"><h2 class="h6 text-muted">${titel}</h2><p class="h4 mb-1">${wert}</p>${p >= 0 ? balken(p, titel) : ''}<p class="small text-muted mt-2 mb-0">${text}</p></div></div></div>`;
  const tabelle = (kopf, zeilen) => `<div class="table-responsive"><table class="table table-sm align-middle"><thead><tr>${kopf.map(x => `<th scope="col">${x}</th>`).join('')}</tr></thead><tbody>${zeilen.join('')}</tbody></table></div>`;

  function zeichnen(d) {
    const r = d.rechner, an = d.zeilen.filter(x => x.zustand === 'laeuft').length, da = d.konten.filter(x => x.aktiv).length;
    $('ck-stand').textContent = `Stand ${new Date(d.jetzt * 1000).toLocaleTimeString('de-DE')}`;
    $('ck-karten').innerHTML = kachel('Gerade', `${an} ${an === 1 ? 'Arbeit läuft' : 'Arbeiten laufen'}`, `${da} ${da === 1 ? 'Konto' : 'Konten'} in den letzten 5 Minuten aktiv`, -1)
      + (r ? kachel('Prozessor und Speicher', `${zahl(r.prozent)} % ausgelastet`, `Last ${zahl(r.last, 1)} auf ${r.kerne} Kernen. Arbeitsspeicher: ${zahl(r.speicher)} von ${zahl(r.gesamt)} GB belegt. Website läuft seit ${dauer(d.jetzt - r.laeuftSeit)}.`, r.prozent) : '')
      + kachel('Grafikkarte', `${esc(d.karte.symbol)} ${esc(d.karte.titel)}`, `${esc(d.karte.text)} ${esc(d.karte.vramText)}`, d.karte.vramProzent);
    $('ck-laeuft').innerHTML = !d.zeilen.length ? '<p class="text-muted mb-0">Gerade läuft nichts.</p>' : tabelle(['Was', 'Nutzer', 'Zustand', 'Stand', 'Seit'], d.zeilen.map(x => `<tr><td><b>${esc(x.symbol)} ${esc(x.titel)}</b></td><td>${esc(x.benutzer)}</td><td><span class="badge ${ART[x.zustand][1]}">${ART[x.zustand][0]}</span></td><td style="min-width:240px">${esc(x.text)}${x.prozent >= 0 ? `<div class="d-flex align-items-center gap-2"><div class="flex-grow-1">${balken(x.prozent, x.titel)}</div><small>${zahl(x.prozent)} %</small></div>` : ''}</td><td class="text-nowrap">${x.seit ? dauer(d.jetzt - x.seit) : '–'}</td></tr>`));
    $('ck-konten').innerHTML = !d.konten.length ? '<p class="text-muted mb-0">Noch niemand seit dem letzten Neustart.</p>' : tabelle(['Nutzer', 'Zuletzt hier', 'Wann', 'Davor'], d.konten.map(x => `<tr><td><b>${esc(x.name)}</b> ${x.aktiv ? '<span class="badge text-bg-success">aktiv</span>' : ''}</td><td>${esc(x.besuche[0].bereich)}</td><td class="text-nowrap">${vor(d.jetzt - x.besuche[0].ts)}</td><td class="small text-muted">${x.besuche.slice(1).map(b => `${esc(b.bereich)} (${vor(d.jetzt - b.ts)})`).join(', ') || '–'}</td></tr>`));
    $('ck-modell').innerHTML = !d.modell.length ? '<p class="text-muted">In den letzten 24 Stunden niemand.</p>' : tabelle(['Wann', 'Nutzer', 'Funktion', 'Dauer'], d.modell.map(x => `<tr><td class="text-nowrap">${vor(d.jetzt - x.ts)}</td><td>${esc(x.benutzer)}</td><td>${esc(x.dienst)}${x.erfolg ? '' : ' <span class="badge text-bg-danger">Fehler</span>'}</td><td class="text-nowrap">${zahl(x.sekunden, 1)} s</td></tr>`));
  }

  let uhr = 0, holt = false;
  async function holen() {
    clearTimeout(uhr);
    if (holt || document.hidden) return;
    holt = true;
    try {
      const a = await fetch('?handler=Stand', { credentials: 'same-origin', headers: { Accept: 'application/json' } });
      if (!a.ok || a.redirected) throw new Error(a.redirected ? 'Bitte neu anmelden' : `Fehler ${a.status}`);
      zeichnen(await a.json());
    } catch (e) { $('ck-stand').textContent = `keine Verbindung (${e.message}), nächster Versuch gleich`; }
    finally { holt = false; uhr = setTimeout(holen, TAKT); }
  }
  document.addEventListener('visibilitychange', holen);
  holen();
})();
