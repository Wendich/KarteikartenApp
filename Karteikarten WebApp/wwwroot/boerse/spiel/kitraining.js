'use strict';
/* Börsenspiel – Reiter „Live KI Training“ (Services/Boerse/KiTraining.cs, deploy/boerse/kitraining): Auf der Grafikkarte lernt eine KI,
   wie stark Aktien in den nächsten 5 und 20 Tagen schwanken. Die Seite zeigt nur den Stand, gerechnet wird auf dem Server. */
(() => {
  const ziel = () => $('#v-kitraining');
  const z1 = x => nf(1, 1).format(x || 0), proz = x => `${x > 0 ? '+' : ''}${z1(x)} %`, klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const proz2 = x => `${x > 0 ? '+' : ''}${nf(2, 2).format(x || 0)} %`;
  const dauer = s => (s >= 3600 ? `${Math.floor(s / 3600)} Std ${Math.floor(s / 60) % 60} Min` : `${Math.floor(s / 60)} Min`);
  const tag = d => new Date(d * 864e5).toLocaleDateString('de-DE', { timeZone: 'UTC' });
  // Zwei KIs auf einer Seite: Aktien (5 und 20 Tage) und Krypto (1 Tag und 1 Woche, KiKrypto.cs). Auf der Grafikkarte lernt immer nur eine (st.art), beim Start muss man wählen.
  let art = localStorage.getItem('bh-ki-art') === 'krypto' ? 'krypto' : 'aktien';
  const krypto = () => art === 'krypto' && kann('kikrypto'), was = () => (krypto() ? 'Münzen' : 'Aktien'), kurz = () => (krypto() ? 'Nächster Tag' : 'Nächste 5 Tage'), lang = () => (krypto() ? 'Nächste Woche' : 'Nächste 20 Tage');
  const umschalter = () => (kann('kikrypto') ? `<div class="seg" role="group" aria-label="Welche KI">${[['aktien', 'Aktien'], ['krypto', 'Krypto']].map(([i, n]) => `<button type="button" data-ki-art="${i}" class="${(krypto() ? 'krypto' : 'aktien') === i ? 'on' : ''}" aria-pressed="${(krypto() ? 'krypto' : 'aktien') === i}">${n}</button>`).join('')}</div>` : '');
  let st = null, pro = null, proTs = -1, offen = false, holt = false, uhr = null, suche = '', ordnung = 'ruhig', wartet = false;

  const meine = () => (krypto() ? 'krypto' : 'aktien'), dran = () => st.art === meine(), NAME = { aktien: 'Aktien', krypto: 'Krypto' };
  const zustand = () => {
    if (!dran() && (st.aktiv || st.karte)) return [`Gerade ist die ${st.art === 'krypto' ? 'Krypto' : 'Aktien'}-KI dran`, 'Auf die Grafikkarte passt nur eine. Alles Gelernte dieser hier ist gespeichert.'];
    if (st.musik) return ['Kurze Unterbrechung', 'Die Karte erzeugt gerade Musik. Danach lernt die KI von selbst weiter.'];
    if (st.zuHolen && !st.kurse) return ['Kurse werden geholt', `${nf(0).format(st.geholt)} von ${nf(0).format(st.zuHolen)} Aktien. Das ist nur beim ersten Mal nötig, so lange bleibt das Sprachmodell da.`];
    if (st.karte === 'rueckgabe') return ['Das Sprachmodell kommt zurück', 'Es braucht etwa eine halbe Minute zum Laden.'];
    if (!st.aktiv) return st.karte ? ['Wird gesichert', 'Gleich ist die Karte wieder frei.'] : [st.anzeige ? 'Pause' : 'Noch nicht gestartet', st.anzeige ? 'Alles Gelernte ist gespeichert. Beim Fortsetzen geht es genau hier weiter.' : ''];
    if (st.karte === 'wartet') return ['Wartet auf das Sprachmodell', 'Es beantwortet noch eine Frage, danach geht es los.'];
    if (st.karte === 'training' && st.anzeige && st.jetzt - st.anzeige.ts < 60) return [st.anzeige.phase, ''];
    return ['Wird vorbereitet', 'Das Sprachmodell wird entladen und die Kurse werden aufbereitet. Das dauert etwa eine Minute.'];
  };

  /// Ohne Antwort auf „Was soll trainiert werden?“ startet nichts. Läuft schon eine, wechselt der zweite Knopf zur anderen.
  function knoepfe() {
    if (!st.darf) return '<div class="btns"><span class="muted">Starten und pausieren kann es nur der Betreiber.</span></div>';
    const andere = st.art === 'krypto' ? 'aktien' : 'krypto';
    if (st.aktiv) return `<div class="btns"><button type="button" class="btn primary" id="kiPause">Pausieren</button>${kann('kikrypto') ? `<button type="button" class="btn" data-ki-start="${andere}">Zu ${NAME[andere]} wechseln</button>` : ''}</div>`;
    return `<p style="margin:14px 0 6px"><b>Was soll trainiert werden?</b></p><div class="btns">${(kann('kikrypto') ? ['aktien', 'krypto'] : ['aktien']).map(a => `<button type="button" class="btn primary" data-ki-start="${a}"${st.karte ? ' disabled' : ''}>${NAME[a]} trainieren</button>`).join('')}</div>`;
  }
  const kartenHinweis = '<small class="hint">Auf der Karte ist entweder das Sprachmodell oder dieses Training. Solange es läuft, gehen Assistent, Chat und KI-Karteikarten nicht.</small>';

  function kopfKrypto() {
    const a = st.anzeige, [was, text] = zustand();
    return `<div class="panel"><div class="panel-head"><h2>Live KI Training: Krypto</h2>${umschalter()}</div>
      <p class="muted" style="margin-top:0">Sie hat aus Vier-Stunden-Kursen von ${nf(0).format(a?.aktien || 0)} Kryptowährungen seit 2017 gelernt, wie stark ein Kurs am nächsten Tag und in der nächsten Woche schwankt.
        <b>Ob er steigt oder fällt, sagt sie nicht.</b></p>
      <div class="ki-stand" role="status"><b>${esc(was)}</b>${text ? `<span class="muted">${esc(text)}</span>` : ''}<span class="muted">${st.geschaetzt ? `Zuletzt neu geschätzt: ${new Date(st.geschaetzt * 1000).toLocaleString('de-DE', { dateStyle: 'medium', timeStyle: 'short' })}. Das passiert jede Nacht von selbst.` : 'Die ersten Schätzungen werden gerade gerechnet.'}</span></div>
      <small class="hint">Bei jeder Kryptowährung nimmt das Spiel automatisch diese KI: in „Auf Zeitspanne prüfen“, im Massentest und im Reiter „KI-Handel“.</small>
      ${st.fehler ? `<p class="neg" style="font-weight:600">${esc(st.fehler)}</p>` : ''}${knoepfe()}${kartenHinweis}</div>${dran() ? karten(a, st.aktiv && was === 'Lernt') : ''}`;
  }

  function kopf() {
    if (krypto()) return kopfKrypto();
    const a = st.anzeige, [was, text] = zustand(), lernt = st.aktiv && was === 'Lernt';
    return `<div class="panel"><div class="panel-head"><h2>Live KI Training</h2>${umschalter() || '<span class="muted">Radeon VII</span>'}</div>
      <p class="muted" style="margin-top:0">Eine KI lernt aus den Kursen von rund 1.200 Aktien seit 2005, wie stark ein Kurs in den nächsten 5 und 20 Tagen schwankt.
        Dazu kennt sie das Handelsvolumen, den Angstindex VIX und Kurssprünge zur Zeit früherer Quartalszahlen.
        <b>Ob er steigt oder fällt, sagt sie nicht.</b></p>
      ${st.fehler ? `<p class="neg" style="font-weight:600">${esc(st.fehler)}</p>` : ''}
      <div class="ki-stand" role="status"><b>${esc(was)}</b>${text ? `<span class="muted">${esc(text)}</span>` : ''}</div>
      ${knoepfe()}${kartenHinweis}</div>${karten(a, lernt)}`;
  }

  /// So viele Herausforderer hintereinander haben den Meister nicht verbessert
  const vergeblich = a => { const v = a?.verlauf || [], i = v.findLastIndex(x => x.sieg); return v.length - 1 - i; };
  function karten(a, lernt) {
    const leer = a?.meister ? vergeblich(a) : 0;
    return `${leer >= 30 ? `<div class="panel"><p style="margin:0"><b>Weiterlernen lohnt sich gerade kaum:</b> Die letzten ${nf(0).format(leer)} Herausforderer haben den Meister nicht verbessert. Du kannst pausieren, alles bleibt gespeichert. Sinnvoll ist es wieder, wenn viele neue Kurse da sind, etwa einmal im Monat.</p></div>` : ''}${a ? `<div class="cards ma-karten">
        <div class="card"><div class="l">Gelernt</div><div class="v">${dauer(a.sekunden)}</div><div class="s muted">${nf(0).format(a.beispiele / 1e6)} Mio. Beispiele</div></div>
        <div class="card"><div class="l">Tempo</div><div class="v">${lernt ? nf(0).format(a.tempo) : '–'}</div><div class="s muted">Beispiele je Sekunde</div></div>
        <div class="card"><div class="l">${was()}</div><div class="v">${nf(0).format(a.aktien)}</div><div class="s muted">davon ${nf(0).format(a.fremde)} nur zum Prüfen</div></div>
        <div class="card"><div class="l">Herausforderer</div><div class="v">Nr. ${nf(0).format(a.nr)}</div><div class="s muted">${a.meister ? `Meister in Fassung ${nf(0).format(a.meister.nr)}` : 'der erste, noch kein Meister'}</div></div></div>` : ''}`;
  }

  function herausforderer() {
    const a = st.anzeige, l = a?.lauf;
    if (!l || krypto() && !(dran() && st.aktiv)) return '';
    const k = l.kurve, m = a.meister?.pruef.note, best = l.beste?.note;
    let bild = '';
    if (k.length > 1) {
      const w = k.map(x => x[1]).concat(m ?? []), min = Math.min(0, ...w), max = Math.max(.1, ...w), B = 600, H = 120;
      const x = i => (i / (k.length - 1)) * B, y = v => H - 4 - (v - min) / (max - min) * (H - 8);
      bild = `<svg class="ki-kurve" viewBox="0 0 ${B} ${H}" preserveAspectRatio="none" role="img" aria-label="Verbesserung im Lauf des Lernens, zuletzt ${z1(k.at(-1)[1])} Prozent">
        <line x1="0" x2="${B}" y1="${y(0)}" y2="${y(0)}" class="null"/>${m === undefined ? '' : `<line x1="0" x2="${B}" y1="${y(m)}" y2="${y(m)}" class="meister"/>`}
        <polyline points="${k.map((p, i) => `${x(i).toFixed(1)},${y(p[1]).toFixed(1)}`).join(' ')}"/></svg>
        <small class="hint">Blau: der Herausforderer.${m === undefined ? '' : ' Grün gestrichelt: der Meister.'} Untere Linie: die einfache Rechnung. Jeder Herausforderer fängt unten an, deshalb steigt die Kurve fast immer. Besser wird die KI nur, wenn dadurch der Meister besser wird.</small>`;
    }
    return `<div class="panel"><div class="panel-head"><h2>Herausforderer Nr. ${nf(0).format(a.nr)}</h2><span class="muted">${nf(1, 1).format(a.gewichte / 1e6)} Mio. Gewichte · Schritt ${nf(0).format(l.schritt)}${l.von ? ` · lernt von Nr. ${nf(0).format(l.von)} aus weiter` : ''}</span></div>
      <p style="margin-top:0">${best === undefined ? 'Die erste Messung kommt gleich.' : `Bisher <b class="${klasse(best)}">${proz2(best)}</b> weniger Fehler als die einfache Rechnung.${m === undefined ? '' : ` Der Meister hat ${proz2(m)}.`}`}
        ${best === undefined ? '' : `<span class="muted">Seit ${l.ohne} von ${a.geduld} Messungen nicht besser geworden. Bei ${a.geduld} ist er fertig. Dann kommt er in den Meister, falls der dadurch besser wird.</span>`}</p>${bild}</div>`;
  }

  function meister() {
    const a = st.anzeige, m = a?.meister;
    if (!m) return '';
    const t = m.test, f = m.fremd, h = m.handel, zeile = (n, i, b) => `<tr><td>${n}</td><td class="r ${klasse(t[i][b])}">${proz(t[i][b])}</td><td class="r ${klasse(f[i][b])}">${proz(f[i][b])}</td></tr>`;
    const mehr = h.ki.ertrag - h.ki.halten_gleich, taugt = [t, f].every(x => x.regel.concat(x.har).every(y => y > 0));
    const gut = mehr > 0 && h.besser > 50 && h.ki.ertrag - h.ki.halten_gleich > h.regel.ertrag - h.regel.halten_gleich;
    return `<div class="panel"><div class="panel-head"><h2>Der Meister, Fassung ${nf(0).format(m.nr)}</h2><span class="muted">${m.mitglieder.length === 1 ? 'ein Netz' : `Durchschnitt aus ${m.mitglieder.length} Netzen`} · geprüft an Kursen seit 2024</span></div>
      <p class="muted" style="margin-top:0">Er wird nur ersetzt, wenn die neue Fassung in den Prüfjahren 2022 und 2023 besser schätzt. So wird er mit der Zeit feiner, die Schritte werden aber immer kleiner.</p>
      <p style="margin-top:0"><b>${taugt ? 'Er schätzt die Schwankung besser als beide einfachen Rechnungen.' : 'Er ist noch nicht überall besser als die einfachen Rechnungen.'}</b>
        Der wahre Kurs lag nach ${krypto() ? 'einer Woche' : '20 Tagen'} in ${z1(t.im90[1])} % der Fälle im breiten Band. Richtig wären 90 %.</p>
      <div class="table-wrap"><table class="tbl"><tr><th>So viel weniger Fehler</th><th class="r">Bekannte ${was()}</th><th class="r">Nie gesehene ${was()}</th></tr>
        ${zeile(kurz() + ', gegen „schwankt weiter wie zuletzt“', 'regel', 0)}${zeile(lang() + ', gegen „schwankt weiter wie zuletzt“', 'regel', 1)}
        ${zeile(kurz() + ', gegen die gute Statistikformel', 'har', 0)}${zeile(lang() + ', gegen die gute Statistikformel', 'har', 1)}</table></div>
      <h3 class="probe-h3">Bringt das Geld?</h3>
      <p>${gut ? 'Ja, in diesem Test ein wenig.' : 'In diesem Test nicht.'} Wer bei hoher Schätzung weniger Geld im Markt hat, kam auf
        <b class="${klasse(h.ki.ertrag)}">${proz(h.ki.ertrag)}</b> bei ${z1(h.ki.einbruch)} % größtem Einbruch. Einfaches Halten mit etwas weniger Geld und demselben Einbruch: ${proz(h.ki.halten_gleich)}.
        Bei ${nf(0).format(h.besser)} % der ${was()} war die KI besser.</p>
      <div class="table-wrap"><table class="tbl"><tr><th>Seit 2024, Schnitt aus ${nf(0).format(h.zahl)} ${was()}</th><th class="r">Ertrag</th><th class="r">Größter Einbruch</th></tr>
        ${[['ki', 'Geld im Markt nach KI'], ['regel', 'Geld im Markt nach letzter Schwankung'], ['h10', 'Nur halten'], ['h5', 'Halb halten']].map(([i, n]) =>
          `<tr><td>${n}</td><td class="r ${klasse(h[i].ertrag)}">${proz(h[i].ertrag)}</td><td class="r">${z1(h[i].einbruch)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Die Zeit seit 2024 entscheidet nie mit, wer Meister wird. Agenten und Fonds nutzen die Schätzung nicht.</small></div>`;
  }

  function verlauf() {
    const v = st.anzeige?.verlauf;
    if (!v?.length) return '';
    return `<details class="lernbox klapp" data-ki-klapp="verlauf"><summary>Bisherige Herausforderer (${nf(0).format(v.length)})</summary><div class="table-wrap"><table class="tbl">
      <tr><th>Nr.</th><th>Aufbau</th><th class="r">Schritte</th><th class="r">Allein</th><th class="r">Meister danach</th><th></th></tr>${[...v].reverse().map(x => `<tr><td>${x.nr}</td>
        <td class="muted">${x.aufbau.lagen} Lagen, ${x.aufbau.breite} breit, Stücke zu ${x.aufbau.stueck} ${krypto() ? 'Kerzen' : 'Tagen'}${x.von ? `, weiter von Nr. ${x.von}` : ''}</td><td class="r">${nf(0).format(x.schritte)}</td>
        <td class="r ${klasse(x.note)}">${proz(x.note)}</td><td class="r">${proz2(x.meister)}</td><td>${x.sieg ? '<b class="pos">verbessert den Meister</b>' : ''}</td></tr>`).join('')}</table></div></details>`;
  }

  const lage = x => (x < .85 ? ['ruhiger als üblich', 'pos'] : x > 1.18 ? ['unruhiger als üblich', 'neg'] : ['wie üblich', 'muted']);
  function liste() {
    if (!pro?.liste?.length) return '';
    const s = suche.trim().toLowerCase(), alle = pro.liste.filter(x => !s || x.s.toLowerCase().includes(s) || x.n.toLowerCase().includes(s))
      .sort(ordnung === 'name' ? (a, b) => a.n.localeCompare(b.n, 'de') : ordnung === 'ruhig' ? (a, b) => a.lage - b.lage : (a, b) => b.lage - a.lage);
    return `<div class="table-wrap"><table class="tbl"><tr><th>${krypto() ? 'Münze' : 'Aktie'}</th><th>${lang()}</th><th class="r">Schwankung im Jahr</th><th class="r">Wahrscheinlich</th><th class="r">Fast sicher</th></tr>
      ${alle.slice(0, 40).map(x => { const [t, k] = lage(x.lage); return `<tr><td>${kursLink(krypto() ? x.s + '-EUR' : x.s, x.n)}</td><td class="${k}">${t}</td><td class="r">${z1(x.w20)} %<br><small class="muted">üblich ${z1(x.ueblich)} %</small></td>
        <td class="r">${proz(x.b20[1])} bis ${proz(x.b20[3])}</td><td class="r">${proz(x.b20[0])} bis ${proz(x.b20[4])}</td></tr>`; }).join('') || '<tr><td colspan="5" class="muted">Nichts gefunden.</td></tr>'}</table></div>
      <small class="hint">${alle.length > 40 ? `Die ersten 40 von ${nf(0).format(alle.length)}. ` : ''}„Wahrscheinlich“ trifft etwa jedes zweite Mal zu, „fast sicher“ neun von zehn Mal. Gerechnet mit Kursen bis ${tag(Math.max(...pro.liste.map(x => x.d)))}.</small>`;
  }

  function geruest() {
    ziel().innerHTML = `<div id="kiOben"></div><div class="panel" id="kiSchaetzung" hidden><div class="panel-head"><h2>Schätzungen</h2></div>
      <div class="row2"><label class="field"><span>Suchen</span><input id="kiSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel"></label>
        <label class="field"><span>Reihenfolge</span><select id="kiOrdnung"><option value="ruhig">Ruhigste zuerst</option><option value="unruhig">Unruhigste zuerst</option><option value="name">Nach Name</option></select></label></div>
      <div id="kiListe"></div></div><div id="kiMarathon"></div><div id="kiUnten"></div>`;
    if (kann('kihandel')) {
      $('#kiMarathon').innerHTML = '<div class="panel"><div class="panel-head"><h2>Was bringt das beim Handeln?</h2></div><p class="muted" style="margin-top:0">Im Reiter „KI-Handel“ handelt sie mit Spielgeld auf alten Kursen, auch über die letzten zwei Monate.</p><div class="btns links"><button type="button" class="btn ghost small" id="kiZumHandel">KI-Handel öffnen</button></div></div>';
      $('#kiZumHandel').onclick = () => setView('kihandel');
    }
    $('#kiSuche').oninput = e => { suche = e.target.value; $('#kiListe').innerHTML = liste(); };
    $('#kiOrdnung').onchange = e => { ordnung = e.target.value; $('#kiListe').innerHTML = liste(); };
  }

  function zeichnen() {
    if (!$('#kiOben')) geruest();
    if (!st) { $('#kiOben').innerHTML = '<div class="panel muted">Wird geladen …</div>'; return; }
    const fokus = document.activeElement?.id, auf = !!$('[data-ki-klapp=verlauf]')?.open;
    $('#kiOben').innerHTML = kopf() + herausforderer() + meister();
    $('#kiUnten').innerHTML = verlauf();
    if (auf && $('[data-ki-klapp=verlauf]')) $('[data-ki-klapp=verlauf]').open = true;
    $$('#kiOben [data-ki-art]').forEach(b => b.onclick = () => {
      if (b.dataset.kiArt === art) return;
      art = b.dataset.kiArt; localStorage.setItem('bh-ki-art', art);
      st = pro = null; proTs = -1; $('#kiSchaetzung').hidden = true;
      zeichnen(); $('#kiUnten').innerHTML = ''; holen();
    });
    for (const b of $$('#kiOben [data-ki-start], #kiPause')) {
      const neu = b.dataset.kiStart;
      if (wartet) b.disabled = true;
      b.onclick = async () => {
        wartet = true; b.disabled = true;
        try {
          st = await api.post(neu ? '/api/ki/starten' : '/api/ki/pausieren', neu ? { art: neu } : {});
          if (st.art !== meine()) { if (neu) { art = neu; localStorage.setItem('bh-ki-art', art); proTs = -1; $('#kiSchaetzung').hidden = true; } else st = null; }
        } catch (e) { toast('Live KI Training', e.message, 'err'); }
        wartet = false; zeichnen(); holen();
      };
      if (fokus && fokus === b.id) b.focus();
    }
  }

  async function holen() {
    if (holt) return;
    holt = true;
    const fuer = art, frage = krypto() ? '?art=krypto' : '';
    try {
      const neu = await api.get('/api/ki/stand' + frage);
      if (fuer !== art) return;   // inzwischen umgeschaltet, der finally-Teil holt neu
      st = neu;
      const m = st.anzeige?.meister, ts = m ? `${m.ts}|${m.kurse}` : 0;
      if (m && ts !== proTs) { const p = await api.get('/api/ki/prognosen' + frage); if (fuer !== art) return; pro = p; proTs = ts; $('#kiSchaetzung').hidden = !pro?.liste?.length; $('#kiListe').innerHTML = liste(); }
      if (offen && !wartet) zeichnen();
    } catch { /* Neustart oder Aussetzer: beim nächsten Mal wieder */ }
    finally { holt = false; if (fuer !== art) holen(); }
  }

  window.kiAnzeigen = v => {
    const reiter = $('#tabs [data-view=kitraining]');
    if (!reiter || !kann('kitraining') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'kitraining';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 2500); }
  };
})();
