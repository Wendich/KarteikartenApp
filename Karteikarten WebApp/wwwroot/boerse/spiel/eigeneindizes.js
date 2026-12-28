'use strict';
/* Börsenspiel – eigene Indizes (Services/Boerse/BoersenIndizes.cs): ein Fenster zum Zusammenstellen, erreichbar überall, wo ein Index gewählt wird.
   Jede Seite setzt eigeneIndizes.knopf() neben ihre Auswahl und lädt sie bei eigeneIndizes.beiAenderung neu. */
window.eigeneIndizes = (() => {
  const hoerer = [], SCHLUESSEL = 'bh-indizes';
  let daten = null;
  const melden = () => { daten = null; hoerer.forEach(f => f()); };
  // Das Tiefentraining liegt in einem eigenen Rahmen, dort kommt die Änderung über den gemeinsamen Speicher an.
  window.addEventListener('storage', e => { if (e.key === SCHLUESSEL) melden(); });
  const holen = async () => (daten ??= kann('eigeneindizes') ? await api.get('/api/indizes/eigene') : { krypto: [], eigene: [] });

  /// vorlage = { name, werte }: gleich mit einem neuen, schon gefüllten Index aufmachen
  async function fenster(vorlage) {
    const d = document.createElement('dialog');
    d.className = 'rueckfrage eigen-index';
    d.setAttribute('aria-label', 'Eigene Indizes');
    d.addEventListener('keydown', e => { if (e.key === 'Escape') e.stopPropagation(); });
    d.addEventListener('close', () => d.remove());
    document.body.appendChild(d);
    d.showModal();
    const $d = s => d.querySelector(s);
    const fehler = e => toast('Das hat nicht geklappt', e.message, 'err');

    async function liste() {
      d.innerHTML = '<p class="muted">Lädt …</p>';
      let x;
      try { x = await holen(); } catch (e) { d.innerHTML = `<p class="neg">${esc(e.message)}</p>`; x = { eigene: [] }; }
      d.innerHTML = `<h2>Eigene Indizes</h2>
        <p class="muted">Stell dir eine Liste aus Aktien, Fonds oder Krypto zusammen. Sie steht danach in jeder Index-Auswahl.</p>
        ${x.eigene.map((i, n) => `<div class="ei-zeile"><div><b>${esc(i.name)}</b><br><small class="muted">${i.werte.length} Werte: ${esc(i.werte.slice(0, 4).map(w => w[1]).join(', '))}${i.werte.length > 4 ? ' …' : ''}</small></div>
          <button type="button" class="btn ghost small" data-auf="${n}">Bearbeiten</button><button type="button" class="btn ghost small" data-weg="${n}">Löschen</button></div>`).join('') || '<p>Du hast noch keinen.</p>'}
        <div class="btns"><button type="button" class="btn ghost" data-zu>Schließen</button><button type="button" class="btn primary" data-neu>Neuer Index</button></div>`;
      $d('[data-zu]').onclick = () => d.close();
      $d('[data-neu]').onclick = () => bearbeiten({ id: '', name: '', werte: [] });
      d.querySelectorAll('[data-auf]').forEach(b => b.onclick = () => bearbeiten(x.eigene[+b.dataset.auf]));
      d.querySelectorAll('[data-weg]').forEach(b => b.onclick = async () => {
        const i = x.eigene[+b.dataset.weg];
        if (!await fragen(`Den Index „${i.name}“ löschen? Ergebnisse bleiben erhalten.`)) return;
        try { await api.post('/api/indizes/loeschen', { id: i.id }); geaendert(); } catch (e) { fehler(e); }
        liste();
      });
    }

    function bearbeiten(index) {
      const werte = index.werte.map(w => [...w]);
      let nr = 0, uhr = null;
      d.innerHTML = `<h2>${index.id ? 'Index bearbeiten' : 'Neuer Index'}</h2>
        <label class="field"><span>Name</span><input id="eiName" maxlength="60" autocomplete="off" value="${esc(index.name)}" placeholder="Zum Beispiel Rüstung"></label>
        <label class="field ei-suche"><span>Hinzufügen</span><input id="eiSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel, oder mehrere Kürzel mit Komma"></label>
        <div id="eiTreffer" class="ei-treffer"></div>
        <label class="field"><span>Oder eine fertige Liste übernehmen</span><select id="eiVorlage"><option value="">Liste wählen …</option></select></label>
        <div class="ei-werte" id="eiWerte"></div>
        <div class="btns"><button type="button" class="btn ghost" data-zurueck>Zurück</button><button type="button" class="btn primary" data-sichern>Speichern</button></div>`;
      const zeigen = () => {
        $d('#eiWerte').innerHTML = `<small class="muted">${werte.length} Werte${werte.length ? ', antippen zum Entfernen' : ''}</small><div>${werte.map((w, i) => `<button type="button" class="btn ghost small" data-raus="${i}" title="${esc(w[0])}" aria-label="${esc(w[1])} entfernen">${esc(w[1])} ✕</button>`).join('')}</div>`;
        d.querySelectorAll('[data-raus]').forEach(b => b.onclick = () => { werte.splice(+b.dataset.raus, 1); zeigen(); });
      };
      const dazu = (s, n) => { if (werte.some(w => w[0] === s)) return false; werte.push([s, n || s]); return true; };
      const suche = async q => { const r = await api.get('/api/search?q=' + encodeURIComponent(q)); return Array.isArray(r) ? r : r.items || r.results || []; };
      $d('#eiSuche').oninput = e => {
        clearTimeout(uhr);
        const q = e.target.value.trim(), meine = ++nr, ziel = $d('#eiTreffer');
        if (q.length < 2) { ziel.innerHTML = ''; return; }
        if (/[,;\n]/.test(q)) {
          ziel.innerHTML = '<button type="button" class="btn ghost small">Diese Kürzel hinzufügen</button>';
          ziel.firstChild.onclick = async ev => {
            ev.target.disabled = true; ev.target.textContent = 'Prüft …';
            const fehlt = [];
            for (const k of [...new Set(q.toUpperCase().split(/[,;\s]+/).filter(Boolean))].slice(0, 100)) {
              try { const t = (await suche(k)).find(x => x.symbol.toUpperCase() === k); if (t) dazu(t.symbol, t.name); else fehlt.push(k); } catch { fehlt.push(k); }
            }
            if (!d.isConnected || !$d('#eiSuche')) return;
            $d('#eiSuche').value = fehlt.join(', '); ziel.innerHTML = fehlt.length ? `<small class="neg">Nicht gefunden: ${esc(fehlt.join(', '))}</small>` : '';
            zeigen();
          };
          return;
        }
        uhr = setTimeout(async () => {
          try {
            const r = await suche(q);
            if (meine !== nr || !ziel.isConnected) return;
            ziel.innerHTML = r.slice(0, 8).map((x, i) => `<button type="button" class="btn ghost small" data-t="${i}">＋ ${esc(x.name || x.symbol)} <small class="muted">${esc(x.symbol)}</small></button>`).join('') || '<small class="muted">Nichts gefunden</small>';
            ziel.querySelectorAll('[data-t]').forEach(b => b.onclick = () => { const x = r[+b.dataset.t]; dazu(x.symbol, x.name); b.disabled = true; zeigen(); });
          } catch (e2) { if (meine === nr && ziel.isConnected) ziel.innerHTML = `<small class="neg">${esc(e2.message)}</small>`; }
        }, 250);
      };
      (async () => {
        try {
          const [x, gross] = await Promise.all([holen(), fetch('indizes.json').then(r => r.json())]);
          const alle = [...x.krypto, ...gross.indizes], wahl = $d('#eiVorlage');
          if (!wahl) return;
          alle.forEach((i, n) => wahl.add(new Option(`${i.name} (${i.werte.length})`, n)));
          wahl.onchange = () => { if (wahl.value === '') return; alle[+wahl.value].werte.forEach(w => dazu(w[0], w[1])); wahl.value = ''; zeigen(); };
        } catch { /* dann ohne Vorlagen */ }
      })();
      $d('[data-zurueck]').onclick = liste;
      $d('[data-sichern]').onclick = async e => {
        e.target.disabled = true;
        try {
          const r = await api.post('/api/indizes/speichern', { id: index.id, name: $d('#eiName').value, werte });
          geaendert(); toast(`„${r.name}“ gespeichert`, 'Er steht jetzt in jeder Index-Auswahl.', 'ok'); liste();
        } catch (x) { fehler(x); e.target.disabled = false; }
      };
      zeigen(); $d('#eiName').focus();
    }
    if (vorlage) bearbeiten({ id: '', ...vorlage }); else liste();
  }
  function geaendert() { try { localStorage.setItem(SCHLUESSEL, String(Date.now())); } catch { /* voll */ } melden(); }

  document.addEventListener('click', e => { if (e.target.closest?.('[data-eigene-indizes]')) { e.preventDefault(); fenster(); } });
  return { holen, geaendert, neu: (name, werte) => fenster({ name, werte }), beiAenderung: f => hoerer.push(f), knopf: () => (kann('eigeneindizes') ? '<button type="button" class="btn ghost small" data-eigene-indizes>Eigene Indizes …</button>' : '') };
})();

