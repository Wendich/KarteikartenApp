/* ─────────────────────────────────────────────────────────────────────────────
   Firmentafel: Wer ist das Unternehmen, und wie läuft es gerade?

   Steht in der Handelsansicht unter dem Kursbild. Drei Teile, die bewusst
   auseinandergehalten werden, weil sie verschieden verlässlich sind:

     1. „Das Unternehmen“ – von Hand geschrieben, mit Stand-Vermerk. Das steht
        so in Data/boerse-firmen.json und kommt von keinem Modell.
     2. „Die Zahlen“ – vom Server aus den Kursen gerechnet. Nachprüfbar.
     3. „Wie es gerade läuft“ und die Zeitleiste – vom lokalen Sprachmodell aus
        genau diesen Zahlen und aus echten Meldungen zum Wertpapier gemacht.

   Der Unterschied steht auch in der Oberfläche, nicht nur hier im Code: Wer
   nicht weiß, welcher Teil gerechnet und welcher geschrieben ist, glaubt am
   Ende einem Satz, der nur gut klingt.

   Gegenstück: Services/Boerse/BoersenFirma.cs
   ──────────────────────────────────────────────────────────────────────────── */
(() => {
  'use strict';

  const F = { symbol: null, bogen: null, laeuft: false, aufwand: 'mittel', offen: false };

  // Dieselbe kleine Karte wie im Schnell-Training; die dortige steckt in einer eigenen Kapsel.
  const karte = (titel, wert, unten, cls = '') =>
    `<div class="probe-karte"><div class="t">${esc(titel)}</div><div class="v ${cls}">${wert}</div>
     <div class="sub">${unten}</div></div>`;

  const p1 = x => nf(1, 1).format(x ?? 0);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');

  const AUFWAND = [
    ['kurz', 'kurz – sechs Meldungen, kein Nachdenken'],
    ['mittel', 'mittel – zwölf Meldungen'],
    ['gruendlich', 'gründlich – zwanzig Meldungen, mit Nachdenken'],
  ];

  /* Die Tafel neu aufbauen. Wird von app.js beim Öffnen eines Wertpapiers gerufen. */
  window.firmaAnzeigen = async function (sym) {
    const ziel = $('#firmaTafel');
    if (!ziel) return;
    if (!kann('firma')) { ziel.innerHTML = ''; return; }
    if (!sym) { ziel.innerHTML = ''; F.symbol = null; return; }
    if (F.symbol === sym && F.bogen) { zeichnen(); return; }

    F.symbol = sym;
    F.bogen = null;
    ziel.innerHTML = `<div class="panel"><div class="panel-head"><h2>Über das Unternehmen</h2>
      <span class="muted">wird geladen …</span></div></div>`;
    try {
      const b = await api.get('/api/firma?s=' + encodeURIComponent(sym));
      if (F.symbol !== sym) return;        // inzwischen ein anderes Papier geöffnet
      F.bogen = b;
      zeichnen();
    } catch (e) {
      if (F.symbol !== sym) return;
      ziel.innerHTML = `<div class="panel"><div class="panel-head"><h2>Über das Unternehmen</h2></div>
        <p class="neg">${esc(e.message)}</p></div>`;
    }
  };

  function zeichnen() {
    const b = F.bogen;
    const ziel = $('#firmaTafel');
    if (!b || !ziel) return;

    ziel.innerHTML = `
      ${unternehmen(b)}
      ${lageTafel(b)}
      ${zeitleiste(b)}`;

    const knopf = $('#fiAuffrischen');
    if (knopf) knopf.onclick = auffrischen;
    const wahl = $('#fiAufwand');
    if (wahl) wahl.onchange = () => { F.aufwand = wahl.value; };
    const mehr = $('#fiQuellenAuf');
    if (mehr) mehr.onclick = () => { F.offen = !F.offen; zeichnen(); };
  }

  /* ───────── 1. Das Unternehmen (handgeschrieben) ───────── */
  function unternehmen(b) {
    if (!b.profil?.length && !b.treiber?.length) {
      return `<div class="panel">
        <div class="panel-head"><h2>Über das Unternehmen</h2>
          <span class="muted">${esc(b.symbol)}</span></div>
        <p class="muted">Für dieses Wertpapier ist noch kein Profil geschrieben. Die Zahlen und die
          Lage unten gibt es trotzdem – nur die Beschreibung der Firma fehlt. Sie wird von Hand
          gepflegt und nicht von der KI erzeugt, damit darin nichts Erfundenes steht.</p>
      </div>`;
    }
    return `<div class="panel">
      <div class="panel-head"><h2>Das Unternehmen</h2>
        <span class="muted">${esc(b.name)}${b.boerse ? ' · ' + esc(b.boerse) : ''}</span></div>
      <ul class="mix-gemeinsam">${b.profil.map(z => `<li>${esc(z)}</li>`).join('')}</ul>
      ${b.treiber?.length ? `<h3 class="probe-h3">Was den Kurs erfahrungsgemäß bewegt</h3>
        <ul class="mix-gemeinsam">${b.treiber.map(z => `<li>${esc(z)}</li>`).join('')}</ul>` : ''}
      ${b.achtung ? `<p class="neg" style="font-weight:600">⚠ ${esc(b.achtung)}</p>` : ''}
      <small class="hint">Dieser Abschnitt ist <b>von Hand geschrieben</b>${b.profilStand
        ? ` (Stand ${esc(b.profilStand)})` : ''} und stammt nicht von der KI. Er beschreibt das
        Geschäft, nicht die Tageslage – dafür ist der nächste Abschnitt da.</small>
    </div>`;
  }

  /* ───────── 2. Die Zahlen (gerechnet) + 3. die Lage (Modell) ───────── */
  function lageTafel(b) {
    const z = b.zahlen;
    const kann_ = b.kannAuffrischen;
    return `<div class="panel">
      <div class="panel-head"><h2>Wie es gerade läuft</h2>
        <span class="muted">${b.lageStand
          ? `Stand ${dt(b.lageStand)}${b.lageModell ? ' · ' + esc(b.lageModell) : ''}${
              b.lageAufwand ? ' · Recherche ' + esc(b.lageAufwand) : ''}`
          : 'noch nicht erstellt'}</span></div>

      ${z ? `<div class="probe-karten">
        ${karte('Kurs', `${nf(2, 2).format(z.kurs)} ${esc(cs(z.waehrung))}`,
          z.tag != null ? `heute ${proz(z.tag)}` : 'heute unverändert', klasse(z.tag))}
        ${karte('Eine Woche', z.woche != null ? proz(z.woche) : '–', 'gegenüber vor 7 Tagen', klasse(z.woche))}
        ${karte('Ein Monat', z.monat != null ? proz(z.monat) : '–', 'gegenüber vor 30 Tagen', klasse(z.monat))}
        ${karte('Drei Monate', z.quartal != null ? proz(z.quartal) : '–', 'gegenüber vor 91 Tagen', klasse(z.quartal))}
        ${karte('Ein Jahr', z.jahr != null ? proz(z.jahr) : '–',
          z.dreiJahre != null ? `drei Jahre ${proz(z.dreiJahre)}` : 'gegenüber vor 365 Tagen', klasse(z.jahr))}
        ${karte('Zum Jahreshoch', proz(z.abstandHoch),
          z.hoch52 ? `Hoch ${nf(2, 2).format(z.hoch52)} ${esc(cs(z.waehrung))}` : '', klasse(z.abstandHoch))}
        ${karte('Über dem Jahrestief', proz(z.abstandTief),
          z.tief52 ? `Tief ${nf(2, 2).format(z.tief52)} ${esc(cs(z.waehrung))}` : '')}
        ${karte('Schwankung', `${nf(0).format(z.schwankungJahr)} %`, 'aufs Jahr gerechnet')}
      </div>
      <small class="hint">Diese Zahlen rechnet der Server aus den Kursen – sie sind nachprüfbar und
        kommen nicht von der KI.</small>` : '<p class="muted">Für dieses Wertpapier sind gerade keine Kurse zu bekommen.</p>'}

      ${b.lage?.length ? `<h3 class="probe-h3">Stichpunkte der KI</h3>
        <ul class="mix-gemeinsam">${b.lage.map(z2 => `<li>${esc(z2)}</li>`).join('')}</ul>
        <small class="hint">Geschrieben vom <b>Sprachmodell dieses Servers</b> aus den Zahlen oben und
          aus echten Meldungen zu diesem Wertpapier. Es darf nichts anderes benutzen und soll sagen,
          wenn die Meldungen eine Bewegung nicht erklären. Trotzdem gilt: nachlesen, nicht glauben –
          die Quellen stehen unten.</small>`
      : `<p class="muted" style="margin-top:12px">Für dieses Wertpapier hat noch niemand die Lage
          erstellen lassen. ${kann_
            ? 'Der Knopf unten holt die Meldungen zu diesem Papier und lässt das Modell dieses Servers daraus Stichpunkte machen.'
            : ''}</p>`}

      ${z?.spruenge?.length ? `<h3 class="probe-h3">Tage, an denen etwas passiert ist</h3>
        <div class="table-wrap"><table class="tbl">
          <tr><th>Tag</th><th class="r">Veränderung</th><th class="r">Schlusskurs</th></tr>
          ${z.spruenge.map(s => `<tr>
            <td>${esc(s.datum)}</td>
            <td class="r ${klasse(s.prozent)}"><b>${proz(s.prozent)}</b></td>
            <td class="r">${nf(2, 2).format(s.kurs)} ${esc(cs(z.waehrung))}</td></tr>`).join('')}
        </table></div>
        <small class="hint">Alle Tagessprünge über 3 Prozent der letzten 120 Börsentage. Genau diese
          Tage bekommt das Modell vorgelegt, damit es sie mit den Meldungen zusammenbringt.</small>` : ''}

      <div class="btns" style="margin-top:14px">
        ${kann_ ? `<button class="btn" id="fiAuffrischen">${b.lage?.length ? 'Neu recherchieren' : 'Lage erstellen'}</button>
          <select id="fiAufwand" style="max-width:22rem">${AUFWAND.map(([w, n]) =>
            `<option value="${w}" ${w === F.aufwand ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select>`
          : ''}
      </div>
      ${kann_ ? `<small class="hint">Rechnet auf dem Rechner, der auch die Seite ausliefert
        ${b.modell ? `(Modell <b>${esc(b.modell)}</b>)` : ''} – je nach Aufwand dauert das eine halbe bis
        mehrere Minuten, und es kann immer nur eine Anfrage auf einmal laufen. Der Text gilt für alle
        Spieler: Wer ihn auffrischt, arbeitet für alle mit.</small>`
        : `<small class="hint">${b.verfuegbar
          ? 'Das eigene Sprachmodell ist für dieses Konto nicht freigeschaltet – du siehst die Texte, kannst sie aber nicht auffrischen.'
          : 'Auf diesem Server läuft kein eigenes Sprachmodell. Profil und Zahlen gibt es trotzdem.'}</small>`}
      <div id="fiStatus"></div>
    </div>`;
  }

  /* ───────── Die absteigende Zeitleiste ───────── */
  function zeitleiste(b) {
    if (!b.zeitleiste?.length && !b.quellen?.length) return '';
    const zeichen = w => (w === '+' ? '▲' : w === '-' ? '▼' : '•');
    const farbe = w => (w === '+' ? 'pos' : w === '-' ? 'neg' : 'muted');
    return `<div class="panel">
      <div class="panel-head"><h2>Was war</h2>
        <span class="muted">${b.zeitleiste?.length || 0} Einträge · neueste zuerst</span></div>
      ${b.zeitleiste?.length ? `<ol class="firma-zeit">
        ${b.zeitleiste.map(e => `<li>
          <span class="firma-zeit-tag">${esc(e.datum)}</span>
          <span class="firma-zeit-wirkung ${farbe(e.wirkung)}">${zeichen(e.wirkung)}</span>
          <span class="firma-zeit-text"><b>${esc(e.titel)}</b>${e.text ? ' – ' + esc(e.text) : ''}
            ${e.quelle ? ` <a href="${esc(e.quelle)}" target="_blank" rel="noopener noreferrer nofollow">Quelle</a>` : ''}</span>
        </li>`).join('')}
      </ol>
      <small class="hint">▲ hat den Kurs getragen, ▼ hat ihn belastet, • unklar. Die Liste wächst mit
        jedem Auffrischen: Bekanntes bleibt stehen, Neues kommt oben dazu.</small>` : ''}

      ${b.quellen?.length ? `<h3 class="probe-h3">
        <button class="btn ghost small" id="fiQuellenAuf">${F.offen ? 'Quellen verbergen' : `Die ${b.quellen.length} Meldungen zeigen, die dem Modell vorlagen`}</button></h3>
        ${F.offen ? `<ul class="mix-gemeinsam">${b.quellen.map(q => `<li>
          <span class="muted">${esc(q.datum || 'ohne Datum')}</span> –
          <a href="${esc(q.link)}" target="_blank" rel="noopener noreferrer nofollow">${esc(q.titel)}</a>
          ${q.text ? `<br><span class="muted">${esc(q.text)}</span>` : ''}</li>`).join('')}</ul>
        <small class="hint">Fremde Seiten. Was dort steht, hat niemand hier geprüft – das Modell hat
          nur die Überschriften und Anrisse bekommen, die du hier auch siehst.</small>` : ''}` : ''}
    </div>`;
  }

  /* ───────── Auffrischen ───────── */
  async function auffrischen() {
    if (F.laeuft || !F.symbol) return;
    F.laeuft = true;
    const knopf = $('#fiAuffrischen');
    if (knopf) { knopf.disabled = true; knopf.textContent = 'Das Modell arbeitet …'; }
    $('#fiStatus').innerHTML = `<p class="muted" style="margin-top:10px">Die Meldungen zu
      ${esc(F.symbol)} werden geholt und dem Sprachmodell vorgelegt. Das kann je nach Aufwand ein
      paar Minuten dauern – lass die Seite dabei offen.</p>`;
    const sym = F.symbol;
    try {
      const b = await api.post('/api/firma/auffrischen', {
        symbol: sym, aufwand: F.aufwand, waehrung: base(),
      });
      if (F.symbol !== sym) return;
      F.bogen = b;
      zeichnen();
      toast('Lage erstellt', `${b.lage.length} Stichpunkte, ${b.zeitleiste.length} Einträge in der Zeitleiste`, 'ok');
    } catch (e) {
      if (F.symbol !== sym) return;
      $('#fiStatus').innerHTML = `<p class="neg" style="margin-top:10px">${esc(e.message)}</p>`;
      if (knopf) { knopf.disabled = false; knopf.textContent = 'Noch einmal versuchen'; }
    } finally {
      F.laeuft = false;
    }
  }
})();
