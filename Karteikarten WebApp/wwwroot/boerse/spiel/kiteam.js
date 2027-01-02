'use strict';
/* Börsenspiel – Reiter „KI-Team“ (deploy/boerse/kitraining/team.py, gestartet von Services/Boerse/KiTraining.cs): 24 Netze führen ein gemeinsames Depot mit Spielgeld.
   Alle Zahlen kommen fertig vom Server, hier wird nur gezeigt. Tage sind Kalendertage seit 1970. */
(() => {
  let d = null, offen = false, uhr = 0, holt = false, fehler = '', suche = '', alleZeigen = false;
  const ziel = () => $('#v-kiteam');
  const rund = x => Math.round((x || 0) * 10) / 10 || 0, z1 = x => nf(1, 1).format(rund(x)), proz = x => `${rund(x) > 0 ? '+' : ''}${z1(x)} %`, punkte = x => `${rund(x) > 0 ? '+' : ''}${z1(x)}`, farbe = x => cls(rund(x));
  const geld = x => money(x, 'EUR'), plus = x => `${x > 0 ? '+' : ''}${geld(x)}`, tag = x => new Date(x * 864e5).toLocaleDateString('de-DE', { timeZone: 'UTC' });
  const REGION = { US: 'USA', EU: 'Europa' };
  const wuchs = (e, n) => (e.kurve.length ? (e.kurve.at(-1)[n] / e.start - 1) * 100 : 0);

  /* Zwei Linien auf einer Achse, beide in Euro */
  function bild(e) {
    const k = e.kurve, W = 900, H = 240, L = 62, U = 22, alle = k.flatMap(p => [p[1], p[2]]), lo = Math.min(...alle), hi = Math.max(...alle), sp = hi - lo || 1;
    const x = i => L + i * (W - L - 8) / Math.max(1, k.length - 1), y = v => 8 + (hi - v) * (H - U - 16) / sp;
    const linie = (n, f, strich) => `<polyline fill="none" stroke="${f}" stroke-width="2" ${strich ? 'stroke-dasharray="6 4"' : ''} points="${k.map((p, i) => `${x(i).toFixed(1)},${y(p[n]).toFixed(1)}`).join(' ')}"/>`;
    const achse = v => `<line x1="${L}" x2="${W - 8}" y1="${y(v)}" y2="${y(v)}" stroke="currentColor" opacity=".25"/><text x="${L - 6}" y="${y(v) + 4}" text-anchor="end" font-size="11" fill="currentColor">${nf(0).format(v)}</text>`;
    const marken = [lo, hi, ...((e.start - lo) / sp > .12 && (hi - e.start) / sp > .12 ? [e.start] : [])];
    return `<svg viewBox="0 0 ${W} ${H}" style="width:100%;display:block" role="img" aria-label="Verlauf: KI-Team ${geld(e.wert)}, nur halten ${geld(e.halten)}">${marken.map(achse).join('')}${linie(2, 'currentColor', true)}${linie(1, 'var(--green)')}
      <text x="${L}" y="${H - 4}" font-size="11" fill="currentColor">${tag(k[0][0])}</text><text x="${W - 8}" y="${H - 4}" text-anchor="end" font-size="11" fill="currentColor">${tag(k.at(-1)[0])}</text></svg>
      <small class="hint"><b style="color:var(--green)">━</b> KI-Team · <b>╍</b> nur halten: am ersten Tag in jede Aktie gleich viel, danach nichts tun</small>`;
  }

  const karte = (l, v, s, f = '') => `<div class="card"><div class="l">${l}</div><div class="v ${f}">${v}</div><div class="s muted">${s}</div></div>`;
  const karten = e => `<div class="cards ma-karten">${karte('KI-Team', geld(e.wert), proz(wuchs(e, 1)), farbe(wuchs(e, 1)))}${karte('Nur halten', geld(e.halten), proz(wuchs(e, 2)), farbe(wuchs(e, 2)))}
    ${karte('Unterschied', plus(e.wert - e.halten), `${punkte(wuchs(e, 1) - wuchs(e, 2))} Punkte`, farbe((e.wert - e.halten) / e.start * 100))}${karte('Bezahlte Gebühren', geld(e.kosten), `${nf(0).format(e.handel)} Käufe und Verkäufe`)}</div>`;

  function naechste(a) {
    return a.regionen.map(r => r.offen ? `<b>${REGION[r.region]}:</b> Entschieden nach dem Kurs vom ${tag(r.beschluss)}. Gehandelt wird zum nächsten Schlusskurs.`
      : `<b>${REGION[r.region]}:</b> Entschieden nach dem Kurs vom ${tag(r.beschluss)}. ${r.noch <= 1 ? 'Nach dem nächsten Börsentag entscheidet das Team neu.' : `In ${r.noch} Börsentagen entscheidet das Team neu.`}`).join('<br>');
  }

  function depot(a) {
    const laeuft = a.kurve.length > 1, tage = Math.max(a.kurve.length - 1, 0), vor = a.wert - a.halten, alt = Date.now() / 1000 - a.ts > 5 * 86400;
    return `<div class="panel"><div class="panel-head"><h2>Das Depot</h2><span class="muted">${laeuft ? `seit ${tag(a.kurve[0][0])}, ${geld(a.start)} Spielgeld` : `${geld(a.start)} Spielgeld`}</span></div>
      ${alt ? `<p class="warn">Die letzte Rechnung ist vom ${new Date(a.ts * 1000).toLocaleDateString('de-DE')}. Seitdem kamen keine neuen Kurse.</p>` : ''}
      ${laeuft ? `<p class="pg-text"><b class="${farbe(vor / a.start * 100)}">${Math.abs(vor) < a.start * .0005 ? 'Gerade gleichauf mit dem Halten.' : vor > 0 ? 'Das Team liegt vor dem Halten.' : 'Das Team liegt hinter dem Halten.'}</b>
          ${tage < 120 ? `Erst ${nf(0).format(tage)} ${tage === 1 ? 'Börsentag' : 'Börsentage'}: Das ist noch Zufall. Ein erstes Urteil lohnt sich nach etwa einem halben Jahr.` : `${nf(0).format(tage)} Börsentage seit dem Start.`}</p>${karten(a)}${bild(a)}`
        : '<p class="pg-text"><b>Das Team hat sich entschieden und kauft zum nächsten Börsenschluss.</b> Ab dann steht hier jeden Abend, ob es besser ist als Halten.</p>'}
      <p class="pg-text" style="margin-bottom:0">${naechste(a)}</p></div>`;
  }

  const meinung = w => (w >= 3 ? ['viel mehr als üblich', 'pos'] : w >= 1.25 ? ['mehr als üblich', 'pos'] : w > .75 ? ['wie üblich', 'muted'] : w > 0 ? ['weniger als üblich', 'neg'] : ['nicht mehr dabei', 'neg']);
  function liste() {
    const a = d.anzeige, s = suche.trim().toLowerCase(), l = a.aktien.filter(x => !s || x.s.toLowerCase().includes(s) || x.n.toLowerCase().includes(s)), gekauft = a.handel > 0;
    return `<div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th>Das Team will</th>${gekauft ? '<th class="r">Im Depot</th><th class="r">Anteil</th><th class="r">Seit Kauf</th>' : ''}</tr>
      ${(alleZeigen ? l : l.slice(0, 20)).map(x => { const [t, f] = meinung(x.w); return `<tr><td>${kursLink(x.s, x.n)}</td><td><b class="${f}">${t}</b><br><small class="muted">das ${nf(1, 1).format(x.w)}-Fache</small></td>
        ${gekauft ? `<td class="r">${geld(x.g)}</td><td class="r">${nf(2, 2).format(x.a)} %</td><td class="r ${x.p == null ? '' : farbe(x.p)}">${x.p == null ? '–' : proz(x.p)}</td>` : ''}</tr>`; }).join('') || `<tr><td colspan="5" class="muted">Nichts gefunden.</td></tr>`}</table></div>
      ${!alleZeigen && l.length > 20 ? `<button type="button" class="btn ghost small" id="kteAlle" style="margin-top:8px">Alle ${nf(0).format(l.length)} zeigen</button>` : ''}`;
  }
  function listeZeichnen() {
    $('#kteListe').innerHTML = liste();
    if ($('#kteAlle')) $('#kteAlle').onclick = () => { alleZeigen = true; listeZeichnen(); };
  }

  const aktien = a => `<div class="panel"><div class="panel-head"><h2>${a.handel ? 'Was im Depot liegt' : 'Was das Team kaufen will'}</h2><span class="muted">${nf(0).format(a.aktien.length)} Aktien</span></div>
      <p class="muted" style="margin-top:0">Das 1-Fache heißt: so viel Geld, als bekäme jede Aktie gleich viel. Das Team gibt jeder bekannten Aktie etwas, den Lieblingen viel mehr.</p>
      <label class="field"><span>Aktie suchen</span><input id="kteSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel" value="${esc(suche)}"></label><div id="kteListe"></div></div>`;

  const seite = (titel, l, f) => `<div><h3 class="probe-h3">${titel}</h3>${l.length ? `<table class="tbl">${l.map(x => `<tr><td>${kursLink(x.s, x.n)}</td><td class="r ${f}">${geld(x.g)}</td></tr>`).join('')}</table>` : '<p class="muted">nichts</p>'}</div>`;
  const wechsel = a => (a.wechsel.length ? `<div class="panel"><div class="panel-head"><h2>Zuletzt umgeschichtet</h2><span class="muted">die größten Beträge</span></div>${a.wechsel.map(w => `<p style="margin:10px 0 0"><b>${REGION[w.region]}</b> am ${tag(w.tag)}, zusammen ${geld(w.summe)}</p>
      <div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:0 18px">${seite('Gekauft', w.kauf, 'pos')}${seite('Verkauft', w.verkauf, 'neg')}</div>`).join('')}</div>` : '');

  const gruppen = e => `<div class="table-wrap"><table class="tbl"><tr><th>So lief die Aktie</th><th class="r">Aktien</th><th class="r">KI-Team</th><th class="r">Nur halten</th></tr>${e.gruppen.map(g => `<tr><td>${esc(g.name)}</td><td class="r">${nf(0).format(g.zahl)}</td><td class="r ${cls(g.ki)}">${plus(g.ki)}</td><td class="r ${cls(g.halten)}">${plus(g.halten)}</td></tr>`).join('')}</table></div>`;

  function rueckblick(e) {
    const l = e.abschnitte.map(x => x[2] - x[3]), n = l.length, m = l.reduce((a, b) => a + b, 0) / n, u = 2 * Math.sqrt(l.reduce((a, b) => a + (b - m) ** 2, 0) / (n - 1) / n), vorn = l.filter(x => x > 0).length;
    return `<div class="panel"><div class="panel-head"><h2>Rückblick ab 2024</h2><span class="muted">dasselbe Depot, damals begonnen</span></div>
      <p class="pg-text">So wäre es gelaufen. Gehandelt haben hier Netze, die nur Kurse bis Ende 2023 kannten. <b>${m > u ? 'Das Team lag vorn, und zwar etwas mehr, als Zufall allein erklärt.' : m < -u ? 'Das Team lag deutlich hinter dem Halten.' : m > 0 ? 'Das Team lag vorn, der Vorsprung kann aber noch Zufall sein.' : 'Das Team lag nicht vor dem Halten.'}</b>
        Im Schnitt ${punkte(m)} Punkte je zwei Monate, Zufall bis ± ${z1(u)}. Besser war es in ${vorn} von ${n} Abschnitten.</p>
      <p class="pg-text"><b>Vorsicht bei der großen Zahl:</b> Die Börse stieg in dieser Zeit stark, und das Team wagt mehr. Rechnet man das höhere Risiko heraus, ist für diese Jahre kein Vorsprung bewiesen. Auch mehrere Monate hinter dem Halten sind normal.</p>
      ${karten(e)}${bild(e)}
      <p class="pg-text">Größter Rückschlag vom Höchststand: KI-Team <b>${z1(e.tief)} %</b>, nur halten <b>${z1(e.tief_halten)} %</b>. ${e.tief > e.tief_halten + .5 ? 'Das Team wagt mehr und fällt deshalb auch tiefer.' : ''}</p>
      <h3 class="probe-h3">Gewinn bei fallenden und steigenden Aktien</h3>${gruppen(e)}
      <small class="hint">Bei gefallenen Aktien ist ein kleinerer Verlust als beim Halten schon ein gutes Ergebnis.</small>
      <details class="lernbox klapp"><summary>Alle Zwei-Monats-Abschnitte (${n})</summary><div class="table-wrap"><table class="tbl"><tr><th>Zeit</th><th class="r">KI-Team</th><th class="r">Nur halten</th><th class="r">Unterschied</th></tr>
        ${[...e.abschnitte].reverse().map(x => `<tr><td>${tag(x[0])} bis ${tag(x[1])}</td><td class="r ${farbe(x[2])}">${proz(x[2])}</td><td class="r ${farbe(x[3])}">${proz(x[3])}</td><td class="r ${farbe(x[2] - x[3])}">${punkte(x[2] - x[3])}</td></tr>`).join('')}</table></div></details></div>`;
  }

  // Feste Messwerte vom 02.01.2027 (pleiten.py, beide Sicherungen, 0,25 % Kosten). Ändern sich nur mit einem neuen Team.
  const pruefung = `<div class="panel"><div class="panel-head"><h2>Wie gut ist das Team geprüft?</h2><span class="muted">Stand 02.01.2027</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Vorsprung gegen Halten, je zwei Monate</th><th class="r">Punkte</th><th class="r">Zufall bis</th></tr>
        <tr><td>2000 bis 2023, zwölf Zeiträume</td><td class="r pos"><b>+1,0</b></td><td class="r">± 0,3</td></tr><tr><td>Davon ohne das höhere Risiko</td><td class="r pos"><b>+0,8</b></td><td class="r">± 0,3</td></tr>
        <tr><td>Gegenprobe mit gemischten Kursen (128-Tage-Netze)</td><td class="r">+0,1</td><td class="r">± 0,1</td></tr></table></div>
      <ul class="ca-liste"><li style="margin-bottom:10px"><b>Das heißt:</b> In der Vergangenheit war der Vorsprung größer als Zufall. Bei gemischten Kursen, in denen es nichts zu lernen gibt, blieb fast nichts übrig.</li>
        <li style="margin-bottom:10px"><b>Rechne in Zukunft mit weniger.</b> Dieses Team ist das beste aus vielen Versuchen, und in den alten Kursen fehlen Firmen, die pleitegingen.</li>
        <li><b>Vor einem Crash schützt es nicht.</b> Es ist immer voll angelegt und fiel in schlechten Zeiten mindestens so tief wie das Halten, von 2000 bis 2023 um 42 statt 41 %.</li></ul></div>`;

  const kopf = `<div class="panel"><div class="panel-head"><h2>KI-Team</h2><span class="muted">24 Netze, Spielgeld</span></div>
      <p class="pg-text">Diese KI hat selbst gelernt zu handeln. 24 Netze entscheiden gemeinsam, in welche von rund 1.200 Aktien aus den USA und Europa wie viel Geld kommt. <b>Einmal je Woche</b> schichten sie um. Jeden Abend nach Börsenschluss wird nachgerechnet, ob sie das Halten schlagen.</p>
      <details class="lernbox klapp"><summary>So arbeitet das Team</summary><ul class="ca-liste"><li>Die eine Hälfte der Netze schaut 64 Börsentage zurück, die andere 128. Gerechnet wird ihr Durchschnitt.</li>
        <li>Jeder Kauf und Verkauf kostet 0,25 %. Kleine Änderungen lässt das Team deshalb sein.</li><li>Keine Aktie bekommt beim Umschichten mehr als 5 % des Geldes ihrer Region. Aktien, die in einem Jahr über die Hälfte verloren haben, werden nie bevorzugt.</li>
        <li>Entschieden wird am Abend, gehandelt zum Schlusskurs des nächsten Börsentags. Jede Entscheidung wird vorher gespeichert und nie nachträglich geändert.</li>
        <li>Dividenden und Wechselkurse sind nicht eingerechnet, weder beim Team noch beim Halten.</li></ul></details></div>`;

  function zeichnen() {
    if (!offen) return;
    const a = d?.anzeige, auf = $$('#v-kiteam details').map(x => x.open), fokus = document.activeElement?.id === 'kteSuche';
    ziel().innerHTML = kopf + (fehler && !d ? `<div class="panel"><p class="neg" style="margin:0">${esc(fehler)}</p></div>` : !d ? '<div class="panel muted">Wird geladen …</div>'
      : `${a ? depot(a) + aktien(a) + wechsel(a) : '<div class="panel"><p class="muted" style="margin:0">Das Team entscheidet gerade zum ersten Mal. Das dauert etwa eine Minute.</p></div>'}${a?.kurve.length > 120 ? `<div class="panel"><div class="panel-head"><h2>Fallende und steigende Aktien seit dem Start</h2></div>${gruppen(a)}</div>` : ''}${d.rueckblick ? rueckblick(d.rueckblick) : ''}${pruefung}
        <p class="warn">Das ist ein Versuch mit Spielgeld. Hier wird nichts gekauft oder verkauft, auch nicht in deinem Depot. Niemand kann Kurse sicher vorhersagen.</p>`);
    $$('#v-kiteam details').forEach((x, i) => { x.open = !!auf[i]; });
    if (!a) return;
    listeZeichnen();
    $('#kteSuche').oninput = e => { suche = e.target.value; alleZeigen = false; listeZeichnen(); };
    if (fokus) $('#kteSuche').focus();
  }

  async function holen() {
    if (holt) return;
    holt = true;
    try { const neu = await api.get('/api/ki/team'), anders = neu.anzeige?.ts !== d?.anzeige?.ts || neu.rueckblick?.ts !== d?.rueckblick?.ts || !d; d = neu; fehler = ''; if (anders) zeichnen(); }
    catch (e) { fehler = e.message; if (!d) zeichnen(); }
    finally { holt = false; }
    clearTimeout(uhr);
    if (offen) uhr = setTimeout(holen, d?.anzeige ? 300000 : 10000);
  }

  window.kiTeamAnzeigen = v => {
    const reiter = $('#tabs [data-view="kiteam"]');
    if (!reiter || !kann('kiteam') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'kiteam';
    if (auf === offen) return;
    offen = auf; clearTimeout(uhr);
    if (auf) { zeichnen(); holen(); }
  };
})();