/* Aus einem Verlauf mehrere Aktien übernehmen: anhaken oder „die obersten 5“ der gezeigten Reihenfolge, dann als Index oder als Fonds.
   Ein Index ist nur die Liste der Aktien. Ein Fonds nimmt die gefundenen Regeln jeder Aktie mit (BoersenSpielFonds.FondsZusammenAsync).
   Eintrag: { s: Kürzel, n: Name, f?: { weg, d } oder { daten } }. f sagt, woher die Regeln kommen; ohne f geht nur ein Index. */
window.papierWahl = (() => {
  const gewaehlt = new Map(), reihen = new Map(), MAX_FONDS = 20;
  let baut = false;
  const wahl = b => { if (!gewaehlt.has(b)) gewaehlt.set(b, new Map()); return gewaehlt.get(b); };
  const geht = () => kann('eigeneindizes'), fondsGeht = () => kann('papierwahl');
  /// Jede Aktie nur einmal, die obere Zeile bleibt
  const einmal = l => [...new Map(l.slice().reverse().map(x => [x.s, x])).values()].reverse();
  const anzahl = b => { try { return Math.max(1, +(JSON.parse(localStorage.getItem('bh-papierwahl')) || {})[b] || 5); } catch { return 5; } };

  const kasten = (b, e) => (geht() ? `<input type="checkbox" class="pw-haken" data-pw="${b}" data-pw-e="${esc(JSON.stringify(e))}" aria-label="${esc(e.n || e.s)} auswählen"${wahl(b).has(JSON.stringify(e)) ? ' checked' : ''}>` : '');
  /// Neben die Sortierknöpfe. reihe = alle gezeigten Zeilen in der gezeigten Reihenfolge. formular(Einträge) gibt es nur, wo „Ins Formular“ Sinn hat.
  /// fonds: true, oder eine Funktion, die zu einem Eintrag die Fonds-Daten holt (statt f)
  function oberste(b, titel, reihe, fonds, formular) {
    const l = einmal(reihe);
    reihen.set(b, { titel, l, formular, holen: typeof fonds === 'function' ? fonds : null });
    if (!geht() || !l.length) return '';
    return `<span class="pw-oberste">Die obersten <input type="number" inputmode="numeric" min="1" max="${l.length}" value="${Math.min(l.length, anzahl(b))}" data-pw-zahl="${b}" aria-label="Wie viele Aktien von oben">
      <button type="button" class="btn small" data-pw-oben="index" data-pw-b="${b}">als Index anlegen</button>${fonds && fondsGeht() ? `<button type="button" class="btn ghost small" data-pw-oben="fonds" data-pw-b="${b}">als Fonds</button>` : ''}${formular ? `<button type="button" class="btn ghost small" data-pw-oben="formular" data-pw-b="${b}">ins Formular</button>` : ''}</span>`;
  }
  function leisteInnen(b, titel, fonds) {
    const n = einmal([...wahl(b).values()]).length;
    return n ? `<b>${n === 1 ? '1 Aktie' : `${n} Aktien`} gewählt</b><button type="button" class="btn small" data-pw-tun="index">Als Index anlegen</button>${fonds && fondsGeht() ? '<button type="button" class="btn ghost small" data-pw-tun="fonds">Als Fonds</button>' : ''}${reihen.get(b)?.formular ? '<button type="button" class="btn ghost small" data-pw-tun="formular">Ins Formular</button>' : ''}
      <button type="button" class="btn ghost small" data-pw-tun="weg">Auswahl aufheben</button>` : '<span class="muted">Oder hake einzelne Zeilen an.</span>';
  }
  const leiste = (b, titel, fonds) => (geht() ? `<div class="btns links pw-leiste" data-pw-leiste="${b}" data-pw-titel="${esc(titel)}"${fonds ? ' data-pw-fonds' : ''}>${leisteInnen(b, titel, fonds)}</div>` : '');
  const leisteNeu = b => document.querySelectorAll(`[data-pw-leiste="${b}"]`).forEach(e => { e.innerHTML = leisteInnen(b, e.dataset.pwTitel, 'pwFonds' in e.dataset); });

  const name = (titel, l) => `${titel}, ${l.length} ${l.length === 1 ? 'Aktie' : 'Aktien'}, ${new Date().toLocaleString('de-DE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })}`.slice(-60);
  const alsIndex = (l, titel) => { const x = einmal(l); window.eigeneIndizes.neu(name(titel, x), x.map(e => [e.s, e.n || e.s])); };
  /// Holt die Regeln der Ergebnisse und legt den Fonds an. Gibt { name, ohne, ersetzt } zurück.
  async function fondsBauen(l, stand, holen) {
    const x = einmal(l), mit = x.filter(e => holen || e.f), ohne = x.filter(e => !holen && !e.f).map(e => e.n || e.s), teile = [], ersetzt = [], ja = [], nein = [];
    if (mit.length > MAX_FONDS) throw new Error(`Ein Fonds fasst höchstens ${MAX_FONDS} Aktien, gewählt sind ${mit.length}.`);
    for (const [i, e] of mit.entries()) {
      stand?.(`${i + 1} von ${mit.length}: ${e.n || e.s}`);
      try {
        const r = holen ? { fonds: await holen(e) } : e.f.daten ? { fonds: e.f.daten } : await api.post(e.f.weg, { ...e.f.d, nurRegeln: 1 });
        if (!r.fonds?.papiere) throw new Error('Keine Regeln');
        teile.push(r.fonds);
        if (r.ersetzt) ersetzt.push(e.n || e.s);
        if (r.bestaetigt != null) (r.bestaetigt ? ja : nein).push(e.n || e.s);
      } catch (f) { ohne.push(`${e.n || e.s} (${f.message})`); }
    }
    if (!teile.length) throw new Error(`Zu diesen Ergebnissen sind keine Regeln gespeichert: ${ohne.join(', ')}. Als Index gehen sie.`);
    const f = await api.post('/api/agent/fonds/zusammen', { teile, notiz: `Zusammengestellt aus ${teile.length} einzelnen Ergebnissen, jede Aktie behält ihre eigenen Regeln. Die Zahlen sind der Durchschnitt; beim größten Rückschlag zählt die schlechteste Aktie. Nachträglich ausgesucht, da ist Glück dabei.${ja.length + nein.length ? ` ${zweitText(ja, nein)}` : ''}` });
    await refresh();
    try { if (window.parent !== window) await window.parent.refresh?.(); } catch { /* fremder Rahmen */ }
    return { name: f.name, zahl: teile.length, ohne, ersetzt, ja, nein };
  }
  /// Ergebnis der zweiten Prüfung über die letzten 2 Monate (Marathon und Massentest)
  const zweitText = (ja, nein) => `Zweite Prüfung: ${ja.length} von ${ja.length + nein.length} bestätigt.${nein.length ? ` Nicht bestätigt: ${nein.join(', ')}.` : ''}`;
  const fondsText = r => [`${r.zahl} ${r.zahl === 1 ? 'Aktie' : 'Aktien'}, zu finden unter „Eigene Fonds“. Gekauft wurde noch nichts.`, r.ja?.length || r.nein?.length ? zweitText(r.ja, r.nein) : '',
    r.ersetzt.length ? `Ohne KI übernommen, weil Agenten sie nicht haben: ${r.ersetzt.join(', ')}.` : '', r.ohne.length ? `Nicht dabei: ${r.ohne.join(', ')}.` : ''].filter(Boolean).join(' ');
  async function alsFonds(l, holen) {
    if (baut) { toast('Einen Moment', 'Es wird schon ein Fonds zusammengestellt.', 'err'); return; }
    baut = true;
    toast('Fonds wird zusammengestellt', 'Fehlen Regeln, werden sie nachgerechnet. Das dauert je Aktie bis zu einer Minute.', 'ok');
    try { const r = await fondsBauen(l, null, holen); toast(`${r.name} angelegt`, fondsText(r), 'ok'); }
    catch (e) { toast('Nicht angelegt', e.message, 'err'); }
    finally { baut = false; }
  }
  const tun = (was, l, titel, { formular, holen } = {}) => (was === 'index' ? alsIndex(l, titel) : was === 'formular' ? formular?.(einmal(l)) : alsFonds(l, holen));
  const leeren = b => wahl(b).clear();

  document.addEventListener('change', e => {
    const d = e.target.dataset;
    if (d?.pw) { const w = wahl(d.pw); if (e.target.checked) w.set(d.pwE, JSON.parse(d.pwE)); else w.delete(d.pwE); leisteNeu(d.pw); }
    else if (d?.pwZahl) { try { localStorage.setItem('bh-papierwahl', JSON.stringify({ ...JSON.parse(localStorage.getItem('bh-papierwahl') || '{}'), [d.pwZahl]: +e.target.value || 5 })); } catch { /* voll */ } }
  });
  document.addEventListener('click', e => {
    const b = e.target.closest?.('[data-pw-oben], [data-pw-tun]');
    if (!b) return;
    if (b.dataset.pwOben) {
      const r = reihen.get(b.dataset.pwB), n = Math.floor(+b.parentElement.querySelector('[data-pw-zahl]').value);
      if (!(n >= 1)) { toast('Wie viele?', 'Gib eine Zahl ab 1 ein.', 'err'); return; }
      tun(b.dataset.pwOben, r.l.slice(0, n), `${r.titel}, oberste`, r);
      return;
    }
    const kopf = b.closest('[data-pw-leiste]'), id = kopf.dataset.pwLeiste;
    if (b.dataset.pwTun !== 'weg') { tun(b.dataset.pwTun, [...wahl(id).values()], kopf.dataset.pwTitel, reihen.get(id)); return; }
    wahl(id).clear();
    document.querySelectorAll(`[data-pw="${id}"]`).forEach(x => { x.checked = false; });
    leisteNeu(id);
  });
  return { kasten, oberste, leiste, leeren, einmal, alsIndex, alsFonds, fondsBauen, fondsText };
})();
