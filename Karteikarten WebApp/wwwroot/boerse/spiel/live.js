'use strict';
/* Börsenspiel – Reiter „Live“ (Services/Boerse/BoersenMeister.cs): zeigt den besten bisher gefundenen Rechenstrang (den Meister)
   und das Duell, das gerade um seinen Platz läuft. Gerechnet wird auf dem Server bis zum Abbrechen; die Seite darf zu sein. */
(() => {
  const ziel = () => $('#v-live');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const dauer = s => { s = Math.max(0, Math.round(s)); return s < 3600 ? `${Math.floor(s / 60)} min ${s % 60} s` : `${Math.floor(s / 3600)} h ${Math.floor(s / 60) % 60} min`; };
  let st = null, uhr = null, offen = false, holt = false, indizes = [];
  const wahl = { liste: 'alle', takt: 'wechsel', instanzen: '20' };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-live') || '{}')); } catch { /* Vorgaben */ }

  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-li="${id}">${werte.map(([w, t]) =>
    `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;

  function kopf() {
    const l = st.lauf;
    if (l?.aktiv) return `<div class="panel"><div class="panel-head"><h2><i class="li-punkt"></i>Live</h2>
        <span class="muted">läuft seit ${dauer(st.jetzt - l.beginn)} · ${esc(l.listenName)} · ${l.instanzen} Instanzen</span></div>
      ${st.warten > 0 ? '<p class="muted">Der Kursdienst bremst. Bis dahin geht es mit den Kursen weiter, die schon da sind.</p>' : ''}
      <div class="btns"><button type="button" class="btn ghost" id="liStopp">Abbrechen</button></div></div>`;
    const nebenbei = st.arenen.some(a => a.laufend.length);
    return `<div class="panel"><div class="panel-head"><h2>Live</h2><span class="muted">${nebenbei ? 'Der Marathon rechnet gerade Duelle mit' : 'steht still'}</span></div>
      <p class="muted">Der Server sucht laufend die beste Einstellung, bis du abbrichst. Der <b>Meister</b> ist die beste bisher. Ein <b>Herausforderer</b>
        ändert daran etwas und rechnet dieselben Aktien. Nur wer klar besser ist, wird neuer Meister.</p>
      <div class="ma-felder">${feld('liste', 'Aktien', [['alle', 'Alle Indizes gemischt'], ...indizes.filter(i => i.anzahl >= 80).map(i => [i.id, `${i.name} – ${i.anzahl}`])])}
        ${feld('takt', 'Takt', [['wechsel', '12 Stunden und 1 Tag im Wechsel'], ['4h', '4 Stunden'], ['12h', '12 Stunden'], ['1d', '1 Tag'], ['2d', '2 Tage'], ['1wk', '1 Woche']])}
        ${feld('instanzen', 'Instanzen', [['20', 'Voll: 20'], ['10', 'Halb: 10'], ['4', 'Wenig: 4']])}</div>
      <div class="btns"><button type="button" class="btn primary" id="liStart"${st.fremd ? ' disabled' : ''}>Live starten</button>
        ${st.arenen.length && !nebenbei ? '<button type="button" class="btn ghost" id="liLeer">Von vorn beginnen</button>' : ''}</div>
      ${st.fremd ? '<p class="muted">Gerade läuft der Live-Modus eines anderen Spielers.</p>' : ''}</div>`;
  }

  const strang = (teile, titel) => `<div class="li-strang" aria-label="${titel}">${teile.map(t => `<div class="${t.neu ? 'neu' : ''}"><small>${esc(t.name)}</small><b>${esc(t.wert)}</b></div>`).join('')}</div>`;
  const aenderung = teile => teile.filter(t => t.neu).map(t => `${esc(t.name)}: ${esc(t.vorher)} → <b>${esc(t.wert)}</b>`).join('<br>') || 'Ausgangseinstellung';

  function arena(a) {
    const d = a.duell, m = a.abstand;
    // Wie weit der Vorsprung auf dem Weg zum Titel ist: 100 % heißt, er ist dreimal so groß wie seine Unsicherheit.
    const weg = d && d.endkampf && d.fehler > 0 ? Math.max(0, Math.min(100, 100 * d.vorsprung / (st.grenze * d.fehler))) : 0;
    return `<div class="panel"><div class="panel-head"><h2>Bester Rechenstrang – ${esc(a.taktName)}</h2>
        <span class="muted">${a.titel ? `Meister seit ${dt(a.seit)} · ${nf(0).format(a.titel)}. Titelwechsel` : 'noch die Ausgangseinstellung'}</span></div>
      ${strang(a.meister, 'Meister')}
      <div class="cards ma-karten">
        <div class="card"><div class="l">Abstand zum Halten</div><div class="v ${klasse(m.mittel)}">${m.zahl ? proz(m.mittel) : '–'}</div><div class="s muted">${m.zahl > 1 ? `± ${nf(1, 1).format(2 * m.fehler)}, ` : ''}${nf(0).format(m.zahl)} Rechnungen</div></div>
        <div class="card"><div class="l">Besser als Halten</div><div class="v">${m.zahl ? `${nf(0).format(m.besser)} %` : '–'}</div></div>
        <div class="card"><div class="l">Duelle</div><div class="v">${nf(0).format(a.duelle)}</div><div class="s muted">${nf(0).format(a.siege)} gewonnen</div></div>
        <div class="card"><div class="l">Aktien gerechnet</div><div class="v">${nf(0).format(a.gesamt)}</div></div></div>
      ${d ? `<h3>Herausforderer Nr. ${nf(0).format(d.nr)} · ${d.endkampf ? 'Endkampf' : 'Vorkampf'}</h3>
        ${strang(d.gegner, 'Herausforderer')}
        <p>${d.paare} von ${d.ziel} Aktien · Vorsprung <b class="${klasse(d.vorsprung)}">${d.paare ? proz(d.vorsprung) : '–'}</b>${d.fehler ? ` <span class="muted">± ${nf(1, 1).format(2 * d.fehler)}</span>` : ''}</p>
        <div class="ma-balken" title="Fortschritt"><i style="width:${100 * d.paare / d.ziel}%"></i></div>
        <small class="muted">${d.endkampf ? `Auf dem Weg zum Titel: ${nf(0).format(weg)} %. Entschieden wird nach 60, 100 oder 150 Aktien.` : `Nach ${st.vorkampf} Aktien geht es bei einem Vorsprung in den Endkampf mit anderen Aktien.`}</small>` : ''}
      ${a.laufend.length ? `<p class="li-jetzt"><span class="muted">Rechnet gerade:</span> ${a.laufend.map(x => `<span title="seit ${dauer(st.jetzt - x.seit)}">${esc(x.name || x.symbol)}</span>`).join('')}</p>` : ''}
      ${a.letzte.length ? `<details data-li-auf="${esc(a.takt)}-l"><summary>Letzte Aktien</summary><div class="table-wrap"><table class="tbl"><tr><th>Wertpapier</th><th class="r">Meister</th><th class="r">Herausforderer</th><th class="r">Nur halten</th></tr>
        ${a.letzte.map(x => `<tr><td>${kursLink(x.symbol, x.name)}</td><td class="r ${klasse(x.meister)}">${proz(x.meister)}</td><td class="r ${klasse(x.gegner)}">${proz(x.gegner)}</td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td></tr>`).join('')}</table></div></details>` : ''}
      ${a.verlauf.length ? `<details data-li-auf="${esc(a.takt)}-v"><summary>Bisherige Duelle</summary><div class="table-wrap"><table class="tbl"><tr><th>Nr.</th><th>Was anders war</th><th class="r">Aktien</th><th class="r">Vorsprung</th><th>Ergebnis</th></tr>
        ${a.verlauf.map(x => `<tr><td>${x.nr}</td><td style="white-space:normal">${aenderung(x.gegner)}</td><td class="r">${x.paare}</td><td class="r ${klasse(x.vorsprung)}">${proz(x.vorsprung)} <span class="muted">± ${nf(1, 1).format(2 * x.fehler)}</span></td>
          <td>${x.sieg ? '<b class="pos">neuer Meister</b>' : x.endkampf ? 'im Endkampf verloren' : 'im Vorkampf verloren'}</td></tr>`).join('')}</table></div></details>` : ''}</div>`;
  }

  function zeichnen() {
    if (!st) { ziel().innerHTML = '<div class="panel"><p class="muted">Lädt …</p></div>'; return; }
    const auf = new Set([...ziel().querySelectorAll('details[open]')].map(x => x.dataset.liAuf));
    ziel().innerHTML = `${kopf()}${st.arenen.map(arena).join('')}${st.arenen.length ? `<p class="hint">Der Abstand zum Halten zählt nur Rechnungen nach dem Titelgewinn. Ist er im Minus,
      ist der Meister zwar die beste gefundene Einstellung, Halten war aber trotzdem besser. Bei Stunden-Takten kommen alle Kurse aus denselben zwei Jahren, das kann in Zukunft anders aussehen.</p>` : ''}`;
    ziel().querySelectorAll('details').forEach(x => { x.open = auf.has(x.dataset.liAuf); });
    ziel().querySelectorAll('[data-li]').forEach(s => s.onchange = () => {
      wahl[s.dataset.li] = s.value;
      try { localStorage.setItem('bh-live', JSON.stringify(wahl)); } catch { /* voll */ }
    });
    const tun = (id, was) => { const b = $('#' + id); if (b) b.onclick = async () => { b.disabled = true; try { await was(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(); }; };
    tun('liStart', () => api.post('/api/live/starten', { liste: wahl.liste, takt: wahl.takt, instanzen: +wahl.instanzen }));
    tun('liStopp', async () => { if (await fragen('Den Live-Modus abbrechen? Meister und Duelle bleiben erhalten.')) await api.post('/api/live/stoppen', {}); });
    tun('liLeer', async () => { if (await fragen('Meister und alle Duelle vergessen und von vorn beginnen?')) await api.post('/api/live/leeren', {}); });
  }

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      if (!indizes.length) indizes = (await api.get('/api/agent/reihe/indizes')).indizes || [];
      st = await api.get('/api/live/stand');
      if (offen && !ziel().contains(document.activeElement?.closest('select'))) zeichnen();
    } catch { /* Neustart oder Aussetzer: beim nächsten Mal wieder */ }
    finally { holt = false; }
  }

  window.liveAnzeigen = v => {
    const reiter = $('#tabs [data-view=live]');
    if (!reiter || !kann('live') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'live';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 2000); }
  };
})();
