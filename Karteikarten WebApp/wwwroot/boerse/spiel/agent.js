'use strict';
/* Börsenspiel – Reiter „KI-Agent“: Sätze schreiben, Vorschläge bestätigen, Tagebuch lesen und den
   Probelauf auf alte Kurse starten.
   Gegenstück zu Services/Boerse/BoersenSpielAgent.cs (Sätze, Motor) und
   Services/Boerse/BoersenSpielProbelauf.cs (Probelauf).
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, qf, pct, cls, dt, inNum, parseNum,
   modal, closeModal, toast, refresh, setView, view, openSymbol, base, cs, fee, nf, signed,
   lineChart, S). */
(() => {
  const ART = { ask: 'Nur vorschlagen', auto: 'Selbst handeln' };
  const LOGFARBE = { buy: 'pos', sell: '', ask: '', skip: 'muted', info: 'muted' };
  const LOGNAME = { buy: 'Kauf', sell: 'Verkauf', ask: 'Vorschlag', skip: 'Übersprungen', info: 'Hinweis' };
  const MASS = {
    tag: 'Tagesveränderung', zeitraum: 'Zeitraum', zuversicht: 'Zuversicht', einstand: 'Einstand', bezug: 'Bezugskurs',
    letzterkauf: 'letzter Kauf', hoch52: '52-Wochen-Hoch', tief52: '52-Wochen-Tief', kurs: 'fester Kurs',
  };

  const quote = a => S.quotes?.[a.symbol] || {};
  const kurs = a => quote(a).priceBase ?? null;
  const einstand = a => (a.heldQty > 1e-9 ? a.heldCost / a.heldQty : null);
  const p2 = x => nf(1, 2).format(x);

  /* „3 Tagen“, „einer Stunde“ – Gegenstück zu BoersenAgentSatz.FensterText */
  function fensterText(sek) {
    if (!sek) return '–';
    const stufen = sek < 3600 ? [60, 'einer Minute', 'Minuten']
      : sek < 86400 ? [3600, 'einer Stunde', 'Stunden']
      : sek < 604800 ? [86400, 'einem Tag', 'Tagen']
      : sek < 2592000 && sek % 604800 === 0 ? [604800, 'einer Woche', 'Wochen']
      : sek < 31536000 && sek % 2592000 === 0 ? [2592000, 'einem Monat', 'Monaten']
      : sek % 31536000 === 0 ? [31536000, 'einem Jahr', 'Jahren']
      : [86400, 'einem Tag', 'Tagen'];
    const n = sek / stufen[0];
    return Math.abs(n - 1) < 1e-9 ? stufen[1] : `${nf(0, 2).format(n)} ${stufen[2]}`;
  }

  /* ───────── Sätze in Kurse umrechnen – genau wie RegelGrund im Server ─────────
     Wichtig: dieselbe Rechnung, damit in der Tabelle steht, was der Agent wirklich prüft. */
  function regelZiel(a, r) {
    const q = quote(a);
    if (r.mass === 'tag') return { art: 'tag', ziel: r.hoch ? r.wert : -r.wert, ist: q.changePct ?? null };
    // Der Zeitraum wird nur auf dem Server gemessen (er braucht die alten Kurse); „stand“ ist der
    // zuletzt gemessene Wert und kommt mit dem Spielstand mit.
    if (r.mass === 'zeitraum') return { art: 'tag', ziel: r.hoch ? r.wert : -r.wert, ist: r.stand ?? null, fenster: r.fenster };
    // Zuversicht: kommt vom Lern-Agenten auf dem Server, liegt immer zwischen 0 und 100.
    if (r.mass === 'zuversicht') return { art: 'zuversicht', ziel: r.wert, ist: a.lernen?.stand ?? null };
    if (r.absolut) return { art: 'kurs', bezug: null, ziel: r.wert };
    const fx = q.fx ?? 1;
    const bezug =
      r.mass === 'einstand' ? einstand(a)
      : r.mass === 'bezug' ? (a.refPrice > 0 ? a.refPrice : null)
      : r.mass === 'letzterkauf' ? (a.heldQty > 1e-9 && a.lastBuyPrice ? a.lastBuyPrice : (a.refPrice > 0 ? a.refPrice : null))
      : r.mass === 'hoch52' ? (q.w52h ? q.w52h * fx : null)
      : r.mass === 'tief52' ? (q.w52l ? q.w52l * fx : null)
      : null;
    return { art: 'kurs', bezug, ziel: bezug ? bezug * (1 + (r.hoch ? r.wert : -r.wert) / 100) : null };
  }

  /* Kann dieser Satz gerade überhaupt greifen? */
  function moeglich(a, r) {
    if (!r.aktiv) return false;
    if (r.side === 'sell' && !(a.heldQty > 1e-9)) return false;
    if (r.side === 'buy' && a.steps >= a.maxSteps) return false;
    const z = regelZiel(a, r);
    if (z.art === 'zuversicht') return a.lernen?.aktiv && z.ist != null;
    return z.art === 'tag' ? z.ist != null : z.ziel != null;
  }

  function faellig(a, r) {
    if (!moeglich(a, r)) return false;
    const z = regelZiel(a, r);
    if (z.art === 'tag' || z.art === 'zuversicht') return r.hoch ? z.ist >= z.ziel : z.ist <= z.ziel;
    const k = kurs(a);
    return k != null && (r.hoch ? k >= z.ziel : k <= z.ziel);
  }

  /* Wie weit ist der Kurs noch von diesem Satz entfernt (in Prozent)? */
  function abstand(a, r) {
    const z = regelZiel(a, r), k = kurs(a);
    if (z.art === 'tag' || z.art === 'zuversicht') return z.ist == null ? null : Math.abs(z.ziel - z.ist);
    if (k == null || z.ziel == null) return null;
    return Math.abs(z.ziel - k) / k * 100;
  }

  /* Eine Zeile „so steht dieser Satz gerade da“ */
  function regelZeile(a, r) {
    const z = regelZiel(a, r);
    const f = faellig(a, r);
    const w = base();
    const spanne = r.mass === 'zeitraum' ? 'in ' + fensterText(r.fenster) : 'am Tag';
    const ziel = z.art === 'zuversicht'
      ? `bei Zuversicht ${r.hoch ? 'über' : 'unter'} ${p2(z.ziel)} %`
      : z.art === 'tag'
        ? `${z.ziel >= 0 ? '+' : '−'}${p2(Math.abs(z.ziel))} % ${spanne}`
        : (z.ziel == null ? 'noch kein Bezug' : px(z.ziel, w));
    const ist = z.ist != null && (z.art === 'tag' || z.art === 'zuversicht')
      ? ` <span class="muted">(jetzt ${z.art === 'zuversicht' ? p2(z.ist) + ' %' : pct(z.ist)})</span>` : '';
    return `<div class="regel ${r.side === 'buy' ? 'kauf' : 'verkauf'}${f ? ' faellig' : ''}${moeglich(a, r) ? '' : ' ruht'}">
      <span class="w">${r.side === 'buy' ? 'Kauft' : 'Verkauft'}</span>
      <b>${esc(ziel)}</b>${ist}
      <span class="muted">${esc(MASS[r.mass] || r.mass)}</span>
      ${r.treffer ? `<span class="muted">· ${r.treffer}×</span>` : ''}
      <div class="satz">„${esc(r.satz)}“</div>
    </div>`;
  }

  /* Was steht als Nächstes an? */
  function naechstes(a) {
    const k = kurs(a);
    if (k == null) return { text: 'Kurs gerade nicht verfügbar', cls: 'muted' };
    if (!a.active) return { text: 'pausiert', cls: 'muted' };
    if (a.openOrders?.length) return { text: 'eigene Order offen – wartet auf die Börsenöffnung', cls: '' };
    if (a.pending?.length) return { text: 'wartet auf deine Entscheidung', cls: '' };
    if (a.art === 'risiko') return a.risikoHinweis ? { text: a.risikoHinweis, cls: 'muted' }
      : { text: a.sollAnteil ? 'Bestand passt – wartet' : 'wird beim nächsten Durchlauf berechnet', cls: 'muted' };
    const regeln = a.art === 'q' ? (a.regeln || []).filter(r => r.side === 'sell') : (a.regeln || []);
    if (a.art === 'q') {
      const akt = a.q?.aktion;
      const notbremse = regeln.find(r => faellig(a, r));
      if (notbremse) return { text: 'Notbremse greift – Verkauf fällig', cls: 'neg' };
      if (!akt) return { text: 'lernt noch', cls: 'muted' };
      if (akt === 'kaufen' && a.steps < a.maxSteps) return { text: 'Q-Lerner will kaufen', cls: 'pos' };
      if (akt === 'verkaufen' && a.heldQty > 1e-9) return { text: 'Q-Lerner will verkaufen', cls: '' };
      return { text: `Q-Lerner hält (${esc(a.q.lage || '')})`, cls: 'muted' };
    }
    const faellige = regeln.filter(r => faellig(a, r));
    if (faellige.length) {
      const r = faellige.find(x => x.side === 'sell') || faellige[0];
      return { text: (r.side === 'sell' ? 'Verkauf fällig' : 'Kauf fällig') + ' – greift beim nächsten Durchlauf', cls: r.side === 'sell' ? 'pos' : 'pos' };
    }
    const offen = regeln.filter(r => moeglich(a, r)).map(r => [r, abstand(a, r)]).filter(x => x[1] != null);
    if (!offen.length) {
      if (a.steps >= a.maxSteps && !(a.heldQty > 1e-9)) return { text: 'alle Stufen gezogen', cls: 'muted' };
      return { text: a.heldQty > 1e-9 ? 'hält und wartet' : 'wartet auf eine Kaufgelegenheit', cls: 'muted' };
    }
    offen.sort((x, y) => x[1] - y[1]);
    const [r, d] = offen[0];
    const z = regelZiel(a, r);
    const ziel = z.art === 'zuversicht' ? `Zuversicht ${r.hoch ? 'über' : 'unter'} ${p2(z.ziel)} %`
      : z.art === 'tag'
        ? `${z.ziel >= 0 ? '+' : '−'}${p2(Math.abs(z.ziel))} % ${r.mass === 'zeitraum' ? 'in ' + fensterText(r.fenster) : 'am Tag'}`
        : px(z.ziel, base());
    return { text: `${r.side === 'buy' ? 'Kauf' : 'Verkauf'} bei ${ziel} – noch ${p2(d)} ${z.art === 'kurs' ? '%' : 'Prozentpunkte'}`, cls: '' };
  }

  /* ───────── Offene Vorschläge ───────── */
  function vorschlaege() {
    const liste = [];
    for (const a of S.agents || []) for (const v of a.pending || []) liste.push([a, v]);
    $('#agentVorschlaegePanel').classList.toggle('hidden', liste.length === 0);
    if (!liste.length) { $('#agentVorschlaege').innerHTML = ''; return; }
    $('#agentVorschlaege').innerHTML = liste.map(([a, v]) => {
      const kauf = v.side === 'buy';
      const rest = Math.max(0, Math.round((v.until - (S.now || 0)) / 60));
      return `<div class="vorschlag" data-a="${esc(a.id)}" data-v="${esc(v.id)}">
        <div class="vorschlag-kopf">
          <span class="seite ${kauf ? 'pos' : 'neg'}">${kauf ? 'Kaufen' : 'Verkaufen'}</span>
          <b>${esc(a.name)}</b> <span class="muted">${esc(a.symbol)}</span>
          <span class="muted">noch ${rest} min gültig</span>
        </div>
        ${v.satz ? `<div class="vorschlag-satz">${a.art === 'risiko' ? esc(v.satz) : `Dein Satz: „${esc(v.satz)}“`}</div>` : ''}
        <div class="vorschlag-text">${esc(v.reason)}</div>
        <div class="vorschlag-zahlen">
          <span>Kurs beim Vorschlag <b>${px(v.price, base())}</b></span>
          <span>Stück <b>${qf(v.qty)}</b></span>
          ${kauf ? `<span>Einsatz <b>${money(v.amount)}</b> <span class="muted">(inkl. ${money(fee(v.amount))} Gebühr)</span></span>`
            : `<span>Anteil <b>${p2(v.anteil ?? 100)} %</b> des eigenen Bestands</span>`}
        </div>
        <div class="btns">
          <button class="btn small ghost" data-act="nein">Verwerfen</button>
          <button class="btn small ${kauf ? 'buy' : 'sell'}" data-act="ja">${kauf ? 'Jetzt kaufen' : 'Jetzt verkaufen'}</button>
        </div>
      </div>`;
    }).join('');
    $$('#agentVorschlaege .vorschlag').forEach(el => el.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
      const ja = b.dataset.act === 'ja';
      if (ja && !await fragen('Diesen Vorschlag jetzt zum aktuellen Kurs ausführen?')) return;
      b.disabled = true;
      try {
        const r = await api.post('/api/agent/vorschlag', { id: el.dataset.a, vorschlag: el.dataset.v, ok: ja });
        toast(ja ? 'Ausgeführt' : 'Verworfen', r.note || '', ja ? 'ok' : '');
        await refresh();
      } catch (e) { b.disabled = false; toast('Fehler', e.message, 'err'); }
    }));
  }

  /* ───────── Tabelle der Agenten ───────── */
  function tabelle() {
    const liste = S.agents || [];
    const w = base();
    $('#agentInfo').textContent = liste.length ? `${liste.length} von 10` : '';
    $('#agentTable').innerHTML = liste.length
      ? `<tr><th>Wertpapier</th><th class="r">Kurs</th><th class="r">Bezug</th><th>Wer entscheidet</th><th class="r">Bestand</th>
         <th class="r">Runden</th><th>Handelsweise</th><th>Nächstes</th><th></th></tr>`
      + liste.map(a => {
        const k = kurs(a), n = naechstes(a), ein = einstand(a);
        return `<tr data-id="${esc(a.id)}" class="${a.active ? '' : 'aus'}">
          <td class="click-sym" data-s="${esc(a.symbol)}" style="cursor:pointer"><div class="name">${esc(a.name)}</div><div class="sub">${esc(a.symbol)}</div></td>
          <td class="r">${k == null ? '–' : px(k, w)}</td>
          <td class="r">${px(a.refPrice, w)}<div class="sub">${dt(a.refAt, false)}</div></td>
          <td class="regeln"><div class="typ-marke">${esc(typInfo(typVon(a)).name)}</div>
            ${a.art === 'risiko' ? `<div class="regel q">
              <span class="w">Zielbestand</span> <b>${a.sollAnteil ? p2(a.sollAnteil) + ' % des Topfes' : 'noch nicht berechnet'}</b>
              <div class="satz">Topf ${money(a.topf)} · höchstens ${p2(a.maxEinbruch)} % Einbruch als Richtgröße${
                a.jahresSchwankung ? ` · Schwankung ${p2(a.jahresSchwankung)} % im Jahr` : ''}</div></div>`
            : a.art === 'q' ? `<div class="regel q">
              <span class="w">Q-Lerner entscheidet</span>
              ${a.q?.aktion ? `<b>jetzt: ${esc(a.q.aktion)}</b>` : '<span class="muted">noch nicht gelernt</span>'}
              ${a.q?.hinweis ? `<span class="neg">${esc(a.q.hinweis)}</span>` : ''}
              <div class="satz">${esc(a.q?.lage || '')}${a.q?.werte ? ` · ${a.q.werte.map(x => nf(2, 3).format(x)).join(' / ')}`
                + ` · ${nf(0).format(a.q.besuche || 0)} Besuche` : ''}</div>
              <div class="satz">${nf(0).format(a.q?.lagen || 0)} Lagen gelernt${a.q?.gelernt ? ', zuletzt ' + dt(a.q.gelernt, false) : ''}</div>
              ${a.takt && a.takt !== '1d'
                ? `<div class="satz">Takt <b>${esc(taktName(a.takt))}</b> – ein Lernschritt ist hier ${
                    esc(taktName(a.takt))}, nicht ein Börsentag. Nachgeschaut wird trotzdem fortlaufend.</div>`
                : ''}
            </div>${(a.regeln || []).filter(r => r.side === 'sell').length ? '<div class="sub muted">Notbremse:</div>' : ''}
            ${(a.regeln || []).filter(r => r.side === 'sell').map(r => regelZeile(a, r)).join('')}`
            : ((a.regeln || []).map(r => regelZeile(a, r)).join('') || '<span class="muted">keine Sätze</span>')}</td>
          <td class="r">${a.heldQty > 1e-9 ? `${qf(a.heldQty)}<div class="sub">Einstand ${px(ein, w)}</div>` : '<span class="muted">leer</span>'}
            ${a.art === 'risiko' ? '' : `<div class="sub">Stufe ${a.steps} von ${a.maxSteps}</div>`}</td>
          <td class="r"><span class="${cls(a.realized)}">${signed(a.realized)}</span><div class="sub">${a.buys} Käufe, ${a.sells} Verkäufe</div></td>
          <td>${esc(ART[a.mode] || a.mode)}${a.art === 'risiko' ? '' : `<div class="sub">${money(a.amount)} je Stufe</div>`}
            ${a.stufenprofil && a.naechsteStufe
              ? `<div class="sub ${a.naechsteStufeWort === 'sehr viel' || a.naechsteStufeWort === 'viel' ? 'pos'
                  : a.naechsteStufeWort === 'wenig' || a.naechsteStufeWort === 'sehr wenig' ? 'neg' : ''}"
                  title="Das Stufenprofil aus dem Kauftraining verteilt dasselbe Geld ungleich über die vier Stufen">
                  nächste Stufe <b>${money(a.naechsteStufe)}</b> – ${esc(a.naechsteStufeWort)}</div>`
              : ''}
            ${a.lernen?.aktiv ? `<div class="sub lern-stand">Zuversicht <b>${a.lernen.stand == null ? '–' : p2(a.lernen.stand) + ' %'}</b>
              ${a.lernen.hinweis ? `<span class="neg">${esc(a.lernen.hinweis)}</span>`
                : `<span class="muted">${nf(0).format(a.lernen.proben || 0)} Proben, Grundrate ${p2(a.lernen.grundrate || 0)} %</span>`}</div>` : ''}</td>
          <td class="${n.cls}">${esc(n.text)}</td>
          <td><div class="acts">
            <button class="btn small ghost" data-act="toggle">${a.active ? 'Pausieren' : 'Fortsetzen'}</button>
            ${a.art === 'risiko' ? '<button class="btn small ghost" data-act="einbruch">Einbruch ändern</button>' : `<button class="btn small ghost" data-act="probe" title="Diesen Agenten vollständig auf alte Kurse anwenden – mit Sätzen, Einsatz, Stufen, Verkaufsanteil und seinem Lerner">Auf alte Kurse loslassen</button>
            <button class="btn small ghost" data-act="pegeln" title="Bezugskurs auf den aktuellen Kurs setzen">Neu einpegeln</button>
            <button class="btn small ghost" data-act="edit">Sätze ändern</button>`}
            <button class="btn small danger" data-act="del">Löschen</button></div></td></tr>`;
      }).join('')
      : `<tr class="empty-row"><td colspan="9">Noch kein Agent. Beim Anlegen wählst du zuerst, welcher der drei
           es sein soll: <b>Satz-Agent</b> (du schreibst die Regeln, zum Beispiel „Kaufen, wenn der Kurs 3 Prozent
           unter dem letzten Kauf liegt“), <b>Q-Lerner</b> (entscheidet selbst, du gibst nur eine Notbremse mit)
           oder <b>Lern-Agent</b> (kauft ab einer Zuversicht, die du festlegst). Danach siehst du nur noch die
           Felder, die zu ihm gehören.</td></tr>`;
    $$('#agentTable td.click-sym').forEach(td => td.onclick = () => openSymbol(td.dataset.s));
    $$('#agentTable tr[data-id]').forEach(tr => {
      const a = liste.find(x => x.id === tr.dataset.id);
      tr.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
        try {
          if (b.dataset.act === 'edit') { agentDialog(a); return; }
          if (b.dataset.act === 'einbruch') {
            const t = await eingeben('Welchen Einbruch hältst du aus? (Prozent des Topfes, 3 bis 80)', inNum(a.maxEinbruch));
            if (t == null) return;
            await api.post('/api/agent', { id: a.id, amount: a.amount, maxSteps: a.maxSteps, mode: a.mode, art: a.art, active: a.active, einbruch: parseNum(t) });
            toast('Einbruch geändert', a.name, 'ok');
            await refresh();
            return;
          }
          if (b.dataset.act === 'probe') { probeUebernehmen(a); return; }
          if (b.dataset.act === 'del') {
            if (!await fragen(`Agent für „${a.name}“ löschen? Gekaufte Stücke bleiben in deinem Depot.`)) return;
            await api.post('/api/agent/loeschen', { id: a.id });
            toast('Agent gelöscht', a.name, 'ok');
          } else if (b.dataset.act === 'pegeln') {
            const r = await api.post('/api/agent/pegeln', { id: a.id });
            toast('Neu eingepegelt', `Bezugskurs ${px(r.refPrice, base())}`, 'ok');
          } else {
            await api.post('/api/agent', { id: a.id, amount: a.amount, maxSteps: a.maxSteps, mode: a.mode, art: a.art, active: !a.active });
            toast(a.active ? 'Agent pausiert' : 'Agent fortgesetzt', a.name, 'ok');
          }
          await refresh();
        } catch (e) { toast('Fehler', e.message, 'err'); }
      });
    });
  }

  /* ───────── Tagebuch ───────── */
  function tagebuch() {
    const zeilen = [];
    for (const a of S.agents || []) for (const l of a.log || []) zeilen.push([a, l]);
    zeilen.sort((x, y) => y[1].ts - x[1].ts);
    $('#agentLogPanel').classList.toggle('hidden', zeilen.length === 0);
    $('#agentLog').innerHTML = zeilen.length
      ? `<tr><th>Zeit</th><th>Wertpapier</th><th>Art</th><th>Was</th></tr>`
      + zeilen.slice(0, 120).map(([a, l]) => `<tr>
          <td>${dt(l.ts)}</td>
          <td><div class="name">${esc(a.name)}</div><div class="sub">${esc(a.symbol)}</div></td>
          <td class="${LOGFARBE[l.kind] || ''}">${esc(LOGNAME[l.kind] || l.kind)}</td>
          <td>${esc(l.text)}</td></tr>`).join('')
      : '';
  }

  /* ───────── Sätze prüfen lassen („So verstehe ich das“) ───────── */
  let pruefLauf = 0;
  async function saetzePruefen(text, ziel) {
    const lauf = ++pruefLauf;
    const zeilen = text.split('\n').map(z => z.trim()).filter(Boolean);
    if (!zeilen.length) { ziel.innerHTML = '<div class="muted">Noch kein Satz geschrieben.</div>'; return []; }
    try {
      const r = await api.post('/api/agent/saetze', { saetze: zeilen });
      if (lauf !== pruefLauf) return [];
      ziel.innerHTML = r.regeln.map(x => x.ok
        ? `<div class="satz-ok"><span class="haken">✓</span><div><b>${esc(x.satz)}</b><div class="muted">${esc(x.klartext)}</div></div></div>`
        : `<div class="satz-fehler"><span class="haken">✗</span><div><b>${esc(x.satz)}</b><div class="neg">${esc(x.fehler)}</div></div></div>`).join('')
        + (r.hinweis ? `<div class="muted" style="margin-top:6px">${esc(r.hinweis)}</div>` : '');
      return r.regeln;
    } catch (e) {
      if (lauf !== pruefLauf) return [];
      ziel.innerHTML = `<div class="neg">${esc(e.message)}</div>`;
      return [];
    }
  }

  const BEISPIELE = [
    'Wenn der Kurs aktuell über 5 Prozent plus steht, verkaufen',
    'Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt',
    'Verkaufen, wenn der Kurs 10 Prozent unter dem Einstand liegt',
    'Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt',
    'Wenn der Kurs heute 4 Prozent minus macht, kaufen',
    'Verkaufen, wenn der Kurs in den letzten 3 Tagen um 5 Prozent gestiegen ist',
    'Kaufen, wenn der Kurs in den letzten 2 Wochen um 10 Prozent gefallen ist',
    'Kaufen, wenn der Kurs in der letzten Stunde 2 Prozent verliert',
    'Verkaufen, wenn der Kurs in den letzten 3 Stunden um 2 Prozent gestiegen ist',
    'Wenn im Zeitraum von 3 Stunden 2 Prozent plus, verkaufen',
    '99 Prozent des Bestands verkaufen, wenn der Kurs 5 Prozent über meinem Einstand liegt',
    'Die Hälfte verkaufen, wenn der Kurs 12 Prozent über dem Einstand liegt',
    'Für 200 Euro kaufen, wenn der Kurs 15 Prozent unter dem Jahreshoch liegt',
    'Nachkaufen von 50 Prozent des Bestands, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt',
    'Verkaufen, wenn der Kurs über 180 liegt',
    'Kaufen, wenn die Zuversicht über 60 Prozent liegt',
    'Verkaufen, wenn die Zuversicht unter 40 Prozent liegt',
  ];
  const beispielKnoepfe = id => BEISPIELE.map(b =>
    `<button type="button" class="chip" data-ziel="${id}" data-satz="${esc(b)}">+ ${esc(b)}</button>`).join('');

  function beispieleVerdrahten(wurzel, textfeld, nachher) {
    $$('.chip[data-satz]', wurzel).forEach(b => b.onclick = () => {
      const alt = textfeld.value.trim();
      textfeld.value = (alt ? alt + '\n' : '') + b.dataset.satz;
      nachher();
    });
  }

  /* ───────── Satzbaukasten: Vorgaben ausfüllen statt Wortschatz auswendig lernen ─────────
     Erzeugt genau die Sätze, die BoersenAgentSatz.Lesen sicher versteht. Jedes Pflichtfeld muss
     gefüllt sein, sonst bleibt „Satz übernehmen“ gesperrt. */
  const EINHEITEN = [['minuten', 'Minuten'], ['stunden', 'Stunden'], ['tagen', 'Tagen'], ['wochen', 'Wochen'], ['monaten', 'Monaten']];
  const BAUMASSE = [
    ['zeitraum', 'Kursdifferenz über einen Zeitraum'],
    ['einstand', 'Abstand zu meinem Einstand'],
    ['letzterkauf', 'Abstand zum letzten eigenen Kauf'],
    ['bezug', 'Abstand zum Bezugskurs'],
    ['tag', 'Tagesveränderung (heute)'],
    ['kurs', 'Fester Kurs'],
    ['zuversicht', 'Zuversicht des Lern-Agenten'],
  ];

  function baukasten(id) {
    return `<details class="baukasten" id="${id}BauBox">
      <summary>Satz zusammenklicken – alle Felder ausfüllen, dann übernehmen</summary>
      <div class="row2">
        <label class="field"><span>Was soll er tun?</span><select id="${id}BauWas">
          <option value="verkaufen">Verkaufen</option><option value="kaufen">Kaufen</option></select></label>
        <label class="field"><span>Woran soll er das messen?</span><select id="${id}BauMass">
          ${BAUMASSE.map(([w, n]) => `<option value="${w}">${esc(n)}</option>`).join('')}</select></label>
      </div>
      <div id="${id}BauFelder" class="row2"></div>
      <div id="${id}BauZusatz" class="row2"></div>
      <div class="bau-vorschau" id="${id}BauVorschau"></div>
      <div class="btns"><button type="button" class="btn small" id="${id}BauNehmen">Satz übernehmen</button></div>
    </details>`;
  }

  /* Felder je Maß – „pflicht“ heißt: ohne Eingabe geht es nicht weiter. */
  function bauFelder(id) {
    const mass = $('#' + id + 'BauMass').value;
    const zahl = (feld, titel, wert, einheit = '') =>
      `<label class="field"><span>${esc(titel)}</span><div class="input-row">
        <input id="${id}Bau${feld}" type="text" inputmode="decimal" value="${wert}" data-pflicht="1">
        ${einheit ? `<span class="unit">${esc(einheit)}</span>` : ''}</div></label>`;
    const richtung = (hoch, runter) => `<label class="field"><span>In welche Richtung?</span>
      <select id="${id}BauRichtung"><option value="hoch">${esc(hoch)}</option><option value="tief">${esc(runter)}</option></select></label>`;

    $('#' + id + 'BauFelder').innerHTML =
      mass === 'zeitraum'
        ? zahl('Anzahl', 'Wie lang ist der Zeitraum?', '3')
          + `<label class="field"><span>Einheit</span><select id="${id}BauEinheit">
             ${EINHEITEN.map(([w, n], i) => `<option value="${w}" ${i === 2 ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select></label>`
          + zahl('Prozent', 'Um wie viel Prozent?', '5', '%')
          + richtung('gestiegen', 'gefallen')
      : mass === 'kurs'
        ? zahl('Kurs', 'Bei welchem Kurs?', '100', cs(base())) + richtung('darüber', 'darunter')
      : mass === 'tag'
        ? zahl('Prozent', 'Um wie viel Prozent heute?', '5', '%') + richtung('im Plus', 'im Minus')
      : mass === 'zuversicht'
        ? zahl('Prozent', 'Ab welcher Zuversicht? (0 bis 100)', '60', '%') + richtung('darüber', 'darunter')
      : zahl('Prozent', 'Um wie viel Prozent?', '6', '%') + richtung('darüber', 'darunter');

    const was = $('#' + id + 'BauWas').value;
    $('#' + id + 'BauZusatz').innerHTML = was === 'verkaufen'
      ? `<label class="field"><span>Wie viel verkaufen?</span><select id="${id}BauAnteil">
          <option value="alles">alles</option><option value="haelfte">die Hälfte</option>
          <option value="drittel">ein Drittel</option><option value="viertel">ein Viertel</option>
          <option value="prozent">Prozentsatz selbst angeben</option></select></label>
        <label class="field" id="${id}BauAnteilFeld" hidden><span>Wie viel Prozent des Bestands?</span>
          <div class="input-row"><input id="${id}BauAnteilPct" type="text" inputmode="decimal" value="99">
          <span class="unit">%</span></div>
          <small class="hint">1 bis 100. Bleibt danach weniger als ein Zwanzigstel übrig, gilt die Runde
            als beendet – der Agent darf also wieder von vorn kaufen.</small></label>`
      : `<label class="field"><span>Wie viel kaufen?</span><select id="${id}BauEinsatzArt">
          <option value="stufe">Einsatz je Stufe (Vorgabe)</option>
          <option value="fest">Fester Betrag</option>
          <option value="anteil">Prozent des eigenen Bestands (nachkaufen)</option>
        </select></label>
        <label class="field" id="${id}BauEinsatzFeld" hidden><span>Wie viel genau?</span>
          <div class="input-row"><input id="${id}BauEinsatz" type="text" inputmode="decimal" value="">
          <span class="unit" id="${id}BauEinsatzEinheit">${esc(cs(base()))}</span></div>
          <small class="hint" id="${id}BauEinsatzHinweis"></small></label>`;
  }

  /* Aus den Feldern einen Satz bauen. Gibt { satz } oder { fehlt } zurück. */
  function bauSatz(id) {
    const g = f => $('#' + id + 'Bau' + f);
    const was = g('Was').value, mass = g('Mass').value;
    const hoch = g('Richtung')?.value === 'hoch';
    const zahlen = {};
    for (const f of ['Anzahl', 'Prozent', 'Kurs']) {
      const el = g(f);
      if (!el) continue;
      const v = parseNum(el.value);
      if (isNaN(v) || v <= 0) return { fehlt: 'Bitte alle Felder ausfüllen (Zahlen größer als 0).' };
      zahlen[f] = el.value.trim();
    }
    if (mass === 'zuversicht' && parseNum(g('Prozent').value) >= 100)
      return { fehlt: 'Die Zuversicht liegt zwischen 0 und 100 Prozent.' };

    let vorn = was === 'verkaufen' ? 'Verkaufen' : 'Kaufen';
    if (was === 'verkaufen') {
      const anteil = g('Anteil').value;
      if (anteil === 'haelfte') vorn = 'Die Hälfte verkaufen';
      else if (anteil === 'drittel') vorn = 'Ein Drittel verkaufen';
      else if (anteil === 'viertel') vorn = 'Ein Viertel verkaufen';
      else if (anteil === 'prozent') {
        const a = (g('AnteilPct')?.value || '').trim();
        const v = parseNum(a);
        if (!a || isNaN(v) || v < 1 || v > 100) return { fehlt: 'Der Anteil muss zwischen 1 und 100 Prozent liegen.' };
        vorn = `${a} Prozent des Bestands verkaufen`;
      }
    } else {
      const art = g('EinsatzArt')?.value || 'stufe';
      if (art !== 'stufe') {
        const e = (g('Einsatz')?.value || '').trim();
        const v = parseNum(e);
        if (!e || isNaN(v) || v < 1)
          return { fehlt: art === 'anteil' ? 'Bitte den Prozentsatz des Bestands eintragen (ab 1).' : 'Bitte den festen Betrag eintragen (ab 1).' };
        if (art === 'anteil' && v > 500) return { fehlt: 'Höchstens 500 Prozent des Bestands.' };
        vorn = art === 'anteil' ? `Nachkaufen von ${e} Prozent des Bestands` : `Für ${e} ${cs(base())} kaufen`;
      }
    }

    const einheit = g('Einheit')?.value;
    const satz =
      mass === 'zeitraum' ? `${vorn}, wenn der Kurs in den letzten ${zahlen.Anzahl} ${einheit} um ${zahlen.Prozent} Prozent ${hoch ? 'gestiegen' : 'gefallen'} ist`
      : mass === 'kurs' ? `${vorn}, wenn der Kurs ${hoch ? 'über' : 'unter'} ${zahlen.Kurs} liegt`
      : mass === 'tag' ? `${vorn}, wenn der Kurs heute ${zahlen.Prozent} Prozent ${hoch ? 'plus' : 'minus'} macht`
      : mass === 'zuversicht' ? `${vorn}, wenn die Zuversicht ${hoch ? 'über' : 'unter'} ${zahlen.Prozent} Prozent liegt`
      : mass === 'einstand' ? `${vorn}, wenn der Kurs ${zahlen.Prozent} Prozent ${hoch ? 'über' : 'unter'} dem Einstand liegt`
      : mass === 'letzterkauf' ? `${vorn}, wenn der Kurs ${zahlen.Prozent} Prozent ${hoch ? 'über' : 'unter'} dem letzten Kauf liegt`
      : `${vorn}, wenn der Kurs ${zahlen.Prozent} Prozent ${hoch ? 'über' : 'unter'} dem Bezugskurs liegt`;
    return { satz };
  }

  /* Baukasten verdrahten: Felder neu zeichnen, Vorschau, übernehmen. */
  function baukastenVerdrahten(id, textfeld, nachher) {
    const zeichnen = () => { bauFelder(id); binden(); vorschau(); };
    const vorschau = () => {
      const r = bauSatz(id);
      const el = $('#' + id + 'BauVorschau');
      const knopf = $('#' + id + 'BauNehmen');
      if (r.fehlt) { el.innerHTML = `<span class="neg">${esc(r.fehlt)}</span>`; knopf.disabled = true; }
      else { el.innerHTML = `Daraus wird: <b>„${esc(r.satz)}“</b>`; knopf.disabled = false; }
    };
    const anteilFeld = () => {
      const wahl = $('#' + id + 'BauAnteil');
      if (!wahl) return;
      $('#' + id + 'BauAnteilFeld').hidden = wahl.value !== 'prozent';
    };
    const einsatzFeld = () => {
      const wahl = $('#' + id + 'BauEinsatzArt');
      if (!wahl) return;
      const art = wahl.value;
      const feld = $('#' + id + 'BauEinsatzFeld');
      feld.hidden = art === 'stufe';
      $('#' + id + 'BauEinsatzEinheit').textContent = art === 'anteil' ? '%' : cs(base());
      $('#' + id + 'BauEinsatzHinweis').textContent = art === 'anteil'
        ? 'Prozent des Bestands, den dieser Agent selbst hält, zum aktuellen Kurs bewertet. Vor dem ersten Kauf gilt der Einsatz je Stufe.'
        : 'Fester Betrag für diesen einen Satz, Gebühr eingeschlossen.';
    };
    const binden = () => {
      $$(`#${id}BauFelder input, #${id}BauFelder select, #${id}BauZusatz input, #${id}BauZusatz select`)
        .forEach(el => {
          el.oninput = () => { einsatzFeld(); anteilFeld(); vorschau(); };
          el.onchange = () => { einsatzFeld(); anteilFeld(); vorschau(); };
        });
      einsatzFeld();
      anteilFeld();
    };
    $('#' + id + 'BauMass').onchange = zeichnen;
    $('#' + id + 'BauWas').onchange = zeichnen;
    $('#' + id + 'BauNehmen').onclick = () => {
      const r = bauSatz(id);
      if (r.fehlt) return;
      const alt = textfeld.value.trim();
      textfeld.value = (alt ? alt + '\n' : '') + r.satz;
      nachher();
      toast('Satz übernommen', r.satz, 'ok');
    };
    zeichnen();
  }

  /* ───────── Lern-Agent: Einstellungsblock (Dialog und Probelauf teilen ihn sich) ───────── */
  /* ───────── Die drei Agenten-Arten ─────────
     Im Datenmodell gibt es nur zwei Schalter: „art“ (saetze oder q) und „lernen.aktiv“. Daraus
     ergeben sich die drei Agenten, die der Nutzer auseinanderhalten soll. Diese Übersetzung steht
     genau hier und sonst nirgends – jede Stelle, die wissen will, womit sie es zu tun hat, fragt
     typVon(). So kann kein Fenster eine andere Meinung über denselben Agenten haben. */
  const TYPEN = [
    // „info“ sagt nur, was hier zu tun ist. Wie die drei arbeiten, steht einmal in der Hilfe des
    // Reiters – nicht noch einmal hier.
    { id: 'saetze', name: 'Satz-Agent', kurz: 'Du schreibst die Regeln.', info: 'Schreibe ihm unten seine Sätze – von Hand, mit dem Baukasten oder über einen der Beispiel-Knöpfe.' },
    { id: 'q', name: 'Q-Lerner', kurz: 'Lernt durch Ausprobieren.', info: 'Du gibst ihm nur die Notbremse. Wann gekauft und verkauft wird, entscheidet er selbst.' },
    { id: 'lernen', name: 'Lern-Agent', kurz: 'Schätzt aus ähnlichen Lagen.', info: 'Du gibst ihm drei Zahlen: ab welcher Zuversicht er kauft, Gewinnziel und Verlustgrenze.' },
  ];
  // Der Risiko-Agent entsteht im Kauftraining (risiko.js) und steht deshalb nicht in der Auswahl.
  const RISIKO = { id: 'risiko', name: 'Bestand nach Risiko' };
  const typVon = a => (a?.art === 'risiko' ? 'risiko' : a?.art === 'q' ? 'q' : a?.lernen?.aktiv ? 'lernen' : 'saetze');
  const typInfo = id => id === 'risiko' ? RISIKO : TYPEN.find(t => t.id === id) || TYPEN[0];

  /* ───────── Einfache Zahlen ⇄ Sätze ─────────
     Die beiden Lerner brauchen nur zwei, drei Schwellen. Die schreibt die Oberfläche als ganz
     normale Sätze ins Textfeld – nicht in ein verstecktes Feld daneben. Damit gibt es weiterhin
     nur eine Wahrheit (die Sätze), der Anfänger sieht bloß Zahlen, und wer mag, ändert dieselben
     Sätze von Hand weiter. */
  const SATZBAU = {
    ziel: {
      bau: p => `Verkaufen, wenn der Kurs ${inNum(p)} Prozent über meinem Einstand liegt`,
      ist: z => /^verkaufen/i.test(z) && /über[\s\S]{0,12}einstand/i.test(z),
    },
    verlust: {
      bau: p => `Verkaufen, wenn der Kurs ${inNum(p)} Prozent unter meinem Einstand liegt`,
      ist: z => /^verkaufen/i.test(z) && /unter[\s\S]{0,12}einstand/i.test(z),
    },
    zuversicht: {
      bau: p => `Kaufen, wenn die Zuversicht über ${inNum(p)} Prozent liegt`,
      ist: z => /zuversicht/i.test(z),
    },
  };
  const satzProzent = z => {
    const m = z.replace(',', '.').match(/(\d+(?:\.\d+)?)\s*prozent/i);
    return m ? +m[1] : 0;
  };
  /** Liest eine Schwelle aus den vorhandenen Sätzen (0 = kein solcher Satz). */
  const satzHolen = (feld, k) => {
    const z = feld.value.split('\n').map(x => x.trim()).find(x => x && SATZBAU[k].ist(x));
    return z ? satzProzent(z) : 0;
  };
  /** Schreibt Schwellen ins Textfeld: ersetzt die eigenen Zeilen, lässt alle anderen stehen. */
  function satzSetzen(feld, werte) {
    let zeilen = feld.value.split('\n').map(z => z.trim()).filter(Boolean);
    const neu = [];
    for (const [k, p] of Object.entries(werte)) {
      zeilen = zeilen.filter(z => !SATZBAU[k].ist(z));
      if (p > 0) neu.push(SATZBAU[k].bau(p));
    }
    const verkauf = z => /^verkaufen/i.test(z);
    feld.value = [...neu.filter(verkauf), ...zeilen, ...neu.filter(z => !verkauf(z))].join('\n');
  }

  const LERNVORGABE = { aktiv: false, verfahren: 'regression', horizont: 5, ziel: 2, lernfenster: 500, nachbarn: 25, neuAlle: 20 };

  /**
   * Die Einstellungen des Lern-Agenten. Mit schalter=false (im Agenten-Dialog, wo die Art schon
   * oben gewählt ist) entfällt das Ein-/Ausschalten: Das Kästchen bleibt als unsichtbares Feld
   * stehen, damit lernLesen() überall gleich funktioniert.
   */
  function lernBlock(id, l = {}, schalter = true) {
    const v = { ...LERNVORGABE, ...(l || {}) };
    const auf = schalter ? ['details', `class="lernbox" id="${id}Box" ${v.aktiv ? 'open' : ''}`]
      : ['div', `class="lernbox" id="${id}Box"`];
    return `<${auf[0]} ${auf[1]}>
      ${schalter
        ? `<summary>Lern-Agent – aus dem Kursverlauf selbst eine Zuversicht bilden</summary>
           <label class="check"><input type="checkbox" id="${id}An" ${v.aktiv ? 'checked' : ''}> Lernen einschalten</label>`
        : `<input type="checkbox" id="${id}An" checked hidden>`}
      <div class="row2">
        <label class="field"><span>Verfahren</span><select id="${id}Verfahren">
          <option value="regression" ${v.verfahren !== 'nachbarn' ? 'selected' : ''}>Gewichtete Merkmale (zeigt, worauf es schaut)</option>
          <option value="nachbarn" ${v.verfahren === 'nachbarn' ? 'selected' : ''}>Ähnlichste Lagen von früher</option>
        </select></label>
        <label class="field"><span>Horizont in Takten (wie weit vorausgeschaut wird)</span>
          <input id="${id}Horizont" type="text" inputmode="numeric" value="${v.horizont}"></label>
        <label class="field"><span>Ziel: Anstieg in Prozent, der als Erfolg zählt</span>
          <input id="${id}Ziel" type="text" inputmode="decimal" value="${inNum(v.ziel)}"></label>
      </div>
      <div class="row2">
        <label class="field"><span>Lernfenster in Takten</span>
          <input id="${id}Fenster" type="text" inputmode="numeric" value="${v.lernfenster}"></label>
        <label class="field"><span>Ähnliche Lagen (nur beim zweiten Verfahren)</span>
          <input id="${id}Nachbarn" type="text" inputmode="numeric" value="${v.nachbarn}"></label>
        <label class="field"><span>Neu lernen alle … Takte (nur im Probelauf)</span>
          <input id="${id}NeuAlle" type="text" inputmode="numeric" value="${v.neuAlle}"></label>
      </div>
      <small class="hint">Ein Takt ist im laufenden Spiel ein Börsentag, im Probelauf der dort gewählte Takt.</small>
    </${auf[0]}>`;
  }

  /* ───────── Q-Lerner: Einstellungsblock ───────── */
  /* „60m“ → „1 Stunde“, „4h“ → „4 Stunden“. Dieselben Namen wie im Kauftraining; der Nutzer
     soll am Agenten denselben Takt wiedererkennen, den er dort eingestellt hat. */
  const TAKTNAMEN = { '5m': '5 Minuten', '15m': '15 Minuten', '60m': '1 Stunde', '1d': '1 Tag',
    '1wk': '1 Woche', '1mo': '1 Monat' };
  function taktName(t) {
    if (TAKTNAMEN[t]) return TAKTNAMEN[t];
    const m = /^(\d{1,3})(h|d)$/.exec(String(t || ''));
    if (!m) return t || '1 Tag';
    return m[1] + (m[2] === 'h' ? ' Stunden' : ' Tage');
  }

  const QVORGABE = { lernfenster: 500, episoden: 150, neuAlle: 20, weitblick: 0 };

  // Fertige Einstellungen für den Q-Lerner. Die Zahlen stammen aus Probeläufen auf echten
  // SOL-USD-Kursen seit 2021 (34 rollende Halbjahre im Tagestakt, 23 Fenster im Stundentakt);
  // „Median“ ist der mittlere Halbjahresertrag, „schlechtestes“ das schlechteste dieser Halbjahre.
  const QPROFILE = [
    {
      id: 'vorsichtig', name: 'Solana – vorsichtig (Kapitalerhalt)', lernfenster: 250, episoden: 100, neuAlle: 20,
      text: 'Schlechtestes Halbjahr −10 %, größter Rückschlag 13 %. Schlug „nur halten“ in 62 % der Halbjahre und '
        + 'war in 65 % im Plus. Median +2,4 %. Die ruhigste der vier – gut, wenn dich Einbrüche mehr stören als entgangener Gewinn.',
    },
    {
      id: 'ausgewogen', name: 'Solana – ausgewogen (Empfehlung)', lernfenster: 180, episoden: 100, neuAlle: 20,
      text: 'Bester mittlerer Ertrag der vier: Median +5,9 %, in 65 % der Halbjahre im Plus, größter Rückschlag 16 %. '
        + 'Schlechtestes Halbjahr −28 %. Guter Ausgleich zwischen Mitgehen und Aussteigen.',
    },
    {
      id: 'trend', name: 'Solana – mutig (Trends mitnehmen)', lernfenster: 80, episoden: 40, neuAlle: 20,
      text: 'Kurzes Gedächtnis, reagiert schnell: im Schnitt +27 % je Halbjahr, bestes Fenster +882 % (Hausse 2021). '
        + 'Dafür nur in 44 % der Halbjahre im Plus und schlechtestes Halbjahr −43 %. Nur mit Verlustgrenze als Notbremse.',
    },
    {
      id: 'kurz', name: 'Solana – Stundentakt (nur Probelauf)', lernfenster: 800, episoden: 40, neuAlle: 60,
      text: 'Einzige Einstellung, die im Stundentakt nicht verloren hat: Median +0,1 %, größter Rückschlag 6 % statt 47 % '
        + 'beim Halten, nur 111 Handel. Verdient nichts – sie bremst nur das Risiko. Im Stundentakt frisst die Gebühr den Gewinn.',
    },
  ];

  function qBlock(id, q = {}) {
    const v = { ...QVORGABE, ...(q || {}) };
    return `<div class="lernbox" id="${id}Box">
      <label class="field"><span>Fertige Einstellung (für Solana durchgerechnet)</span>
        <select id="${id}Profil">
          <option value="">eigene Werte</option>
          ${QPROFILE.map(p => `<option value="${p.id}"${p.lernfenster === v.lernfenster && p.episoden === v.episoden
            ? ' selected' : ''}>${esc(p.name)}</option>`).join('')}
        </select>
        <small class="hint" id="${id}ProfilText"></small></label>
      <div class="row2">
        <label class="field"><span>Lernfenster in Takten</span>
          <input id="${id}Fenster" type="text" inputmode="numeric" value="${v.lernfenster}"></label>
        <label class="field"><span>Durchgänge (wie oft das Fenster durchgespielt wird)</span>
          <input id="${id}Episoden" type="text" inputmode="numeric" value="${v.episoden}"></label>
        <label class="field"><span>Neu lernen alle … Takte (nur im Probelauf)</span>
          <input id="${id}NeuAlle" type="text" inputmode="numeric" value="${v.neuAlle}"></label>
        <label class="field"><span>Weitblick: so viele Takte plant er voraus (0 = 20 Takte)</span>
          <input id="${id}Weitblick" type="text" inputmode="numeric" value="${v.weitblick || 0}"></label>
      </div>
      <small class="hint">Mehr Durchgänge heißt gründlicher, aber auch länger und eher auswendig gelernt.</small>
    </div>`;
  }

  // Die Auswahl füllt die drei Felder; tippt man danach selbst, springt sie auf „eigene Werte“.
  function qProfileVerdrahten(id) {
    const wahl = $('#' + id + 'Profil');
    if (!wahl) return;
    const zeigen = () => {
      const p = QPROFILE.find(x => x.id === wahl.value);
      $('#' + id + 'ProfilText').textContent = p ? p.text
        : 'Eigene Zahlen. Die fertigen Einstellungen oben sind auf echten Solana-Kursen seit 2021 durchgerechnet.';
    };
    wahl.onchange = () => {
      const p = QPROFILE.find(x => x.id === wahl.value);
      if (p) {
        $('#' + id + 'Fenster').value = p.lernfenster;
        $('#' + id + 'Episoden').value = p.episoden;
        $('#' + id + 'NeuAlle').value = p.neuAlle;
        $('#' + id + 'Weitblick').value = 0;      // damit wurden diese Zahlen gemessen
      }
      zeigen();
    };
    ['Fenster', 'Episoden', 'NeuAlle'].forEach(f => {
      const el = $('#' + id + f);
      if (el) el.oninput = () => {
        const p = QPROFILE.find(x => x.id === wahl.value);
        if (p && (parseNum($('#' + id + 'Fenster').value) !== p.lernfenster
          || parseNum($('#' + id + 'Episoden').value) !== p.episoden
          || parseNum($('#' + id + 'NeuAlle').value) !== p.neuAlle)) { wahl.value = ''; zeigen(); }
      };
    });
    zeigen();
  }

  const qLesen = id => ({
    lernfenster: parseNum($('#' + id + 'Fenster').value),
    episoden: parseNum($('#' + id + 'Episoden').value),
    neuAlle: parseNum($('#' + id + 'NeuAlle').value),
    weitblick: parseNum($('#' + id + 'Weitblick').value) || 0,
  });

  // Das feine Raster hat kein Feld im Formular; ohne es prüfte der Probelauf einen anderen Lerner.
  const pbQLesen = () => ({ ...qLesen('pbQ'), fein: !!probeQ?.fein });

  const lernLesen = id => ({
    aktiv: $('#' + id + 'An').checked,
    verfahren: $('#' + id + 'Verfahren').value,
    horizont: parseNum($('#' + id + 'Horizont').value),
    ziel: parseNum($('#' + id + 'Ziel').value),
    lernfenster: parseNum($('#' + id + 'Fenster').value),
    nachbarn: parseNum($('#' + id + 'Nachbarn').value),
    neuAlle: parseNum($('#' + id + 'NeuAlle').value),
  });

  /* ───────── Vorlagen ─────────
     Eine Vorlage ist eine gespeicherte Einstellung ohne Agenten: Art, Sätze, Geld und Stufen, die
     Einstellungen der beiden Lerner und – wenn sie aus dem Probelauf kommt – auch Takt, Zeitraum
     und das Ergebnis als Notiz. Sie liegt im Spielstand (Services/Boerse/BoersenSpielVorlagen.cs),
     nicht im Browser, und überlebt deshalb jedes Gerät.

     Dieselbe Zeile gibt es an zwei Stellen: im Agenten-Dialog („ag“) und im Probelauf („pb“). Was
     eine Vorlage dort füllt und was von dort gelesen wird, weiß nur die jeweilige Seite selbst –
     sie hinterlegt ihre beiden Funktionen hier, wenn sie aufgebaut wird. */
  const VORLAGEN = {};   // Präfix -> { lesen, anwenden }
  const vorlagenListe = () => S?.vorlagen || [];
  /* Kennt der laufende Server die Vorlagen schon? Die Oberfläche geht sofort mit dem Hauptzweig
     live, der Serverteil erst mit der nächsten Auslieferung – in dem Zwischenraum darf kein Knopf
     stehen, der nur eine Fehlermeldung bringt. Fehlt das Feld „vorlagen“ im Spielstand, bleibt die
     ganze Zeile weg. */
  const vorlagenMoeglich = () => kann('vorlagen');

  const vorlageTitel = v => [
    typInfo(v.typ).name + (v.symbolName ? ' für ' + v.symbolName : ''),
    // Eine Vorlage aus dem Korb-Training bringt mehrere Wertpapiere mit. Hier steht nur, dass es
    // sie gibt; ein Korb lässt sich nur im Kauftraining wieder laden.
    (v.symbole || []).length > 1 ? `Korb aus ${v.symbole.length} Wertpapieren: ${v.symbole.join(', ')}` : '',
    v.notiz ? 'Probelauf: ' + v.notiz : '',
    `Einsatz ${money(v.amount)}, ${v.maxSteps} Stufen, höchstens ${inNum(v.verkaufAnteil)} % verkaufen`,
    ...(v.saetze || []),
  ].filter(Boolean).join('\n');

  const vorlagenZeile = praefix => (!vorlagenMoeglich() ? '' : `<div class="vorlagen-zeile">
    <span class="feld-kopf">Vorlagen <span class="muted">– eine fertige Einstellung laden oder die jetzige aufheben</span></span>
    <div class="chips links" id="${praefix}Vorlagen"></div>
    <button type="button" class="btn small ghost" id="${praefix}VorlageNeu">＋ Jetzige Werte als Vorlage speichern</button>
  </div>`);

  function vorlagenZeichnen(praefix) {
    const box = $('#' + praefix + 'Vorlagen');
    if (!box) { delete VORLAGEN[praefix]; return; }   // Dialog ist zu – Eintrag kann weg
    const liste = vorlagenListe();
    box.innerHTML = liste.length
      ? liste.map(v => `<span class="vorlage">
          <button type="button" class="chip" data-vl="${esc(v.id)}" title="${esc(vorlageTitel(v))}">${esc(v.name)}</button>
          <button type="button" class="chip weg" data-vlweg="${esc(v.id)}" title="Vorlage „${esc(v.name)}“ löschen">✕</button>
        </span>`).join('')
      : '<span class="muted">Noch keine. Stell etwas ein und drück auf „Jetzige Werte als Vorlage speichern“.</span>';
    $$('#' + praefix + 'Vorlagen [data-vl]').forEach(b => b.onclick = () => {
      const v = vorlagenListe().find(x => x.id === b.dataset.vl);
      if (!v) return;
      VORLAGEN[praefix]?.anwenden(v);
      toast('Vorlage geladen', v.name + ' – noch nichts gespeichert', 'ok');
    });
    $$('#' + praefix + 'Vorlagen [data-vlweg]').forEach(b => b.onclick = async () => {
      const v = vorlagenListe().find(x => x.id === b.dataset.vlweg);
      if (!v || !await fragen(`Vorlage „${v.name}“ löschen? Schon angelegte Agenten bleiben, wie sie sind.`)) return;
      try {
        await api.post('/api/agent/vorlage/loeschen', { id: v.id });
        await refresh();
        vorlagenAlle();
        toast('Vorlage gelöscht', v.name, 'ok');
      } catch (e) { toast('Fehler', e.message, 'err'); }
    });
  }
  const vorlagenAlle = () => Object.keys(VORLAGEN).forEach(k => vorlagenZeichnen(k));

  function vorlagenVerdrahten(praefix, lesen, anwenden) {
    if (!$('#' + praefix + 'VorlageNeu')) return;   // Serverteil noch nicht ausgeliefert
    VORLAGEN[praefix] = { lesen, anwenden };
    $('#' + praefix + 'VorlageNeu').onclick = () => vorlageSpeichern(praefix);
    vorlagenZeichnen(praefix);
  }

  /** Die jetzigen Werte der Seite unter einem Namen aufheben. Gleicher Name = überschreiben. */
  async function vorlageSpeichern(praefix, zusatz = {}) {
    if (!VORLAGEN[praefix]) return;
    const d = { ...VORLAGEN[praefix].lesen(), ...zusatz };
    const vorschlag = typInfo(d.typ).name + (d.symbolName ? ' – ' + d.symbolName : '');
    const name = await eingeben('Wie soll die Vorlage heißen?\n(Ein Name, den es schon gibt, wird überschrieben.)', vorschlag);
    if (name === null) return;
    if (!name.trim()) { toast('Ohne Namen geht es nicht', 'Sonst findest du die Vorlage nicht wieder.', 'err'); return; }
    try {
      const r = await api.post('/api/agent/vorlage', { ...d, name: name.trim() });
      await refresh();
      vorlagenAlle();
      toast('Vorlage gespeichert', r.name + ' – du findest sie in beiden Vorlagen-Zeilen wieder', 'ok');
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  /* ───────── Agent anlegen und ändern ───────── */
  function agentDialog(a = {}) {
    const neu = !a.id;
    const w = cs(base());
    const saetze = (a.regeln || []).map(r => r.satz).join('\n');
    modal(`<h2>${neu ? 'Neuer KI-Agent' : 'Sätze und Einstellungen ändern'}</h2>
      ${a.symbol ? `<p><b>${esc(a.name || a.symbol)}</b> <span class="muted">${esc(a.symbol)}</span></p>`
        : `<label class="field"><span>Wertpapier</span><div class="search-box"><input id="agSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. MSCI World" autocomplete="off"><div class="search-results" id="agTreffer"></div></div></label>
           <p class="muted" id="agGewaehlt">Noch nichts gewählt.</p>`}
      ${vorlagenZeile('ag')}
      <div class="field"><span class="feld-kopf">Welcher Agent soll das sein?</span>
        <div class="typ-wahl" id="agTypWahl">${TYPEN.map(x => `
          <button type="button" class="typ-karte" data-typ="${x.id}">
            <b>${esc(x.name)}</b><span>${esc(x.kurz)}</span></button>`).join('')}</div>
        <small class="hint" id="agTypInfo"></small>
      </div>

      <div class="typ-block" id="agBlockSaetze" hidden>
        <div id="agSlotSaetze"></div>
      </div>

      <div class="typ-block" id="agBlockQ" hidden>
        ${qBlock('agQ', a.q)}
        <label class="field"><span>Notbremse: verkaufen, wenn der Kurs … unter dem Einstand liegt</span>
          <div class="input-row"><input id="agQVerlust" type="text" inputmode="decimal" value="0"><span class="unit">%</span></div>
          <small class="hint">Mehr musst du dem Q-Lerner nicht mitgeben – alles andere entscheidet er selbst.
            <b>0 heißt: keine Notbremse.</b> Sie ist das Einzige, was ihn überstimmt.</small></label>
        <details class="lernbox"><summary>Sätze selbst schreiben (für Fortgeschrittene)</summary>
          <p class="muted" style="font-size:12.5px;margin-top:0">Im Q-Betrieb ruhen alle Kaufsätze – es wirken nur
            Verkaufssätze, und zwar als Notbremse vor seiner Entscheidung.</p>
          <div id="agSlotQ"></div></details>
      </div>

      <div class="typ-block" id="agBlockLernen" hidden>
        ${lernBlock('agLern', a.lernen, false)}
        <div class="row2">
          <label class="field"><span>Kaufen ab Zuversicht</span>
            <div class="input-row"><input id="agLernSchwelle" type="text" inputmode="decimal" value="0"><span class="unit">%</span></div></label>
          <label class="field"><span>Gewinnziel über dem Einstand</span>
            <div class="input-row"><input id="agLernGewinn" type="text" inputmode="decimal" value="0"><span class="unit">%</span></div></label>
          <label class="field"><span>Verlustgrenze unter dem Einstand</span>
            <div class="input-row"><input id="agLernVerlust" type="text" inputmode="decimal" value="0"><span class="unit">%</span></div></label>
        </div>
        <small class="hint">Diese drei Zahlen sind seine ganzen Sätze; <b>0 schaltet eine davon ab</b>. Eine Schwelle
          um 60 bis 70 Prozent ist üblich – wo die Zuversicht bei diesem Papier überhaupt liegt, sagt dir der
          Probelauf. Ohne Gewinnziel und Verlustgrenze kauft er nur und verkauft nie.</small>
        <details class="lernbox"><summary>Sätze selbst schreiben (für Fortgeschrittene)</summary>
          <div id="agSlotLernen"></div></details>
      </div>

      <div id="agSatzBlock">
        <label class="field"><span>Seine Sätze – ein Satz je Zeile</span>
          <textarea id="agSaetze" rows="5" spellcheck="false" placeholder="Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt&#10;Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt">${esc(saetze)}</textarea>
          <small class="hint">Verkaufssätze haben Vorrang. Greifen mehrere Sätze derselben Seite, gilt der oberste.</small>
        </label>
        ${baukasten('ag')}
        <div class="chips links" id="agBeispiele">${beispielKnoepfe('agSaetze')}</div>
        <div class="satz-deutung" id="agDeutung"></div>
      </div>

      <h3 class="dialog-h3">Geld und Stufen</h3>
      <div class="row2">
        <label class="field"><span>Einsatz je Stufe in ${esc(w)} (inkl. Gebühr)</span><input id="agBetrag" type="text" inputmode="decimal" value="${a.amount ? inNum(a.amount) : '100'}"></label>
        <label class="field"><span>Stufen (wie oft nachkaufen)</span><select id="agStufen">${
          Array.from({ length: 10 }, (_, i) => i + 1).map(n => `<option value="${n}" ${n === (a.maxSteps || 3) ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
      </div>
      <label class="field"><span>Beim Verkaufen höchstens … Prozent des Bestands</span>
        <div class="input-row"><input id="agVerkaufAnteil" type="text" inputmode="decimal"
          value="${inNum(a.verkaufAnteil ?? 100)}"><span class="unit">%</span></div>
        <small class="hint">Gilt, wenn der Satz selbst nichts anderes sagt. <b>99 heißt: Es bleibt immer ein Rest
          liegen.</b></small></label>
      ${kann('pause') ? `<label class="field"><span>Pause nach dem Ausstieg</span>
        <div class="input-row"><input id="agPause" type="text" inputmode="numeric"
          value="${inNum(a.pauseTage ?? 0)}"><span class="unit">Börsentage</span></div>
        <small class="hint">Ist er <b>ganz</b> ausgestiegen, kauft er dieses Wertpapier so viele Börsentage lang
          nicht wieder – gegen das Zurückspringen in einen noch fallenden Kurs. 0 heißt aus. Ein Teilverkauf
          zählt nicht als Ausstieg. Das Kauftraining misst den passenden Wert aus dem Kursverlauf.</small></label>` : ''}
      <label class="field"><span>Wie soll er handeln?</span>
        <select id="agModus">
          <option value="ask" ${(a.mode || 'ask') === 'ask' ? 'selected' : ''}>Nur vorschlagen – du bestätigst jeden Handel</option>
          <option value="auto" ${a.mode === 'auto' ? 'selected' : ''}>Selbst handeln – ohne Rückfrage</option>
        </select>
        <small class="hint" id="agArtHinweis"></small>
      </label>
      <details class="lernbox" id="agTrainBox">
        <summary>Antrainieren – Vorschläge aus alten Kursen rechnen</summary>
        <p class="muted" style="font-size:12.5px;margin-top:0">Rechnet mit genau den Werten, die oben in den Feldern
          stehen (Einsatz, Stufen, Verkaufsanteil), und sagt, welche Zahlen auf diesem Zeitraum am besten gewesen
          wären. Jeder Druck rechnet neu. <b>Die ersten zwei Drittel</b> des Zeitraums entscheiden über den Vorschlag,
          auf <b>dem letzten Drittel</b> wird er einmal nachgeprüft – nur diese zweite Zahl ist ehrlich.</p>
        <div class="row2">
          <label class="field"><span>Zeitraum</span><select id="agTrainJahre">
            <option value="0.5">Letztes halbes Jahr</option><option value="1">Letztes Jahr</option>
            <option value="2" selected>Letzte 2 Jahre</option><option value="3">Letzte 3 Jahre</option>
            <option value="5">Letzte 5 Jahre</option></select></label>
          ${taktFeld('agTrainTakt', '1d', 'Takt')}
        </div>
        <div class="chips links" id="agTrainChips"></div>
        <div id="agTrainErgebnis"></div>
      </details>
      <div class="agent-vorschau" id="agVorschau"></div>
      <div class="btns">
        <button class="btn ghost" data-close>Abbrechen</button>
        <button class="btn ghost" id="agProbe">Erst im Probelauf testen</button>
        <button class="btn" id="agSpeichern">${neu ? 'Agent anlegen' : 'Speichern'}</button>
      </div>`);

    let symbol = a.symbol || null, symName = a.name || null, vorschauKurs = neu ? null : a.refPrice;

    const artHinweis = () => {
      $('#agArtHinweis').textContent = $('#agModus').value === 'auto'
        ? 'Der Agent legt die Order selbst an. Lies die Sätze vorher genau gegen – am besten nach einem Probelauf.'
        : 'Empfohlen zum Ausprobieren: Der Agent rührt nichts an, sondern legt dir jeden Handel vor.';
    };
    $('#agModus').onchange = artHinweis; artHinweis();

    /* ── Die Art des Agenten ──
       Sichtbar ist immer nur der Block, der zu ihr gehört. Das Satzfeld wandert dabei mit: Es gibt
       im ganzen Dialog nur eines, also kann es auch keine zwei Fassungen derselben Sätze geben. */
    let typ = typVon(a);
    const BLOECKE = { saetze: 'agBlockSaetze', q: 'agBlockQ', lernen: 'agBlockLernen' };
    const SLOTS = { saetze: 'agSlotSaetze', q: 'agSlotQ', lernen: 'agSlotLernen' };
    const TRAIN = {
      saetze: [['mix', 'Alles durchmischen – fertige Vorlage'], ['saetze', 'Nur die drei Schwellen']],
      q: [['qmix', 'Alles durchmischen – fertige Vorlage'], ['q', 'Nur Lernfenster und Durchgänge']],
      lernen: [['lernmix', 'Alles durchmischen – fertige Vorlage'], ['lernen', 'Nur Verfahren und Horizont']],
    };

    function typSetzen(neu, vonHand = false) {
      // Beim Wechsel von Hand den Zuversichts-Satz entfernen, wenn gar kein Lern-Agent mehr dahinter
      // steht – er könnte sonst nie greifen. Beim bloßen Öffnen des Dialogs wird nichts angefasst.
      if (vonHand && neu !== 'lernen' && typ === 'lernen') satzSetzen($('#agSaetze'), { zuversicht: 0 });
      typ = neu;
      $$('#agTypWahl .typ-karte').forEach(b => b.classList.toggle('an', b.dataset.typ === typ));
      Object.entries(BLOECKE).forEach(([k, id]) => { $('#' + id).hidden = k !== typ; });
      $('#' + SLOTS[typ]).appendChild($('#agSatzBlock'));
      $('#agTypInfo').textContent = typInfo(typ).info;
      einfachFuellen();
      trainKnoepfe();
      deuten();
    }

    // Zahlenfelder aus den vorhandenen Sätzen füllen …
    function einfachFuellen() {
      const f = $('#agSaetze');
      if (typ === 'q') $('#agQVerlust').value = inNum(satzHolen(f, 'verlust'));
      if (typ === 'lernen') {
        $('#agLernSchwelle').value = inNum(satzHolen(f, 'zuversicht'));
        $('#agLernGewinn').value = inNum(satzHolen(f, 'ziel'));
        $('#agLernVerlust').value = inNum(satzHolen(f, 'verlust'));
      }
    }

    // … und umgekehrt: Wer eine Zahl ändert, ändert damit den zugehörigen Satz.
    function einfachSchreiben() {
      const f = $('#agSaetze');
      if (typ === 'q') satzSetzen(f, { verlust: parseNum($('#agQVerlust').value) || 0 });
      if (typ === 'lernen') {
        satzSetzen(f, {
          ziel: parseNum($('#agLernGewinn').value) || 0,
          verlust: parseNum($('#agLernVerlust').value) || 0,
          zuversicht: parseNum($('#agLernSchwelle').value) || 0,
        });
      }
      deuten();
    }

    function trainKnoepfe() {
      $('#agTrainChips').innerHTML = TRAIN[typ].map(([k, n]) =>
        `<button type="button" class="chip" data-train="${k}">${esc(n)}</button>`).join('');
      $('#agTrainErgebnis').innerHTML = '';
      trainVerdrahten();
    }

    ['agQVerlust', 'agLernSchwelle', 'agLernGewinn', 'agLernVerlust']
      .forEach(id => { $('#' + id).oninput = einfachSchreiben; });
    $$('#agTypWahl .typ-karte').forEach(b => b.onclick = () => typSetzen(b.dataset.typ, true));

    let timerSatz;
    const deuten = () => {
      clearTimeout(timerSatz);
      timerSatz = setTimeout(() => saetzePruefen($('#agSaetze').value, $('#agDeutung')), 350);
    };
    $('#agSaetze').oninput = deuten;
    deuten();
    beispieleVerdrahten($('#agBeispiele'), $('#agSaetze'), deuten);
    baukastenVerdrahten('ag', $('#agSaetze'), deuten);
    qProfileVerdrahten('agQ');
    typSetzen(typ);

    function vorschau() {
      const b = parseNum($('#agBetrag').value), st = +$('#agStufen').value;
      if (isNaN(b) || b <= 0) { $('#agVorschau').innerHTML = ''; return; }
      const zeile = (t, v, extra = '') => `<div><span>${t}</span><b>${v}</b> <span class="muted">${extra}</span></div>`;
      $('#agVorschau').innerHTML = '<h3>Womit der Agent rechnet</h3>'
        + (vorschauKurs ? zeile('Bezugskurs' + (neu ? ' (beim Anlegen der aktuelle Kurs)' : ''), px(vorschauKurs, base()))
          : '<div class="muted">Bezugskurs wird beim Anlegen auf den aktuellen Kurs gesetzt.</div>')
        + zeile('Höchster Einsatz', money(b * st), `${st} Stufen à ${money(b)}`)
        + zeile('Gebühr je Handel', money(fee(b)), 'laut deinen Einstellungen')
        + zeile('Geprüft wird', 'alle 20 Sekunden', 'solange das Spiel läuft')
        + (b * st > (S.available || 0) ? `<div class="neg">Achtung: Dein verfügbares Guthaben (${money(S.available)}) reicht nicht für alle ${st} Stufen.</div>` : '');
    }
    $('#agBetrag').oninput = vorschau;
    $('#agStufen').onchange = vorschau;
    vorschau();

    vorlagenVerdrahten('ag',
      () => ({
        typ,
        saetze: $('#agSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
        amount: parseNum($('#agBetrag').value), maxSteps: +$('#agStufen').value,
        verkaufAnteil: parseNum($('#agVerkaufAnteil').value), mode: $('#agModus').value,
        ...artWerte(), takt: taktWert('agTrainTakt'),
        symbol, symbolName: symName,
      }),
      v => {
        $('#agSaetze').value = (v.saetze || []).join('\n');
        $('#agBetrag').value = inNum(v.amount || 100);
        $('#agStufen').value = Math.min(10, Math.max(1, v.maxSteps || 3));
        $('#agVerkaufAnteil').value = inNum(v.verkaufAnteil ?? 100);
        $('#agModus').value = v.mode === 'auto' ? 'auto' : 'ask';
        artHinweis();
        // Die beiden Lernkästen werden neu gebaut – nur so stehen wirklich alle Felder auf der Vorlage.
        $('#agLernBox').outerHTML = lernBlock('agLern', v.lernen, false);
        $('#agQBox').outerHTML = qBlock('agQ', v.q);
        qProfileVerdrahten('agQ');
        typSetzen(v.typ || 'saetze');
        if (!symbol && v.symbol) symbolSetzen(v.symbol, v.symbolName);
        vorschau();
      });

    /* Wertpapier wählen – aus der Suche oder aus einer Vorlage. Nur hier, damit der Bezugskurs
       der Vorschau nie zu einem anderen Papier gehört als das Feld darüber. */
    async function symbolSetzen(sym, nam) {
      symbol = sym; symName = nam || sym;
      if ($('#agGewaehlt')) $('#agGewaehlt').innerHTML = `Gewählt: <b>${esc(symName)}</b> <span class="muted">${esc(symbol)}</span>`;
      try { vorschauKurs = (await api.get('/api/quote?s=' + encodeURIComponent(symbol))).priceBase ?? null; } catch { vorschauKurs = null; }
      vorschau();
    }

    if (!a.symbol) {
      let timer;
      $('#agSuche').oninput = e => {
        clearTimeout(timer);
        const q = e.target.value.trim();
        if (!q) { $('#agTreffer').innerHTML = ''; return; }
        timer = setTimeout(async () => {
          try {
            const r = await api.get('/api/search?q=' + encodeURIComponent(q));
            $('#agTreffer').innerHTML = r.length
              ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
              : '<div class="sr muted">Nichts gefunden</div>';
            $$('#agTreffer .sr[data-s]').forEach(el => el.onclick = async () => {
              $('#agTreffer').innerHTML = ''; $('#agSuche').value = '';
              await symbolSetzen(el.dataset.s, el.dataset.n);
            });
          } catch (err) { $('#agTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
        }, 280);
      };
    }

    taktVerdrahten('agTrainTakt');

    function trainVerdrahten() {
      $$('#agTrainBox .chip[data-train]').forEach(b => b.onclick = async () => {
        if (!symbol) { toast('Bitte zuerst ein Wertpapier wählen', '', 'err'); return; }
        // Takt und Zeitraum müssen zusammenpassen – sonst rechnet der Server umsonst und meldet
        // am Ende nur, dass es in diesem Takt gar nicht so weit zurück Kurse gibt.
        const reich = taktReichweite(taktWert('agTrainTakt'));
        if (+$('#agTrainJahre').value * 365 > reich) {
          toast('Takt und Zeitraum passen nicht zusammen',
            `In diesem Takt gibt es Kurse nur rund ${reich} Tage zurück. Nimm einen kürzeren Zeitraum `
            + 'oder einen gröberen Takt.', 'err');
          return;
        }
        const art = b.dataset.train;
        const knoepfe = $$('#agTrainBox .chip[data-train]');
        knoepfe.forEach(x => { x.disabled = true; });
        const alt = b.textContent;
        b.textContent = 'Rechnet …';
        $('#agTrainErgebnis').innerHTML = `<div class="muted" style="margin-top:10px">${/mix$/.test(art)
          ? 'Zehntausende bis Millionen vollständige Pläne auf 16 Kernen – das dauert ein bis sechs '
            + 'Sekunden. Beim Q-Lerner und beim Lern-Agenten muss dabei für jede Einstellung auch noch '
            + 'gelernt werden.'
          : 'Viele Durchläufe – das dauert ein paar Sekunden.'}</div>`;
        try {
          const r = await api.post('/api/agent/antrainieren', {
            symbol, art,
            jahre: +$('#agTrainJahre').value, takt: taktWert('agTrainTakt'),
            amount: parseNum($('#agBetrag').value), maxSteps: +$('#agStufen').value,
            verkaufAnteil: parseNum($('#agVerkaufAnteil').value),
          });
          trainZeigen(r);
        } catch (e) {
          $('#agTrainErgebnis').innerHTML = `<div class="neg" style="margin-top:10px">${esc(e.message)}</div>`;
        } finally {
          knoepfe.forEach(x => { x.disabled = false; });
          b.textContent = alt;
        }
      });
    }

    const tp = x => (x >= 0 ? '+' : '') + nf(1, 1).format(x) + ' %';
    const tcls = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');
    const tkarte = (t, v, sub, cls = '') =>
      `<div class="probe-karte"><div class="t">${esc(t)}</div><div class="v ${cls}">${v}</div><div class="sub">${sub}</div></div>`;

    // Dieselbe Ehrlichkeit wie im Kauftraining: Der Lernteil darf nicht als Versprechen durchgehen.
    function trainWarnung(lern, pruef, halten) {
      const satz = pruef < 0 && lern > 0
        ? 'Im geprüften Teil hat dieser Vorschlag Geld verloren, obwohl er im Lernteil vorn lag. Das heißt meistens: '
          + 'Er passt zur Vergangenheit, nicht zur Zukunft. So würde ich ihn nicht mit echtem Geld laufen lassen.'
        : lern - pruef > 30
          ? 'Der geprüfte Teil fällt deutlich schwächer aus als der Lernteil – mit Vorsicht genießen.'
          : pruef < halten
            ? 'Im geprüften Teil wäre einfaches Liegenlassen besser gewesen.'
            : '';
      return satz ? `<p class="neg" style="font-weight:600;margin:10px 0 0">⚠ ${esc(satz)}</p>` : '';
    }

    function trainKopf(r) {
      return `<p class="muted" style="margin:10px 0 6px">${esc(r.name || r.symbol)} · Takt ${esc(r.taktName)} ·
        ${dt(r.von, false)} bis ${dt(r.bis, false)} · Lernteil ${nf(0).format(r.takteLernen)} Takte,
        Prüfteil ${nf(0).format(r.taktePruefen)} Takte · „nur halten“ hätte ${tp(r.haltenLern)} / ${tp(r.haltenPruef)}
        gebracht</p>${r.hinweis ? `<p class="neg" style="margin:0 0 6px">${esc(r.hinweis)}</p>` : ''}`;
    }

    /* Eine fertige Vorlage aus einem der drei Mischer: Einstellungen, Sätze, Stufen und
       Verkaufsanteil in einem Stück. Je nach Mischer kommen eigene Karten dazu. */
    function mixVorlage(titel, v, id, empfohlen, art) {
      if (!v) return '';
      const w = base();
      const eigene = art === 'qmix'
        ? `${tkarte('Lernfenster', nf(0).format(v.lernfenster) + ' Takte',
              `${nf(0).format(v.episoden)} Durchgänge, neu alle ${nf(0).format(v.neuAlle)} Takte`)}
           ${tkarte('Erkannte Lagen', nf(0).format(v.lagen) + ' von 180', 'kamen beim Lernen vor')}
           ${tkarte('Notbremse', v.verlust > 0 ? nf(1, 1).format(v.verlust) + ' %' : 'aus',
              v.verlust > 0 ? 'unter dem Einstand' : 'der Q-Lerner verkauft allein')}`
        : art === 'lernmix'
          ? `${tkarte('Verfahren', esc(v.verfahrenName),
                `Horizont ${nf(0).format(v.horizont)} Takte, Lernziel ${nf(1, 1).format(v.ziel)} %`)}
             ${tkarte('Lernfenster', nf(0).format(v.lernfenster) + ' Takte',
                `${nf(0).format(v.proben)} Proben, Grundrate ${nf(1, 1).format(v.grundrate)} %`)}
             ${tkarte('Kauf ab Zuversicht', nf(0).format(v.schwelle) + ' %', v.zuversichtVon >= 0
                ? `sie lag zwischen ${nf(0).format(v.zuversichtVon)} und ${nf(0).format(v.zuversichtBis)} %`
                : 'keine Schätzung zustande gekommen')}
             ${tkarte('Gewinnziel', nf(1, 1).format(v.gewinnziel) + ' %', v.verlust > 0
                ? `Verlustgrenze ${nf(1, 1).format(v.verlust)} %` : 'keine Verlustgrenze')}`
          : '';
      return `<h3 class="probe-h3">${empfohlen ? '★ ' : ''}${esc(titel)}</h3>
        <p class="muted" style="margin:0 0 6px">${esc(v.warum)}</p>
        <div class="probe-karten">
          ${tkarte('Prüfteil – zählt', tp(v.pruefErtrag),
            `Rückschlag ${nf(1, 1).format(v.pruefRueckschlag)} %, ${v.pruefHandel} Handel`, tcls(v.pruefErtrag))}
          ${tkarte('Lernteil', tp(v.lernErtrag),
            `Rückschlag ${nf(1, 1).format(v.lernRueckschlag)} %, ${v.lernHandel} Handel`, tcls(v.lernErtrag))}
          ${tkarte('Schlechtestes Drittel', tp(v.schlechtestesDrittel),
            'jedes Drittel des Lernteils einzeln', tcls(v.schlechtestesDrittel))}
          ${eigene}
          ${tkarte('Stufen', nf(0).format(v.stufen), `höchstens ${money(v.maxImMarkt, w)} gleichzeitig im Markt`)}
          ${tkarte('Verkauf', nf(0).format(v.verkaufAnteil) + ' %',
            v.verkaufAnteil >= 100 ? 'immer der ganze Bestand' : 'ein Rest bleibt liegen')}
        </div>
        ${v.saetze?.length
          ? `<div class="satz-deutung" style="margin-top:8px">${v.saetze.map(x => `<div>${esc(x)}</div>`).join('')}</div>`
          : '<p class="muted" style="margin:8px 0 0">Kein einziger Satz nötig – der Q-Lerner entscheidet beide Seiten allein.</p>'}
        <div class="btns links">
          <button type="button" class="btn small" data-uebernehmen="mix-${id}">Diese Vorlage übernehmen</button>
          <button type="button" class="btn small ghost" data-uebernehmen="mixprobe-${id}">Im Probelauf nachrechnen</button>
        </div>`;
    }

    /* Die zwölf besten Pläne – je Mischer andere Spalten. */
    function mixTabelle(art, zeilen) {
      const kopf = art === 'qmix'
        ? ['Fenster', 'Durchgänge', 'Neu alle', 'Stufen', 'Verkauf', 'Notbremse', 'Ertrag', 'schlecht. Drittel', 'Rückschlag']
        : art === 'lernmix'
          ? ['Verfahren', 'Horizont', 'Lernziel', 'Fenster', 'ab Zuversicht', 'Gewinnziel', 'Verlust', 'Stufen', 'Ertrag', 'schlecht. Drittel']
          : ['Ziel', 'Verlust', 'Nachkauf', 'gemessen an', 'Schnellverkauf', 'Stufen', 'Verkauf', 'Ertrag', 'schlecht. Drittel', 'Rückschlag'];
      const zeile = x => art === 'qmix'
        ? `<td class="r">${nf(0).format(x.lernfenster)}</td><td class="r">${nf(0).format(x.episoden)}</td>
           <td class="r">${nf(0).format(x.neuAlle)}</td><td class="r">${nf(0).format(x.stufen)}</td>
           <td class="r">${nf(0).format(x.verkaufAnteil)} %</td>
           <td class="r">${x.verlust > 0 ? nf(1, 1).format(x.verlust) + ' %' : '–'}</td>
           <td class="r ${tcls(x.ertrag)}">${tp(x.ertrag)}</td>
           <td class="r ${tcls(x.schlechtestesDrittel)}">${tp(x.schlechtestesDrittel)}</td>
           <td class="r">${nf(1, 1).format(x.rueckschlag)} %</td>`
        : art === 'lernmix'
          ? `<td>${esc(x.verfahren)}</td><td class="r">${nf(0).format(x.horizont)}</td>
             <td class="r">${nf(1, 1).format(x.lernziel)} %</td><td class="r">${nf(0).format(x.lernfenster)}</td>
             <td class="r">${nf(0).format(x.schwelle)} %</td><td class="r">${nf(1, 1).format(x.gewinnziel)} %</td>
             <td class="r">${x.verlust > 0 ? nf(1, 1).format(x.verlust) + ' %' : '–'}</td>
             <td class="r">${nf(0).format(x.stufen)}</td>
             <td class="r ${tcls(x.ertrag)}">${tp(x.ertrag)}</td>
             <td class="r ${tcls(x.schlechtestesDrittel)}">${tp(x.schlechtestesDrittel)}</td>`
          : `<td class="r">${nf(1, 1).format(x.ziel)} %</td>
             <td class="r">${x.verlust > 0 ? nf(1, 1).format(x.verlust) + ' %' : '–'}</td>
             <td class="r">${nf(2, 2).format(x.nachkauf)} %${x.anteil > 0
               ? `<div class="sub">${nf(0).format(x.anteil)} % des Bestands</div>` : ''}</td>
             <td>${x.aufLetztenKauf ? 'letzter Kauf' : 'Bezugskurs'}</td>
             <td class="r">${x.schnell > 0 ? '+' + nf(0).format(x.schnell) + ' %' : '–'}</td>
             <td class="r">${nf(0).format(x.stufen)}</td><td class="r">${nf(0).format(x.verkaufAnteil)} %</td>
             <td class="r ${tcls(x.ertrag)}">${tp(x.ertrag)}</td>
             <td class="r ${tcls(x.schlechtestesDrittel)}">${tp(x.schlechtestesDrittel)}</td>
             <td class="r">${nf(1, 1).format(x.rueckschlag)} %</td>`;
      return `<details class="lernbox"><summary>Die zwölf besten Pläne im Lernteil</summary>
        <div class="table-wrap"><table class="tbl">
          <tr>${kopf.map(h => `<th class="r">${esc(h)}</th>`).join('')}</tr>
          ${(zeilen || []).map(x => `<tr>${zeile(x)}</tr>`).join('')}
        </table></div></details>`;
    }

    function trainZeigen(r) {
      const e = r.ergebnis || {};
      let html = trainKopf(r);
      if (/mix$/.test(r.art)) {
        const g = e.gleich || {};
        const was = r.art === 'qmix' ? 'Q-Lerner' : r.art === 'lernmix' ? 'Lern-Agent' : 'Sätze';
        html += `<p class="muted" style="margin:10px 0 0"><b>${nf(0).format(e.gerechnet)}</b> vollständige Pläne
            (Raster „${esc(e.raster)}“${e.pfade ? `, ${nf(0).format(e.pfade)} Einstellungen des Lerners` : ''})
            auf ${nf(0).format(e.kerne)} Kernen gerechnet, in ${nf(1, 1).format(e.dauerMs / 1000)} Sekunden.
            Alle mit demselben Startguthaben von ${money(e.start, base())}, damit sie vergleichbar sind.
            ${r.art === 'mix'
              ? 'Jeder Plan hat sein eigenes Gewinnziel, seine eigene Verlustgrenze, seinen eigenen Nachkauf, seine eigene Stufenzahl und seinen eigenen Verkaufsanteil.'
              : 'Gelernt wird je Einstellung des Lerners nur einmal – was er lernt, hängt ja nicht daran, mit wie vielen Stufen man es danach benutzt. Deshalb sind so viele Pläne überhaupt bezahlbar.'}</p>
          <p class="neg" style="margin:6px 0 0">Je mehr Pläne durchprobiert werden, desto sicherer ist einer dabei,
            der nur zufällig zu diesem Zeitraum passt. Deshalb zählt allein die Spalte „Prüfteil“ – und am ehesten
            die erste Vorlage, die in <i>jedem</i> Drittel des Lernteils bestanden hat.</p>`
          + trainWarnung(e.empfohlen.lernErtrag, e.empfohlen.pruefErtrag, r.haltenPruef)
          + mixVorlage(`Empfohlene Vorlage für den ${was} – die zuverlässigste`, e.empfohlen, 'empfohlen', true, r.art)
          + (g.besteGleichEmpfohlen ? '' : mixVorlage('Größter Ertrag im Lernteil', e.besteErtrag, 'beste', false, r.art))
          + (g.ruhigGleichEmpfohlen || g.ruhigGleichBeste ? '' : mixVorlage('Die ruhigste unter den guten', e.ruhigste, 'ruhig', false, r.art))
          + `<h3 class="probe-h3">Was die 100 besten Pläne gemeinsam haben</h3>
            <p class="muted" style="margin:0 0 6px">Steht hinter einer Zeile „52 von 100“, ist die Sache ein
              Münzwurf. Erst ab etwa 80 von 100 hat der Zeitraum wirklich etwas dazu zu sagen.</p>
            <ul class="mix-gemeinsam">${(e.gemeinsam || []).map(x => `<li>${esc(x)}</li>`).join('')}</ul>`
          + mixTabelle(r.art, e.tabelle);
      } else if (r.art === 'saetze') {
        const block = (titel, v, id) => `<h3 class="probe-h3">${esc(titel)}</h3>
          <div class="probe-karten">
            ${tkarte('Lernteil', tp(v.lernErtrag), `Rückschlag ${nf(1, 1).format(v.lernRueckschlag)} %, ${v.lernHandel} Handel`, tcls(v.lernErtrag))}
            ${tkarte('Prüfteil – zählt', tp(v.pruefErtrag), `Rückschlag ${nf(1, 1).format(v.pruefRueckschlag)} %, ${v.pruefHandel} Handel`, tcls(v.pruefErtrag))}
            ${tkarte('Gewinnziel', nf(1, 1).format(v.ziel) + ' %', 'über dem Einstand')}
            ${tkarte('Nachkauf ab', nf(1, 1).format(v.nachkauf) + ' %', 'unter dem letzten Kauf')}
            ${tkarte('Verlustgrenze', nf(1, 1).format(v.verlust) + ' %', 'unter dem Einstand')}
          </div>
          <div class="satz-deutung" style="margin-top:8px">${v.saetze.map(x => `<div>${esc(x)}</div>`).join('')}</div>
          <div class="btns links"><button type="button" class="btn small" data-uebernehmen="${id}">Diese Sätze übernehmen</button></div>`;
        html += `<p class="muted" style="margin:10px 0 0">${nf(0).format(e.gerechnet)} Kombinationen durchgerechnet.</p>`
          + trainWarnung(e.besteErtrag.lernErtrag, e.besteErtrag.pruefErtrag, r.haltenPruef)
          + block('Bestes Ergebnis', e.besteErtrag, 'beste')
          + (e.gleich ? '' : block('Ruhigste unter den guten', e.ruhigste, 'ruhig'))
          + `<details class="lernbox"><summary>Die acht besten Kombinationen im Lernteil</summary>
            <div class="table-wrap"><table class="tbl">
              <tr><th class="r">Ziel</th><th class="r">Nachkauf</th><th class="r">Verlust</th>
                <th class="r">Ertrag</th><th class="r">Rückschlag</th><th class="r">Handel</th></tr>
              ${(e.gleichwertig || []).map(x => `<tr><td class="r">${nf(1, 1).format(x.ziel)} %</td>
                <td class="r">${nf(1, 1).format(x.nachkauf)} %</td><td class="r">${nf(1, 1).format(x.verlust)} %</td>
                <td class="r ${tcls(x.ertrag)}">${tp(x.ertrag)}</td><td class="r">${nf(1, 1).format(x.rueckschlag)} %</td>
                <td class="r">${nf(0).format(x.handel)}</td></tr>`).join('')}
            </table></div>
            <small class="hint">Liegen die Erträge dicht beieinander, ist der Unterschied Zufall – dann lieber die
              Zeile mit dem kleinsten Rückschlag nehmen.</small></details>`;
      } else if (r.art === 'q') {
        html += `<p class="muted">${nf(0).format(e.gerechnet)} Einstellungen durchgerechnet. Vorschlag:
          <b>${esc(e.name)}</b> – Lernfenster ${nf(0).format(e.lernfenster)}, ${nf(0).format(e.episoden)} Durchgänge.</p>
          <div class="probe-karten">
            ${tkarte('Lernteil', tp(e.lernErtrag), `Rückschlag ${nf(1, 1).format(e.lernRueckschlag)} %, ${e.lernHandel} Handel`, tcls(e.lernErtrag))}
            ${tkarte('Prüfteil – zählt', tp(e.pruefErtrag), `Rückschlag ${nf(1, 1).format(e.pruefRueckschlag)} %, ${e.pruefHandel} Handel`, tcls(e.pruefErtrag))}
            ${tkarte('Erkannte Lagen', nf(0).format(e.lagen) + ' von 180', 'beim Lernen vorgekommen')}
          </div>${trainWarnung(e.lernErtrag, e.pruefErtrag, r.haltenPruef)}
          <div class="btns links"><button type="button" class="btn small" data-uebernehmen="q">Diese Einstellung übernehmen</button></div>
          <details class="lernbox"><summary>Alle Einstellungen im Lernteil</summary>
            <div class="table-wrap"><table class="tbl">
              <tr><th>Einstellung</th><th class="r">Fenster</th><th class="r">Durchgänge</th><th class="r">Ertrag</th>
                <th class="r">Rückschlag</th><th class="r">Handel</th></tr>
              ${(e.alle || []).map(x => `<tr><td>${esc(x.name)}</td><td class="r">${nf(0).format(x.lernfenster)}</td>
                <td class="r">${nf(0).format(x.episoden)}</td><td class="r ${tcls(x.ertrag)}">${tp(x.ertrag)}</td>
                <td class="r">${nf(1, 1).format(x.rueckschlag)} %</td><td class="r">${nf(0).format(x.handel)}</td></tr>`).join('')}
            </table></div></details>`;
      } else if (e.leer) {
        html += `<p class="neg">Auf diesem Zeitraum kam keine Einstellung auf genug brauchbare Signale
          (mindestens zehn). Längeren Zeitraum oder feineren Takt versuchen.</p>`;
      } else {
        html += `<p class="muted">${nf(0).format(e.gerechnet)} Einstellungen durchgerechnet, bewertet am
          <b>Vorsprung vor der Grundrate</b> auf dem Prüfteil – eine Trefferquote von 76 % bei einer Grundrate von
          76 % ist nämlich nichts wert.</p>
          <div class="probe-karten">
            ${tkarte('Trefferquote', nf(1, 1).format(e.treffer) + ' %', `ab Zuversicht ${nf(0).format(e.schwelle)}, ${e.signale} Signale`, tcls(e.vorsprung))}
            ${tkarte('Grundrate', nf(1, 1).format(e.grundrate) + ' %', 'ohne jedes Modell')}
            ${tkarte('Vorsprung', tp(e.vorsprung), 'Prozentpunkte – das ist der Wert', tcls(e.vorsprung))}
            ${tkarte('Verfahren', esc(e.verfahrenName), `Horizont ${e.horizont}, Ziel ${nf(1, 1).format(e.ziel)} %`)}
            ${tkarte('Lernfenster', nf(0).format(e.lernfenster), `${nf(0).format(e.proben)} Proben`)}
          </div>
          ${e.vorsprung < 3 ? '<p class="neg" style="font-weight:600">⚠ Der Vorsprung vor der Grundrate ist winzig – '
            + 'dieses Modell weiß kaum mehr als ein Münzwurf. Dann lieber ohne Zuversichts-Satz arbeiten.</p>' : ''}
          <div class="satz-deutung" style="margin-top:8px"><div>${esc(e.satz)}</div></div>
          <div class="btns links">
            <button type="button" class="btn small" data-uebernehmen="lernen">Einstellung übernehmen</button>
            <button type="button" class="btn small ghost" data-uebernehmen="lernsatz">Einstellung und Satz übernehmen</button>
          </div>
          <details class="lernbox"><summary>Die acht besten Einstellungen</summary>
            <div class="table-wrap"><table class="tbl">
              <tr><th>Verfahren</th><th class="r">Horizont</th><th class="r">Ziel</th><th class="r">Fenster</th>
                <th class="r">ab Zuversicht</th><th class="r">Treffer</th><th class="r">Grundrate</th><th class="r">Vorsprung</th></tr>
              ${(e.alle || []).map(x => `<tr><td>${esc(x.verfahren)}</td><td class="r">${x.horizont}</td>
                <td class="r">${nf(1, 1).format(x.ziel)} %</td><td class="r">${nf(0).format(x.lernfenster)}</td>
                <td class="r">${nf(0).format(x.schwelle)}</td><td class="r">${nf(1, 1).format(x.treffer)} %</td>
                <td class="r">${nf(1, 1).format(x.grundrate)} %</td>
                <td class="r ${tcls(x.vorsprung)}">${tp(x.vorsprung)}</td></tr>`).join('')}
            </table></div></details>`;
      }
      $('#agTrainErgebnis').innerHTML = html;
      $$('#agTrainErgebnis [data-uebernehmen]').forEach(b => b.onclick = () => trainUebernehmen(b.dataset.uebernehmen, r));
    }

    /* Vorlage aus einem der drei Mischer: füllt alle zugehörigen Felder – oder geht damit in den
       Probelauf, wo dieselbe Vorlage noch einmal durch den richtigen Satz-Übersetzer läuft. */
    function mixUebernehmen(welches, r) {
      const e = r.ergebnis || {};
      const [was, id] = welches.split('-');
      const v = id === 'beste' ? e.besteErtrag : id === 'ruhig' ? e.ruhigste : e.empfohlen;
      if (!v) return;
      const art = r.art;
      const qWerte = { lernfenster: v.lernfenster, episoden: v.episoden, neuAlle: v.neuAlle };
      const lernWerte = {
        aktiv: true, verfahren: v.verfahren, horizont: v.horizont, ziel: v.ziel,
        lernfenster: v.lernfenster, nachbarn: v.nachbarn, neuAlle: v.neuAlle,
      };

      if (was === 'mixprobe') {
        const daten = {
          symbol, name: symName, saetze: v.saetze || [],
          art: art === 'qmix' ? 'q' : 'saetze',
          amount: parseNum($('#agBetrag').value), maxSteps: v.stufen, verkaufAnteil: v.verkaufAnteil,
          start: e.start, von: r.von, bis: r.bis, takt: r.takt,
          herkunft: { id: a.id || null, mode: $('#agModus').value, active: a.active ?? true },
        };
        if (art === 'qmix') daten.q = qWerte;
        if (art === 'lernmix') daten.lernen = lernWerte;
        closeModal();
        probeFuellen(daten);
        return;
      }

      $('#agSaetze').value = (v.saetze || []).join('\n');
      $('#agStufen').value = v.stufen;
      $('#agVerkaufAnteil').value = inNum(v.verkaufAnteil);
      let was2 = 'Sätze, Stufen und Verkaufsanteil';
      if (art === 'qmix') {
        $('#agQFenster').value = v.lernfenster;
        $('#agQEpisoden').value = v.episoden;
        $('#agQNeuAlle').value = v.neuAlle;
        $('#agQWeitblick').value = 0;             // der Mischer rechnet mit 20 Takten
        if ($('#agQProfil')) $('#agQProfil').value = '';
        qProfileVerdrahten('agQ');
        was2 = 'Q-Einstellungen, Stufen, Verkaufsanteil und Notbremse';
      } else if (art === 'lernmix') {
        $('#agLernVerfahren').value = v.verfahren;
        $('#agLernHorizont').value = v.horizont;
        $('#agLernZiel').value = inNum(v.ziel);
        $('#agLernFenster').value = v.lernfenster;
        $('#agLernNachbarn').value = v.nachbarn;
        $('#agLernNeuAlle').value = v.neuAlle;
        was2 = 'Lern-Einstellungen, Schwellen, Stufen und Verkaufsanteil';
      }
      // typSetzen füllt danach die einfachen Zahlenfelder aus genau diesen Sätzen.
      typSetzen(art === 'qmix' ? 'q' : art === 'lernmix' ? 'lernen' : 'saetze');
      toast('Vorlage eingesetzt', was2 + ' – noch nicht gespeichert', 'ok');
    }

    function trainUebernehmen(welches, r) {
      const e = r.ergebnis || {};
      if (welches.startsWith('mix')) { mixUebernehmen(welches, r); return; }
      if (welches === 'beste' || welches === 'ruhig') {
        const v = welches === 'beste' ? e.besteErtrag : e.ruhigste;
        $('#agSaetze').value = v.saetze.join('\n');
        deuten();
        toast('Sätze eingesetzt', 'Noch nicht gespeichert – unten auf Speichern drücken', 'ok');
      } else if (welches === 'q') {
        $('#agQFenster').value = e.lernfenster;
        $('#agQEpisoden').value = e.episoden;
        $('#agQNeuAlle').value = e.neuAlle;
        $('#agQWeitblick').value = 0;             // das Antrainieren rechnet mit 20 Takten
        if ($('#agQProfil')) $('#agQProfil').value = '';
        qProfileVerdrahten('agQ');
        toast('Einstellung eingesetzt', 'Noch nicht gespeichert', 'ok');
      } else {
        $('#agLernVerfahren').value = e.verfahren;
        $('#agLernHorizont').value = e.horizont;
        $('#agLernZiel').value = inNum(e.ziel);
        $('#agLernFenster').value = e.lernfenster;
        $('#agLernNachbarn').value = e.nachbarn;
        $('#agLernNeuAlle').value = e.neuAlle;
        if (welches === 'lernsatz') {
          satzSetzen($('#agSaetze'), { zuversicht: e.schwelle });
          einfachFuellen();
          deuten();
        }
        toast('Einstellung eingesetzt', 'Noch nicht gespeichert', 'ok');
      }
    }

    // Was aus der gewählten Art im Datenmodell wird – einmal hier, für Speichern und Probelauf.
    const artWerte = () => ({
      art: typ === 'q' ? 'q' : 'saetze',
      lernen: { ...lernLesen('agLern'), aktiv: typ === 'lernen' },
      q: qLesen('agQ'),
    });

    /* Vor dem Absenden in der Sprache der gewählten Art prüfen. Ohne das meldet der Server bloß
       „Schreibe dem Agenten mindestens einen Satz“ – und wer gerade einen Lern-Agenten baut, sucht
       dann vergeblich ein Satzfeld, das er gar nicht braucht. */
    function fehltWas() {
      const zeilen = $('#agSaetze').value.split('\n').map(z => z.trim()).filter(Boolean);
      const hat = pruef => zeilen.some(z => SATZBAU[pruef].ist(z));
      if (typ === 'lernen') {
        if (!hat('zuversicht')) {
          return 'Trage bei „Kaufen ab Zuversicht“ eine Zahl ein – zum Beispiel 65. Sonst weiß der Lern-Agent nicht, '
            + 'ab wann er kaufen soll.';
        }
        if (!hat('ziel') && !hat('verlust')) {
          return 'Trage ein Gewinnziel oder eine Verlustgrenze ein. Ohne beides würde der Agent nur kaufen und nie '
            + 'wieder verkaufen.';
        }
        return '';
      }
      if (typ === 'saetze' && !zeilen.length) {
        return 'Schreibe dem Satz-Agenten mindestens einen Satz. Die Beispiel-Knöpfe unter dem Feld setzen dir einen '
          + 'ein, den du dann nur noch änderst.';
      }
      return '';
    }

    $('#agProbe').onclick = () => {
      const daten = {
        symbol, name: symName, saetze: $('#agSaetze').value,
        amount: parseNum($('#agBetrag').value), maxSteps: +$('#agStufen').value,
        verkaufAnteil: parseNum($('#agVerkaufAnteil').value),
        ...artWerte(),
        // Damit der Probelauf zurückfindet: Von hier aus ging es los.
        herkunft: { id: a.id || null, mode: $('#agModus').value, active: a.active ?? true },
      };
      closeModal();
      probeFuellen(daten);
    };

    $('#agSpeichern').onclick = async () => {
      if (!symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const fehlt = fehltWas();
      if (fehlt) { toast(typInfo(typ).name + ': da fehlt noch etwas', fehlt, 'err'); return; }
      const modus = $('#agModus').value;
      if (modus === 'auto' && !await fragen('Der Agent handelt dann ohne Rückfrage. Wirklich so?')) return;
      try {
        const r = await api.post('/api/agent', {
          id: a.id, symbol,
          saetze: $('#agSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
          amount: parseNum($('#agBetrag').value),
          maxSteps: +$('#agStufen').value,
          verkaufAnteil: parseNum($('#agVerkaufAnteil').value),
          pause: $('#agPause') ? Math.max(0, Math.round(parseNum($('#agPause').value) || 0)) : undefined,
          mode: modus, active: a.active ?? true,
          ...artWerte(),
        });
        closeModal();
        toast(neu ? 'Agent angelegt' : 'Agent gespeichert', neu ? 'Eingepegelt bei ' + px(r.refPrice, base()) : symName || '', 'ok');
        await refresh();
        if (neu && view !== 'agent') setView('agent');
      } catch (e) { toast('Fehler', e.message, 'err'); }
    };
  }

  /* ───────── Takt („Aktualisierungsrate“) ─────────
     Dieselbe Auswahl im Probelauf und beim Antrainieren. Neben den festen Abständen des
     Kursdienstes geht auch eine eigene Zahl: „4h“ = alle vier Stunden, „3d“ = alle drei Tage.
     Der Server setzt solche Takte aus Stunden- bzw. Tageskerzen zusammen
     (Services/Boerse/BoersenTakt.cs). */
  const TAKT_OPTIONEN = [
    ['5m', 'alle 5 Minuten'],
    ['15m', 'alle 15 Minuten'],
    ['60m', 'jede Stunde'],
    ['2h', 'alle 2 Stunden'],
    ['4h', 'alle 4 Stunden'],
    ['12h', 'alle 12 Stunden'],
    ['1d', 'jeden Börsentag zum Schlusskurs'],
    ['2d', 'alle 2 Börsentage'],
    ['3d', 'alle 3 Börsentage'],
    ['1wk', 'jede Woche'],
    ['1mo', 'jeden Monat'],
    ['xh', 'eigene Zahl: alle … Stunden'],
    ['xd', 'eigene Zahl: alle … Börsentage'],
  ];

  /* Wie viele Tage der Kursdienst in diesem Takt zurückreicht – dieselbe Grenze wie
     „MaxTageZurueck“ in Services/Boerse/BoersenTakt.cs. 100000 heißt: so weit es das Papier gibt.
     Die Zahl steht nur hier: Die Takt-Liste, die Zeitraum-Knöpfe und der Hinweis darunter rechnen
     alle damit, damit nirgends eine andere Grenze behauptet wird als die, die wirklich gilt. */
  const taktReichweite = s => (/^(5m|15m)$/.test(s) ? 55 : /^(60m|xh|\d+h)$/.test(s) ? 700 : 100000);
  const reichweiteText = s => {
    const r = taktReichweite(s);
    return r >= 36500 ? '' : r > 400 ? ` – nur die letzten rund ${nf(1, 1).format(r / 365)} Jahre`
      : ` – nur die letzten rund ${r} Tage`;
  };

  function taktFeld(id, wert = '1d', etikett = 'Takt – so oft wird der Agent gefragt') {
    return `<label class="field"><span>${esc(etikett)}</span>
      <div class="input-row">
        <select id="${id}">${TAKT_OPTIONEN.map(([k, n]) =>
          `<option value="${k}" ${k === wert ? 'selected' : ''}>${esc(n + reichweiteText(k))}</option>`).join('')}</select>
        <input id="${id}Zahl" type="number" min="1" max="90" value="4" style="max-width:5.5em;display:none">
      </div>
      <small class="hint" id="${id}Info"></small></label>`;
  }

  /* Der Wert, der an den Server geht: „1d“, „60m“ – oder „7h“/„5d“ aus dem Zahlenfeld. */
  function taktWert(id) {
    const v = $('#' + id).value;
    if (v !== 'xh' && v !== 'xd') return v;
    const n = Math.max(1, Math.min(v === 'xh' ? 72 : 90, Math.round(+$('#' + id + 'Zahl').value || 1)));
    return n + (v === 'xh' ? 'h' : 'd');
  }

  function taktVerdrahten(id, beiWechsel) {
    const sel = $('#' + id), zahl = $('#' + id + 'Zahl'), info = $('#' + id + 'Info');
    const zeigen = () => {
      const eigen = sel.value === 'xh' || sel.value === 'xd';
      zahl.style.display = eigen ? '' : 'none';
      zahl.max = sel.value === 'xh' ? 72 : 90;
      info.textContent = eigen
        ? (sel.value === 'xh'
          ? 'Eigene Zahl in Stunden (1 bis 72). Der Server fasst dafür Stundenkerzen zusammen.'
          : 'Eigene Zahl in Börsentagen (1 bis 90). Der Server fasst dafür Tageskerzen zusammen.')
        : (TAKT_OPTIONEN.find(x => x[0] === sel.value) || ['', ''])[1];
      // Der Hinweis gehört zu JEDEM zusammengefassten Takt, nicht zu einer Handvoll aufgezählter.
      // Hier stand bis zum 25.12.2026 /^(2h|4h|12h|2d|3d)$/ – seit der Takt-Leiter mit ihren
      // Halbstundenstufen (30m bis 1110m) fehlte der Hinweis genau dort, wo er am nötigsten ist.
      // Grundkerzen sind 5m, 15m, 60m, 1d, 1wk und 1mo; alles andere entsteht durch Zusammenfassen.
      if (eigen || !/^(5m|15m|60m|1d|1wk|1mo)$/.test(sel.value))
        info.textContent += ' Gezählt werden Kerzen, nicht Uhrzeit: Bei Aktien dauert ein Börsentag nur gut '
          + 'sechs Stunden, „alle 4 Stunden“ heißt dort also knapp zweimal am Tag. Bei Kryptowährungen stimmt es auf die Stunde.';
      if (beiWechsel) beiWechsel();
    };
    sel.onchange = zeigen;
    zahl.oninput = () => { if (beiWechsel) beiWechsel(); };
    zeigen();
  }

  /* Takt im Auswahlfeld setzen – auch eine eigene Zahl wie „6h“. */
  function taktSetzen(id, wert) {
    const sel = $('#' + id);
    if (!sel) return;
    if ([...sel.options].some(o => o.value === wert)) sel.value = wert;
    else {
      const m = /^(\d+)(h|d)$/.exec(wert || '');
      if (!m) return;
      sel.value = m[2] === 'h' ? 'xh' : 'xd';
      $('#' + id + 'Zahl').value = m[1];
    }
    sel.onchange?.();
  }

  /* ───────── Probelauf auf alte Kurse ─────────
     Der Agent sieht dabei immer nur die Kurse bis zum jeweiligen Zeitpunkt – siehe
     Services/Boerse/BoersenSpielProbelauf.cs. Das Depot bleibt unberührt. */
  /* Die Knöpfe setzen nur noch den Zeitraum, nicht mehr den Takt: Takt und Zeitraum sind zwei
     Fragen, und solange beide in einem Knopf steckten, konnte man einen Takt gar nicht erst
     wählen, zu dem kein Knopf gehörte (etwa „alle 15 Minuten“). Welcher Knopf im gewählten Takt
     überhaupt geht, entscheidet taktReichweite() – was nicht geht, wird ausgegraut. */
  const ZEITRAEUME = [
    ['Letzte 7 Tage', -7, 0],
    ['Letzter Monat', -30, 0],
    ['Letzte 3 Monate', -91, 0],
    ['Letztes halbes Jahr', -182, 0],
    ['Letztes Jahr', -365, 0],
    ['Letzte 2 Jahre', -730, 0],
    ['Letzte 5 Jahre', -1826, 0],
    ['Letzte 10 Jahre', -3652, 0],
    ['Finanzkrise 2008', '2007-10-01', '2009-06-30'],
    ['Corona-Absturz 2020', '2020-01-02', '2020-12-31'],
    ['Hausse 2021', '2021-01-01', '2021-12-31'],
    ['Zinswende 2022', '2022-01-03', '2022-12-30'],
  ];
  /* Wie viele Tage ein Knopf zurückgreift – daran hängt, ob er im gewählten Takt möglich ist. */
  const zeitraumTage = z => Math.round((Date.now() - Date.parse(datum(z[1]) + 'T00:00:00Z')) / 86400000);
  const TAGE = t => new Date(Date.now() + t * 86400000).toISOString().slice(0, 10);
  const datum = v => (typeof v === 'number' ? TAGE(v) : v);

  let probeSymbol = null, probeName = null, probeLern = { ...LERNVORGABE }, probeQ = { ...QVORGABE }, probeArt = 'saetze';
  /* Woher der Probelauf gefüllt wurde: aus dem Dialog oder aus der Zeile eines angelegten Agenten.
     Daran hängt der Rückweg – ohne ihn säße man nach dem Lauf am Ende einer langen Seite fest. */
  let probeHerkunft = null;
  /* Das Ergebnis des letzten Laufs in einer Zeile – wird einer Vorlage als Notiz mitgegeben. */
  let probeNotiz = null;

  let probeGebaut = false;
  function probeSicherstellen() {
    if (probeGebaut || !S?.initialized) return;
    probeGebaut = true;
    probeAufbauen();
  }

  function probeFuellen(d = {}) {
    probeSicherstellen();
    if (!probeGebaut) { toast('Einen Moment', 'Der Spielstand wird noch geladen.', ''); return; }
    probeHerkunft = d.herkunft || null;
    probeNotiz = null;   // Das Ergebnis gehört zum vorigen Lauf, nicht zu diesen neuen Werten.
    if (d.symbol) { probeSymbol = d.symbol; probeName = d.name || d.symbol; }
    if (d.saetze != null) $('#pbSaetze').value = Array.isArray(d.saetze) ? d.saetze.join('\n') : d.saetze;
    if (d.amount) $('#pbBetrag').value = inNum(d.amount);
    if (d.maxSteps) $('#pbStufen').value = d.maxSteps;
    if (d.verkaufAnteil) $('#pbVerkaufAnteil').value = inNum(d.verkaufAnteil);
    if (d.start) $('#pbStart').value = inNum(Math.round(d.start));
    // Zeitraum und Takt kommen als Unix-Sekunden bzw. als Takt-Schlüssel („1d“, „4h“) herein.
    if (d.von) $('#pbVon').value = new Date(d.von * 1000).toISOString().slice(0, 10);
    if (d.bis) $('#pbBis').value = new Date(d.bis * 1000).toISOString().slice(0, 10);
    if (d.takt) taktSetzen('pbTakt', d.takt);
    if (d.lernen) {
      probeLern = { ...LERNVORGABE, ...d.lernen };
      $('#pbLernBox').outerHTML = lernBlock('pbLern', probeLern, false);
    }
    if (d.q) {
      probeQ = { ...QVORGABE, ...d.q };
      $('#pbQBox').outerHTML = qBlock('pbQ', probeQ);
      qProfileVerdrahten('pbQ');
    }
    if (d.art || d.lernen) {
      probeArt = typVon({ art: d.art, lernen: d.lernen });
      $('#pbArt').value = probeArt;
      probeArtHinweis();
    }
    probeKopf();
    probeDeuten();
    if (view !== 'agent') setView('agent');
    $('#probePanel').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /* Einen angelegten Agenten vollständig in den Probelauf übernehmen: Sätze, Einsatz, Stufen,
     Verkaufsanteil, Betriebsart und beide Lerner. Nur so prüft der Probelauf wirklich diesen Agenten
     und nicht bloß seine Sätze. Das Startguthaben wird so gewählt, dass alle Stufen bezahlbar sind. */
  const probeUebernehmen = a => {
    probeFuellen({
      symbol: a.symbol, name: a.name, saetze: (a.regeln || []).map(r => r.satz),
      amount: a.amount, maxSteps: a.maxSteps, verkaufAnteil: a.verkaufAnteil ?? 100,
      start: Math.max(10000, Math.ceil(a.amount * (a.maxSteps || 1) * 1.05)),
      art: a.art || 'saetze', lernen: a.lernen, q: a.q,
      herkunft: { id: a.id, mode: a.mode, active: a.active },
    });
    toast('Agent übernommen', `„${a.name}“ – Zeitraum wählen und Probelauf starten`, 'ok');
  };

  function probeKopf() {
    $('#pbGewaehlt').innerHTML = probeSymbol
      ? `Wertpapier: <b>${esc(probeName || probeSymbol)}</b> <span class="muted">${esc(probeSymbol)}</span>`
      : '<span class="muted">Noch kein Wertpapier gewählt.</span>';
    $$('#probePanel [data-pb="agent"]').forEach(b => { b.textContent = probeAgentName(); });
  }

  /* ───────── Der Rückweg aus dem Probelauf ─────────
     Der Probelauf ist eine Sackgasse, wenn er nur rechnet: Der Dialog ist zu, das Ergebnis steht
     am Ende einer langen Seite, und die eingestellten Werte stecken nur noch in diesen Feldern.
     Darum gibt es die Knöpfe unten doppelt – einmal unter dem Formular, einmal unter dem
     Ergebnis – und sie führen genau dahin zurück, woher man gekommen ist. */
  /* Zu welchem angelegten Agenten diese Felder gehören: dem, von dem der Probelauf kam – und
     sonst dem, der schon auf diesem Wertpapier sitzt (mehr als einen je Papier gibt es nicht).
     So legt der Knopf nie einen zweiten an, den der Server ohnehin ablehnen würde. */
  function probeAgent() {
    const liste = S?.agents || [];
    return (probeHerkunft?.id ? liste.find(x => x.id === probeHerkunft.id) : null)
      || (probeSymbol ? liste.find(x => x.symbol === probeSymbol) : null) || null;
  }
  const probeAgentName = () => {
    const a = probeAgent();
    return a ? `Werte in den Agenten „${a.name}“ übernehmen` : 'Agent mit diesen Werten anlegen';
  };

  const probeAktionen = unten => `<div class="btns probe-aktionen">
    ${unten ? '' : '<button class="btn" id="pbStarten">Probelauf starten</button>'}
    <button type="button" class="btn ghost" data-pb="agent">${esc(probeAgentName())}</button>
    ${vorlagenMoeglich() ? '<button type="button" class="btn ghost" data-pb="vorlage">Diese Einstellung als Vorlage speichern</button>' : ''}
    ${unten ? '<button type="button" class="btn ghost" data-pb="oben">↑ Zurück zu den Feldern</button>' : ''}
    <button type="button" class="btn ghost" data-pb="agenten">Zu „Meine Agenten“</button>
  </div>`;

  /* Aus den Feldern des Probelaufs einen Agenten machen. Kam der Probelauf von einem angelegten
     Agenten, wird genau dieser geändert – sonst entsteht ein neuer mit diesen Werten. */
  function probeZuAgent() {
    if (!probeSymbol) { toast('Bitte zuerst ein Wertpapier wählen', '', 'err'); return; }
    const typ = $('#pbArt').value;
    const alt = probeAgent();
    agentDialog({
      id: alt?.id, symbol: probeSymbol, name: probeName, refPrice: alt?.refPrice,
      amount: parseNum($('#pbBetrag').value), maxSteps: +$('#pbStufen').value,
      verkaufAnteil: parseNum($('#pbVerkaufAnteil').value),
      mode: alt?.mode || probeHerkunft?.mode || 'ask',
      active: alt?.active ?? probeHerkunft?.active ?? true,
      regeln: $('#pbSaetze').value.split('\n').map(z => z.trim()).filter(Boolean).map(satz => ({ satz })),
      art: typ === 'q' ? 'q' : 'saetze',
      lernen: { ...lernLesen('pbLern'), aktiv: typ === 'lernen' },
      q: pbQLesen(),
    });
  }

  // Im Probelauf wird dieselbe Art gewählt wie beim Agenten – und es ist auch nur deren Block sichtbar.
  function probeArtHinweis() {
    const typ = $('#pbArt').value;
    $('#pbQWrap').hidden = typ !== 'q';
    $('#pbLernWrap').hidden = typ !== 'lernen';
    // Hier steht „kurz“ statt „info“: Die drei Zahlenfelder des Agenten-Dialogs gibt es im Probelauf
    // nicht, hier wird direkt mit Sätzen gearbeitet.
    $('#pbArtInfo').textContent = typInfo(typ).kurz
      + (typ === 'q' ? ' Im Satzfeld wirken hier nur Verkaufssätze – als Notbremse.'
        : typ === 'lernen' ? ' Dafür braucht das Satzfeld einen Satz über die Zuversicht; „Auf alte Kurse loslassen“ '
          + 'bringt ihn aus dem Agenten gleich mit.' : '');
  }

  let probeTimer;
  function probeDeuten() {
    clearTimeout(probeTimer);
    probeTimer = setTimeout(() => saetzePruefen($('#pbSaetze').value, $('#pbDeutung')), 350);
  }

  function probeAufbauen() {
    const w = cs(base());
    $('#probeForm').innerHTML = `
      ${vorlagenZeile('pb')}
      <label class="field"><span>Wertpapier</span><div class="search-box">
        <input id="pbSuche" type="search" placeholder="Name, Kürzel oder ISIN" autocomplete="off">
        <div class="search-results" id="pbTreffer"></div></div></label>
      <p class="muted" id="pbGewaehlt"></p>
      <div class="chips links" id="pbZeitraeume">${ZEITRAEUME.map((z, i) =>
        `<button type="button" class="chip" data-z="${i}">${esc(z[0])}</button>`).join('')}</div>
      <small class="hint" id="pbZeitraumInfo"></small>
      <div class="row2">
        <label class="field"><span>Von</span><input id="pbVon" type="date" value="${TAGE(-365)}" max="${TAGE(0)}"></label>
        <label class="field"><span>Bis</span><input id="pbBis" type="date" value="${TAGE(0)}" max="${TAGE(0)}"></label>
        ${taktFeld('pbTakt', '1d')}
      </div>
      <div class="row2">
        <label class="field"><span>Startguthaben in ${esc(w)}</span><input id="pbStart" type="text" inputmode="decimal" value="10.000"></label>
        <label class="field"><span>Einsatz je Stufe in ${esc(w)}</span><input id="pbBetrag" type="text" inputmode="decimal" value="1.000"></label>
        <label class="field"><span>Stufen</span><select id="pbStufen">${
          Array.from({ length: 10 }, (_, i) => i + 1).map(n => `<option value="${n}" ${n === 3 ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
        <label class="field"><span>Verkauf höchstens … % des Bestands</span>
          <div class="input-row"><input id="pbVerkaufAnteil" type="text" inputmode="decimal" value="100">
          <span class="unit">%</span></div></label>
      </div>
      <label class="field"><span>Welcher Agent?</span>
        <select id="pbArt">${TYPEN.map(x => `<option value="${x.id}">${esc(x.name)} – ${esc(x.kurz)}</option>`).join('')}</select>
        <small class="hint" id="pbArtInfo"></small></label>
      <label class="field"><span>Die Sätze – ein Satz je Zeile</span>
        <textarea id="pbSaetze" rows="4" spellcheck="false">Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt
Verkaufen, wenn der Kurs 10 Prozent unter dem Einstand liegt
Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt</textarea></label>
      <div class="chips links" id="pbBeispiele">${beispielKnoepfe('pbSaetze')}</div>
      ${baukasten('pb')}
      <div class="satz-deutung" id="pbDeutung"></div>
      <div id="pbLernWrap" hidden>${lernBlock('pbLern', probeLern, false)}</div>
      <div id="pbQWrap" hidden>${qBlock('pbQ', probeQ)}</div>
      ${probeAktionen(false)}`;

    probeKopf();

    vorlagenVerdrahten('pb',
      () => {
        const typ = $('#pbArt').value;
        return {
          typ,
          saetze: $('#pbSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
          amount: parseNum($('#pbBetrag').value), maxSteps: +$('#pbStufen').value,
          verkaufAnteil: parseNum($('#pbVerkaufAnteil').value),
          mode: probeHerkunft?.mode || 'ask',
          lernen: { ...lernLesen('pbLern'), aktiv: typ === 'lernen' }, q: pbQLesen(),
          start: parseNum($('#pbStart').value),
          takt: taktWert('pbTakt'), von: $('#pbVon').value, bis: $('#pbBis').value,
          symbol: probeSymbol, symbolName: probeName,
        };
      },
      v => {
        probeFuellen({
          saetze: v.saetze || [], amount: v.amount, maxSteps: v.maxSteps, verkaufAnteil: v.verkaufAnteil,
          start: v.start || 0,
          art: v.typ === 'q' ? 'q' : 'saetze',
          lernen: { ...(v.lernen || {}), aktiv: v.typ === 'lernen' }, q: v.q,
          takt: v.takt || '1d',
          // Zeitraum und Wertpapier nur, wenn die Vorlage sie kennt – sonst bleibt stehen, was da ist.
          ...(v.von ? { von: Date.parse(v.von + 'T12:00:00Z') / 1000 } : {}),
          ...(v.bis ? { bis: Date.parse(v.bis + 'T12:00:00Z') / 1000 } : {}),
          ...(probeSymbol || !v.symbol ? {} : { symbol: v.symbol, name: v.symbolName }),
          herkunft: probeHerkunft,
        });
      });

    // Eine Leiste steht fest im Formular, die zweite entsteht mit dem Ergebnis – darum über das
    // Panel verdrahtet und nicht über die einzelnen Knöpfe.
    $('#probePanel').addEventListener('click', e => {
      const b = e.target.closest('[data-pb]');
      if (!b) return;
      const was = b.dataset.pb;
      if (was === 'agent') probeZuAgent();
      else if (was === 'vorlage') vorlageSpeichern('pb', probeNotiz ? { notiz: probeNotiz } : {});
      else if (was === 'oben') $('#probeForm').scrollIntoView({ behavior: 'smooth', block: 'start' });
      else if (was === 'agenten') $('#agentTable').closest('.panel').scrollIntoView({ behavior: 'smooth', block: 'start' });
    });

    $('#pbSaetze').oninput = probeDeuten;
    probeDeuten();
    beispieleVerdrahten($('#pbBeispiele'), $('#pbSaetze'), probeDeuten);
    baukastenVerdrahten('pb', $('#pbSaetze'), probeDeuten);
    taktVerdrahten('pbTakt', () => zeitraumPruefen());
    $('#pbArt').value = probeArt;
    $('#pbArt').onchange = probeArtHinweis;
    probeArtHinweis();
    qProfileVerdrahten('pbQ');

    $$('#pbZeitraeume .chip').forEach(b => b.onclick = () => {
      const z = ZEITRAEUME[+b.dataset.z];
      $('#pbVon').value = datum(z[1]);
      $('#pbBis').value = datum(z[2]);
      // Passt der Takt nicht mehr zum Zeitraum, wird er mitgezogen – lieber gleich den gröberen
      // Takt einstellen als den Nutzer in die Fehlermeldung des Servers laufen lassen.
      const tage = zeitraumTage(z);
      if (tage > taktReichweite(taktWert('pbTakt'))) {
        const neu = tage > 700 ? '1d' : '60m';
        taktSetzen('pbTakt', neu);
        toast('Takt mitgestellt', `So weit zurück gibt es nur gröbere Kurse – Takt auf „${
          neu === '1d' ? 'jeden Börsentag' : 'jede Stunde'}“ gestellt.`, '');
      }
      zeitraumPruefen();
    });

    ['#pbVon', '#pbBis'].forEach(s => { $(s).onchange = zeitraumPruefen; });
    zeitraumPruefen();

    /* Was im gewählten Takt überhaupt geht – in einer Zeile unter den Knöpfen, bevor der Server
       es als Fehler sagen muss. Ausgegraute Knöpfe reichen weiter zurück, als es in diesem Takt
       Kurse gibt. */
    function zeitraumPruefen() {
      const takt = taktWert('pbTakt');
      const reich = taktReichweite(takt);
      const wahl = $('#pbTakt').value;
      const name = wahl === 'xh' ? `alle ${parseInt(takt, 10)} Stunden`
        : wahl === 'xd' ? `alle ${parseInt(takt, 10)} Börsentage`
        : (TAKT_OPTIONEN.find(x => x[0] === wahl) || ['', takt])[1];
      $$('#pbZeitraeume .chip').forEach(b => {
        const geht = zeitraumTage(ZEITRAEUME[+b.dataset.z]) <= reich;
        b.classList.toggle('aus', !geht);
        b.title = geht ? '' : `Im Takt „${name}“ gibt es nur die letzten ${reich} Tage – `
          + 'drückst du trotzdem, wird der Takt mitgestellt.';
      });
      const grenze = TAGE(-reich);
      const zuFrueh = reich < 36500 && $('#pbVon').value && $('#pbVon').value < grenze;
      $('#pbZeitraumInfo').innerHTML = reich >= 36500
        ? `Im Takt „${esc(name)}“ reichen die Kurse so weit zurück, wie es das Wertpapier gibt.`
        : `Im Takt „${esc(name)}“ gibt es Kurse nur rund ${reich} Tage zurück, also ab ${grenze}. `
          + 'Beim Q-Lerner und beim Lern-Agenten geht davon noch sein Lernfenster als Vorlauf ab.'
          + (zuFrueh ? ` <b class="neg">Dein Anfang liegt davor.</b> `
            + `<button type="button" class="chip" id="pbGrenze">Anfang auf ${grenze} setzen</button>` : '');
      if (zuFrueh) $('#pbGrenze').onclick = () => { $('#pbVon').value = grenze; zeitraumPruefen(); };
    }

    let timer;
    $('#pbSuche').oninput = e => {
      clearTimeout(timer);
      const q = e.target.value.trim();
      if (!q) { $('#pbTreffer').innerHTML = ''; return; }
      timer = setTimeout(async () => {
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          $('#pbTreffer').innerHTML = r.length
            ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
            : '<div class="sr muted">Nichts gefunden</div>';
          $$('#pbTreffer .sr[data-s]').forEach(el => el.onclick = () => {
            probeSymbol = el.dataset.s; probeName = el.dataset.n;
            $('#pbTreffer').innerHTML = ''; $('#pbSuche').value = '';
            probeKopf();
          });
        } catch (err) { $('#pbTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
      }, 280);
    };

    $('#pbStarten').onclick = async () => {
      if (!probeSymbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const b = $('#pbStarten');
      b.disabled = true; b.textContent = 'Rechnet …';
      $('#probeErgebnis').innerHTML = '<div class="muted">Der Agent geht den Zeitraum Takt für Takt durch …</div>';
      try {
        const r = await api.post('/api/agent/probelauf', {
          symbol: probeSymbol,
          saetze: $('#pbSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
          amount: parseNum($('#pbBetrag').value),
          start: parseNum($('#pbStart').value),
          maxSteps: +$('#pbStufen').value,
          verkaufAnteil: parseNum($('#pbVerkaufAnteil').value),
          von: $('#pbVon').value, bis: $('#pbBis').value, takt: taktWert('pbTakt'),
          art: $('#pbArt').value === 'q' ? 'q' : 'saetze',
          lernen: { ...lernLesen('pbLern'), aktiv: $('#pbArt').value === 'lernen' },
          q: pbQLesen(),
        });
        probeErgebnis(r);
      } catch (e) {
        $('#probeErgebnis').innerHTML = `<div class="neg">${esc(e.message)}</div>`;
      } finally { b.disabled = false; b.textContent = 'Probelauf starten'; }
    };
  }

  /* Wie sich der Lern-Agent geschlagen hat – mit der ehrlichen Gegenrechnung. */
  function lernErgebnis(l) {
    const besser = l.signalTreffer != null && l.grundrate != null ? l.signalTreffer - l.grundrate : null;
    const karte = (t, v, sub = '') => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${sub}</div></div>`;
    return `<h3 class="probe-h3">Lern-Agent</h3>
      <div class="probe-karten">
        ${karte('Verfahren', esc(l.verfahren), `Ziel +${p2(l.ziel)} % in ${l.horizont} Takten`)}
        ${karte('Zuversicht lag zwischen', l.zuversichtVon == null ? '–' : `${p2(l.zuversichtVon)} – ${p2(l.zuversichtBis)} %`,
          l.zuversichtSchnitt == null ? '' : `im Schnitt ${p2(l.zuversichtSchnitt)} % – setze deine Schwelle in diese Spanne`)}
        ${karte('Neu gelernt', `${nf(0).format(l.durchgaenge)}×`, `alle ${l.neuAlle} Takte, zuletzt ${nf(0).format(l.proben)} Proben`)}
        ${karte('Kaufsignale', nf(0).format(l.signale), l.signaleBewertbar ? `${nf(0).format(l.signaleBewertbar)} davon bewertbar` : 'keines bewertbar')}
        ${karte('Trefferquote der Signale', l.signalTreffer == null ? '–' : p2(l.signalTreffer) + ' %', 'Ziel danach wirklich erreicht')}
        ${karte('Grundrate', l.grundrate == null ? '–' : p2(l.grundrate) + ' %', 'dasselbe an irgendeinem Takt')}
        ${karte('Unterschied', besser == null ? '–' : `<span class="${cls(besser)}">${besser > 0 ? '+' : ''}${p2(besser)} Punkte</span>`,
          besser == null ? '' : besser > 2 ? 'das Modell hat etwas gefunden' : 'im Rauschen – kein echter Vorteil')}
      </div>
      ${l.gewichte?.length ? `<div class="table-wrap"><table class="tbl">
        <tr><th>Worauf das Modell schaut</th><th class="r">Gewicht</th></tr>
        ${l.gewichte.map(g => `<tr><td>${esc(g.name)}</td>
          <td class="r"><span class="${cls(g.gewicht)}">${nf(2, 3).format(g.gewicht)}</span></td></tr>`).join('')}
      </table></div>` : ''}
      <p class="muted hinweis">${esc(l.hinweis)} Treffgenauigkeit im eigenen Lernfenster: ${p2(l.genauigkeitLernen)} %
        bei einer Grundrate von ${p2(l.grundrateLernen)} % – beides nur im Rückblick auf die Lerndaten.</p>`;
  }

  /* Was der Q-Lerner gelernt und getan hat. */
  function qErgebnis(q) {
    const karte = (t, v, sub = '') => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${sub}</div></div>`;
    const summe = q.gehalten + q.gekauft + q.verkauft || 1;
    return `<h3 class="probe-h3">Q-Lerner</h3>
      <div class="probe-karten">
        ${karte('Gelernt', `${nf(0).format(q.durchgaenge)}×`, `Fenster ${q.lernfenster} Takte, ${q.episoden} Durchgänge, neu alle ${q.neuAlle} Takte`)}
        ${karte('Erkannte Lagen', `${nf(0).format(q.lagenGelernt)} von ${nf(0).format(q.lagenGesamt)}`, `${nf(0).format(q.schritte)} Lernschritte`)}
        ${karte('Seine Entscheidungen', `${Math.round(q.gehalten / summe * 100)} % halten`,
          `${nf(0).format(q.gekauft)}× kaufen, ${nf(0).format(q.verkauft)}× verkaufen`)}
        ${karte('Ohne Erfahrung', nf(0).format(q.ohneErfahrung), 'Lage unbekannt – dann hält er')}
        ${karte('Zuletzt erkannte Lage', esc(q.letzteAktion || '–'), esc(q.letzteLage || ''))}
        ${karte('Q-Werte dazu', q.letzteWerte ? q.letzteWerte.map(x => nf(2, 3).format(x)).join(' / ') : '–', 'halten / kaufen / verkaufen')}
      </div>
      <p class="muted hinweis">${esc(q.hinweis)}</p>`;
  }

  function probeErgebnis(r) {
    const w = r.currency;
    // Kurzfassung des Laufs – sie hängt an einer Vorlage, die von hier aus gespeichert wird.
    probeNotiz = `${pct(r.rendite)} statt ${pct(r.haltenRendite)} beim Halten · `
      + `${dt(r.von, false)} bis ${dt(r.bis, false)} · Takt ${r.takt}`;
    const karte = (t, v, sub = '') => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${sub}</div></div>`;
    const besser = r.rendite - r.haltenRendite;
    $('#probeErgebnis').innerHTML = `
      <div class="probe-kopf">
        <h3>${esc(r.name)} <span class="muted">${esc(r.symbol)}</span></h3>
        <div class="muted">${dt(r.von, false)} bis ${dt(r.bis, false)} · Takt ${esc(r.takt)} · ${nf(0).format(r.schritte)} Abfragen</div>
      </div>
      <div class="probe-karten">
        ${karte('Endwert', money(r.endwert, w), `Start ${money(r.start, w)}`)}
        ${karte('Mit deinen Sätzen', `<span class="${cls(r.rendite)}">${pct(r.rendite)}</span>`, signed(r.endwert - r.start))}
        ${karte('Nur halten', `<span class="${cls(r.haltenRendite)}">${pct(r.haltenRendite)}</span>`, `Kurs selbst ${pct(r.kursRendite)}`)}
        ${karte('Unterschied', `<span class="${cls(besser)}">${pct(besser)}</span>`, besser >= 0 ? 'die Sätze waren besser' : 'einfach halten war besser')}
        ${karte('Handel', `${r.kaeufe} Käufe / ${r.verkaeufe} Verkäufe`, `Gebühren ${money(r.gebuehren, w)}`)}
        ${karte('Abgeschlossene Runden', `${r.gewinnRunden} von ${r.runden} im Plus`,
          r.runden ? `beste ${signed(r.besteRunde)}, schlechteste ${signed(r.schlechtesteRunde)}` : 'keine Runde beendet')}
        ${karte('Größter Rückschlag', `<span class="neg">−${p2(r.rueckschlag)} %</span>`, 'vom höchsten Depotwert aus')}
        ${karte('Am Ende', r.bestand > 1e-9 ? `${qf(r.bestand)} Stück` : 'nichts im Bestand',
          r.bestand > 1e-9 ? `Wert ${money(r.bestandWert, w)} · Einstand ${px(r.einstand, w)}` : `Geld ${money(r.geld, w)}`)}
      </div>
      <p class="muted hinweis">${esc(r.hinweis)}${r.fx !== 1 ? ` Umgerechnet von ${esc(r.handelswaehrung)} mit dem heutigen Kurs (${nf(2, 4).format(r.fx)}).` : ''}
        ${r.uebersprungen ? ` ${r.uebersprungen} Mal wurde ein Satz übersprungen${r.letzterHinweis ? ': ' + esc(r.letzterHinweis) : ''}.` : ''}</p>
      <div class="chart" id="probeChart"></div>
      ${r.lernen ? lernErgebnis(r.lernen) : ''}
      ${r.q ? qErgebnis(r.q) : ''}
      <h3 class="probe-h3">Was welcher Satz bewirkt hat</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Satz</th><th>Seite</th><th class="r">Ausgelöst</th><th>So verstanden</th></tr>
        ${r.regeln.map(x => `<tr>
          <td>„${esc(x.satz)}“</td>
          <td class="${x.side === 'buy' ? 'pos' : ''}">${x.side === 'buy' ? 'Kauf' : 'Verkauf'}</td>
          <td class="r">${nf(0).format(x.treffer)}×</td>
          <td class="muted">${esc(x.klartext)}</td></tr>`).join('')}
      </table></div>
      <h3 class="probe-h3">Jeder einzelne Handel${r.handelGekuerzt ? ' <span class="muted">(die ersten 300)</span>' : ''}</h3>
      <div class="table-wrap probe-handel"><table class="tbl">
        <tr><th>Zeitpunkt</th><th>Was</th><th class="r">Kurs</th><th class="r">Stück</th><th class="r">Betrag</th><th class="r">Runde</th><th>Weil</th></tr>
        ${r.handel.length ? r.handel.map(h => `<tr>
          <td>${dt(h.ts, !!r.taktFein)}</td>
          <td class="${h.side === 'buy' ? 'pos' : ''}">${h.side === 'buy' ? 'Kauf' + (h.step ? ' (Stufe ' + h.step + ')' : '') : 'Verkauf'}</td>
          <td class="r">${px(h.price, w)}</td>
          <td class="r">${qf(h.qty)}</td>
          <td class="r">${money(h.amount, w)}<div class="sub">Gebühr ${money(h.fee, w)}</div></td>
          <td class="r">${h.round == null ? '–' : `<span class="${cls(h.round)}">${signed(h.round)}</span>`}</td>
          <td class="muted">${esc(h.reason)}</td></tr>`).join('')
          : '<tr class="empty-row"><td colspan="7">Kein einziger Satz hat in diesem Zeitraum gegriffen.</td></tr>'}
      </table></div>
      <p class="muted hinweis">Gefällt dir das Ergebnis, mach einen Agenten daraus oder heb die Einstellung
        als Vorlage auf – sonst steckt sie nur in diesen Feldern und ist beim nächsten Laden weg.</p>
      ${probeAktionen(true)}`;

    const el = $('#probeChart');
    if (el) lineChart(el, r.punkte.map(p => [p[0], p[1]]), {
      fmtY: (v, d) => nf(0, Math.min(2, d)).format(v),
      levels: [{ value: r.start, color: '#8b97a6', label: 'Start', dash: '4 4' }],
      empty: 'Keine Kurve',
    });
  }

  /* ───────── Einstieg aus app.js ───────── */
  /* Vorlagen für andere Reiter (training.js): dieselbe Zeile, dieselbe Liste, derselbe Server.
     „schwelle“ liest eine Schwelle aus fertigen Sätzen – damit auch dort niemand anfängt, Sätze
     mit einem eigenen Suchmuster zu zerlegen. */
  window.vorlagen = {
    moeglich: vorlagenMoeglich,
    zeile: vorlagenZeile,
    verdrahten: vorlagenVerdrahten,
    alle: vorlagenAlle,
    speichern: vorlageSpeichern,
    schwelle: (saetze, art) => {
      const z = (saetze || []).map(x => String(x).trim()).find(x => x && SATZBAU[art]?.ist(x));
      return z ? satzProzent(z) : 0;
    },
  };
  window.agentDialog = agentDialog;
  window.probelaufFuellen = probeFuellen;
  $('#newAgentBtn').onclick = () => agentDialog();

  window.agentAnzeigen = v => {
    if (!S?.initialized) return;
    if (v === 'agent') {
      probeSicherstellen(); vorschlaege(); tabelle(); tagebuch(); vorlagenAlle();
      if (probeGebaut) probeKopf();   // Beschriftung des Rückwegs nachziehen
    }
  };
  window.agentBadge = () => {
    const n = (S?.agents || []).reduce((x, a) => x + (a.pending?.length || 0), 0);
    $('#agentCount').textContent = n || '';
  };
})();
