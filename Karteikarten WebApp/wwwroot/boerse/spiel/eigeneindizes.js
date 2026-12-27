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

  async function fenster() {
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
    liste();
  }
  function geaendert() { try { localStorage.setItem(SCHLUESSEL, String(Date.now())); } catch { /* voll */ } melden(); }

  document.addEventListener('click', e => { if (e.target.closest?.('[data-eigene-indizes]')) { e.preventDefault(); fenster(); } });
  return { holen, beiAenderung: f => hoerer.push(f), knopf: () => (kann('eigeneindizes') ? '<button type="button" class="btn ghost small" data-eigene-indizes>Eigene Indizes …</button>' : '') };
})();
