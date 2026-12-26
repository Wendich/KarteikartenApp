'use strict';
/* Börsenspiel – Reiter „Tiefentraining“ (Services/Boerse/BoersenTief.cs).

   Absichtlich kein eigenes Formular: Der Reiter zeigt die Seite des Kauftrainings noch einmal in einem
   Rahmen (index.html?tief=1). Jede Stellschraube, die dort dazukommt, gibt es damit auch hier. Was
   anders ist, steht an den Stellen mit TIEF in app.js und training.js. */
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
  window.tiefAnzeigen = v => {
    const reiter = $('#tabs [data-view=tief]');
    if (reiter && kann('tiefkauf') && !TIEF) reiter.hidden = false;
    if (v === 'tief' && kann('tiefkauf') && !TIEF) bauen();
  };
})();
