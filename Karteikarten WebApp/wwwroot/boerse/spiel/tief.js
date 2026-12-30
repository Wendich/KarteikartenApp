'use strict';
/* Börsenspiel – Tiefentraining (Services/Boerse/BoersenTief.cs), seit dem 30.12.2026 kein eigener Reiter mehr, sondern der Schalter
   „Gründlich“ oben im Kauftraining. Intern bleibt es die Ansicht „tief“ (setView, gemerkter Reiter, Assistent).

   Absichtlich kein eigenes Formular: Es zeigt die Seite des Kauftrainings noch einmal in einem Rahmen (index.html?tief=1). Jede
   Stellschraube, die dort dazukommt, gibt es damit auch hier. Was anders ist, steht an den Stellen mit TIEF in app.js und training.js. */
(() => {
  let rahmen = null;
  const hoehe = () => { if (rahmen) rahmen.style.height = Math.max(520, window.innerHeight - 12) + 'px'; };
  function bauen() {
    if (rahmen) return;
    rahmen = document.createElement('iframe');
    rahmen.title = 'Tiefentraining';
    rahmen.src = 'index.html?tief=1';
    $('#v-tief').appendChild(rahmen);
    hoehe();
    window.addEventListener('resize', hoehe);
  }
  const STUFEN = [['training', 'Normal', 'Kauftraining: schnell, meist in einer Minute fertig.'], ['tief', 'Gründlich', 'Tiefentraining: dieselbe Rechnung, probiert viel mehr aus und dauert länger.']];
  /// v ist nicht immer die offene Ansicht: Der Assistent ruft das nur auf, damit der Rahmen da ist.
  function schalter() {
    const ziel = $('#tiefeWahl');
    ziel.hidden = !['training', 'tief'].includes(view);
    if (ziel.hidden || ziel.dataset.an === view) return;
    ziel.dataset.an = view;
    ziel.innerHTML = `<div class="panel tiefe"><b id="tiefeTitel">Wie gründlich?</b><div class="btns" role="group" aria-labelledby="tiefeTitel">${STUFEN.map(([id, name]) => `<button type="button" class="btn ghost small${id === view ? ' gewaehlt' : ''}" data-tiefe="${id}" aria-pressed="${id === view}">${name}</button>`).join('')}</div>
      <span class="muted">${STUFEN.find(x => x[0] === view)[2]}</span></div>`;
    ziel.querySelectorAll('[data-tiefe]').forEach(b => { b.onclick = () => { setView(b.dataset.tiefe); ziel.querySelector(`[data-tiefe=${b.dataset.tiefe}]`)?.focus({ preventScroll: true }); }; });
  }
  window.tiefAnzeigen = v => {
    if (TIEF || !kann('tiefkauf')) return;
    schalter();
    if (v === 'tief') bauen();
  };
})();
