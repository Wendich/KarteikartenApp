'use strict';
/* Börsenspiel – Grenzen im Dialog „Neuer Sparplan“ / „Sparplan ändern“ (extras.js).

   Die Rate wird nur investiert, wenn der Kurs zu Durchschnitten, Höchst- oder Tiefstpunkten gewählter
   Zeiträume passt; sonst wird sie angespart. Regeln: Services/Boerse/BoersenSparGrenzen.cs, Rückblick
   und Auto-Suche: BoersenSpielSparplan.cs, Messung: benchmarks/09-sparplan-grenzen. */
(() => {
  const ARTEN = [['unter', 'unter dem Durchschnitt, mindestens'], ['ueber', 'über dem Durchschnitt, mindestens'],
    ['tief', 'nah am tiefsten Punkt, höchstens darüber'], ['hoch', 'unter dem höchsten Punkt, mindestens']];
  // Die Wartezeit wird in Tagen eingegeben, der Server rechnet in Monaten zu 30,44 Tagen.
  const MONAT = 30.44;
  const JAHRE = [[1, 'Letztes Jahr'], [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre'], [10, 'Letzte 10 Jahre']];
  const ART = [['ohne', 'Ohne Grenzen'], ['selbst', 'Grenzen selbst einstellen'], ['auto', 'Auto – Grenzen suchen']];
  const VORGABE = () => [{ art: 'unter', tage: 180, abstand: 0 }, { art: 'hoch', tage: 365, abstand: 10 }];
  const p0 = x => nf(0).format(x ?? 0), p1 = x => nf(1, 1).format(x ?? 0);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';

  /// Baut den Abschnitt auf. plan = vorhandener Plan oder {}, lies = liefert Papier, Rate und Rhythmus.
  window.sparGrenzen = (ziel, plan, lies) => {
    const Z = { wahl: plan.grenzen?.length ? 'selbst' : 'ohne', jahre: 10, laeuft: false,
      grenzen: plan.grenzen?.length ? plan.grenzen.map(g => ({ ...g })) : VORGABE() };
    ziel.innerHTML = `<h3>Wann soll gekauft werden?</h3>
      <div class="chips links" id="sgWahl">${ART.map(([w, n]) => `<button type="button" class="chip" data-w="${w}">${esc(n)}</button>`).join('')}</div>
      <p id="sgText" style="margin:8px 0"></p>
      <div id="sgEin">
        <div id="sgSelbst"><div id="sgListe"></div>
          <button type="button" class="btn small ghost" id="sgPlus">+ Grenze</button>
          <label class="field" id="sgAlleFeld" style="margin-top:10px"><span>Bei mehreren Grenzen</span>
            <select id="sgAlle"><option value="1">müssen alle passen</option><option value="0">genügt eine</option></select></label></div>
        <label class="field"><span>Spätestens kaufen nach (0 = beliebig lange warten)</span>
          <div class="input-row"><input id="sgGeduld" type="text" inputmode="decimal" value="${Math.round((plan.geduld ?? 6) * MONAT)}"><span class="unit">Tagen</span></div></label>
        <div class="field"><span>Auf alten Kursen prüfen</span>
          <div class="chips links" id="sgJahre">${JAHRE.map(([j, n]) => `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div></div>
        <button type="button" class="btn small" id="sgTest"></button>
        <div id="sgErgebnis" style="margin-top:12px" aria-live="polite"></div>
      </div>`;
    $('#sgAlle').value = plan.alle === false ? '0' : '1';
    $$('#sgWahl .chip').forEach(b => b.onclick = () => { Z.wahl = b.dataset.w; $('#sgErgebnis').innerHTML = ''; zeichnen(); });
    $$('#sgJahre .chip').forEach(b => b.onclick = () => { Z.jahre = +b.dataset.j; zeichnen(); });
    $('#sgPlus').onclick = () => { sammeln(); Z.grenzen.push({ art: 'unter', tage: 90, abstand: 0 }); zeichnen(); };
    $('#sgTest').onclick = testen;

    /// Eingaben aus den Zeilen übernehmen, bevor neu gezeichnet wird
    function sammeln() {
      $$('#sgListe .grenze').forEach((z, i) => {
        Z.grenzen[i] = { art: z.querySelector('[data-f=art]').value, tage: parseNum(z.querySelector('[data-f=tage]').value), abstand: parseNum(z.querySelector('[data-f=abstand]').value) };
      });
    }

    function zeichnen() {
      $$('#sgWahl .chip').forEach(b => b.classList.toggle('on', b.dataset.w === Z.wahl));
      $$('#sgJahre .chip').forEach(b => {
        b.classList.toggle('on', +b.dataset.j === Z.jahre);
        b.disabled = Z.wahl === 'auto' && +b.dataset.j < 3;
      });
      $('#sgEin').style.display = Z.wahl === 'ohne' ? 'none' : '';
      $('#sgSelbst').style.display = Z.wahl === 'selbst' ? '' : 'none';
      $('#sgTest').textContent = Z.wahl === 'auto' ? 'Grenzen suchen' : 'Rückblick rechnen';
      $('#sgText').textContent = {
        ohne: 'Jede Rate wird sofort am Termin investiert.',
        selbst: 'Passt der Kurs am Termin nicht, wird die Rate angespart und gekauft, sobald er passt. Der Zeitraum zählt in Kalendertagen, geprüft wird mit den Tagesschlusskursen.',
        auto: 'Das Programm probiert viele Grenzen und Paare durch und prüft die besten auf Kursen, die es bei der Suche nicht gesehen hat.' }[Z.wahl];
      if (Z.wahl === 'auto' && Z.jahre < 3) { Z.jahre = 10; zeichnen(); return; }
      $('#sgListe').innerHTML = Z.grenzen.map((g, i) => `<div class="grenze">
          <select data-f="art" aria-label="Art der Grenze">${ARTEN.map(([w, n]) => `<option value="${w}" ${w === g.art ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select>
          <div class="input-row"><input data-f="abstand" type="text" inputmode="decimal" aria-label="Abstand in Prozent" value="${inNum(g.abstand) || '0'}"><span class="unit">%</span></div>
          <div class="input-row"><input data-f="tage" type="text" inputmode="numeric" aria-label="Zeitraum in Tagen" value="${inNum(g.tage)}"><span class="unit">Tage</span></div>
          <button type="button" class="btn small ghost" data-weg="${i}" aria-label="Grenze entfernen">✕</button></div>`).join('');
      $$('#sgListe [data-weg]').forEach(b => b.onclick = () => { sammeln(); Z.grenzen.splice(+b.dataset.weg, 1); zeichnen(); });
      $('#sgPlus').style.display = Z.grenzen.length >= 4 ? 'none' : '';
      $('#sgAlleFeld').style.display = Z.grenzen.length > 1 ? '' : 'none';
    }

    /// Was gespeichert werden soll – oder { fehler }.
    function werte() {
      if (Z.wahl === 'ohne') return { grenzen: [] };
      if (Z.wahl === 'auto') return { fehler: 'Bitte zuerst „Grenzen suchen“ drücken und die gefundenen übernehmen.' };
      sammeln();
      if (!Z.grenzen.length) return { fehler: 'Bitte eine Grenze anlegen oder „Ohne Grenzen“ wählen.' };
      if (Z.grenzen.some(g => !(g.abstand >= 0 && g.abstand <= 90))) return { fehler: 'Der Abstand muss zwischen 0 und 90 Prozent liegen.' };
      if (Z.grenzen.some(g => !(Number.isInteger(g.tage) && g.tage >= 5 && g.tage <= 730))) return { fehler: 'Der Zeitraum einer Grenze muss eine ganze Zahl von 5 bis 730 Tagen sein.' };
      const geduld = geduldWert();
      if (!(geduld >= 0 && geduld <= 60)) return { fehler: 'Die Wartezeit muss zwischen 0 und 1.826 Tagen liegen.' };
      return { grenzen: Z.grenzen, alle: $('#sgAlle').value === '1', geduld };
    }
    const geduldWert = () => parseNum($('#sgGeduld').value) / MONAT;

    async function testen() {
      if (Z.laeuft) return;
      const g = Z.wahl === 'auto' ? { geduld: geduldWert() } : werte();
      if (g.fehler) { toast('Grenzen prüfen', g.fehler, 'err'); return; }
      const { fehler, ...grund } = lies();
      if (fehler) { toast('Takt prüfen', fehler, 'err'); return; }
      if (!grund.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      Z.laeuft = true;
      $('#sgTest').disabled = true;
      const feld = $('#sgErgebnis');
      feld.innerHTML = `<p style="margin:0 0 6px">Kurse werden geholt …</p>
        <div role="progressbar" aria-label="Fortschritt" aria-valuemin="0" aria-valuemax="100" aria-valuenow="0"
          style="height:12px;border-radius:6px;background:var(--panel2);border:1px solid var(--border);overflow:hidden">
          <div style="height:100%;width:0;background:var(--accent);transition:width .3s ease"></div></div>`;
      const uhr = setInterval(async () => {
        const st = await api.get('/api/agent/fortschritt').then(x => x?.stand, () => null);
        const b = feld.querySelector('[role=progressbar]');
        if (!st || !b) return;
        b.firstElementChild.style.width = st.prozent + '%';
        b.setAttribute('aria-valuenow', Math.round(st.prozent));
        feld.firstElementChild.textContent = `${st.was} … ${p0(st.prozent)} %`;
      }, 500);
      try {
        const r = await api.post('/api/sparplan/test', { ...grund, ...g, auto: Z.wahl === 'auto', jahre: Z.jahre });
        if (feld.isConnected) zeigen(feld, r);
      } catch (e) {
        feld.innerHTML = `<p class="neg">${esc(e.message)}</p>`;
      } finally {
        clearInterval(uhr);
        Z.laeuft = false;
        if ($('#sgTest')) $('#sgTest').disabled = false;
      }
    }

    function zeigen(feld, r) {
      const w = r.waehrung, plus = 100 * (r.mit.endwert / r.ohne.endwert - 1);
      const zeile = (n, x) => `<tr><td>${n}</td><td class="r"><b>${money(x.endwert, w)}</b></td>
        <td class="r">${x.kaufkurs ? px(x.kaufkurs, w) : '–'}</td><td class="r">${p0(x.kaeufe)}</td><td class="r">${p0(x.wartegeld)} %</td></tr>`;
      const urteil = r.auto
        ? (r.bestanden ? ['pos', 'Die gefundenen Grenzen haben die Probe bestanden', 'Ein Hinweis, kein Beweis.']
          : ['neg', 'Keine Grenzen gefunden, auf die Verlass ist', 'Der normale Sparplan ist hier die bessere Wahl.'])
        : plus > 0.5 ? ['pos', `Mit Grenzen wären es ${p1(plus)} % mehr gewesen`, 'Ein Rückblick, kein Beweis für die Zukunft.']
          : plus < -0.5 ? ['neg', `Mit Grenzen wären es ${p1(-plus)} % weniger gewesen`, 'Das Warten hat mehr gekostet, als die günstigeren Kurse gebracht haben.']
            : ['', 'Praktisch kein Unterschied', 'Dann ist der normale Sparplan einfacher.'];
      // Seltener kaufen spart Gebühren. Das ist oft der ganze Vorteil und ginge auch mit einer selteneren Rate.
      const gespart = r.ohne.gebuehren - r.mit.gebuehren, mehr = r.mit.endwert - r.ohne.endwert;
      const gebuehrText = gespart < 1 ? '' : ` Gespart wurden ${money(gespart, w)} Gebühren, weil seltener gekauft wurde.`
        + (mehr > 0 && mehr <= gespart * 1.5 ? ' <b>Der Vorteil kommt vor allem daher, nicht aus besseren Kursen.</b>' : '');
      feld.innerHTML = `<h3 style="text-transform:none;letter-spacing:0;font-size:15px;color:inherit;margin:0 0 4px"><span class="${urteil[0]}">${urteil[1]}</span></h3>
        <p style="margin:0 0 8px">${urteil[2]}${gebuehrText}</p>
        ${r.auto ? `<p style="margin:0 0 8px">Beste von ${p0(r.vergleiche)} Möglichkeiten: <b>${r.texte.map(esc).join('</b> und <b>')}</b>.
          Auf gemischten Kursen findet die Suche in ${p1(r.glueck)} % der Fälle ebenso Gutes, gut wären höchstens 5 %.</p>` : ''}
        <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Endwert</th><th class="r">Ø Kaufkurs</th><th class="r">Käufe</th><th class="r">Ø wartendes Geld</th></tr>
          ${zeile('Mit Grenzen', r.mit)}${zeile('Normaler Sparplan', r.ohne)}</table></div>
        <p style="font-size:12px;margin:8px 0 0">${dt(r.von, false)} bis ${dt(r.bis, false)}${r.auto ? ', gesucht wurde nur davor' : ''}, eingezahlt ${money(r.mit.eingezahlt, w)}.
          Unterschied ${proz(plus)}. ${r.fenster ? `Über ${p0(r.fenster)} verschiedene Startmonate je ein Jahr lang war der Plan mit Grenzen ${p0(r.besser)}-mal besser.` : ''}
          Längste Wartezeit ${p0(r.mit.laengste * MONAT)} Tage. Ohne Dividenden, Zinsen und Wechselkursschwankung.</p>
        <p style="font-size:12px;margin:6px 0 0"><b>Stand heute:</b> ${r.heute.map(z => `${z.passt ? '✓' : '○'} ${esc(z.text)}${z.schwelle ? ` (${px(z.schwelle, w)}, Kurs ${px(z.kurs, w)})` : ''}`).join(' · ')}
          → ${r.heutePasst ? 'würde kaufen' : 'würde warten'}</p>
        ${r.auto ? '<button type="button" class="btn small ghost" id="sgNehmen" style="margin-top:10px">Diese Grenzen übernehmen</button>' : ''}`;
      if ($('#sgNehmen')) $('#sgNehmen').onclick = () => {
        Z.grenzen = r.grenzen.map(g => ({ art: g.Art ?? g.art, tage: g.Tage ?? g.tage, abstand: g.Abstand ?? g.abstand }));
        Z.wahl = 'selbst';
        $('#sgAlle').value = '1';
        feld.innerHTML = '';
        zeichnen();
      };
    }

    zeichnen();
    return { werte };
  };
})();
