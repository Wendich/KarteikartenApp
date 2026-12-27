'use strict';
/* Börsenspiel – Knopf „Vollbild“ oben rechts.

   Das Spiel steckt in einem Rahmen der Seite /boerse. Gewöhnlich geht der ganze Inhalt des Rahmens
   ins echte Vollbild. Browser ohne diese Funktion (iPhone) bekommen den Ersatz: Der Rahmen legt
   sich über die ganze Webseite, die Leisten des Browsers bleiben dann stehen. */
(() => {
  const knopf = document.getElementById('btnVollbild');
  const wurzel = document.documentElement;
  let rahmen = null, ersatz = false, alterStil = '';
  try { rahmen = window.frameElement; } catch { /* fremde Seite */ }
  if (!wurzel.requestFullscreen && !rahmen) { knopf.hidden = true; return; }

  const an = () => !!document.fullscreenElement || ersatz;
  function zeigen() {
    wurzel.classList.toggle('vollbild', an());
    knopf.textContent = an() ? '✕ Vollbild beenden' : '⛶ Vollbild';
    knopf.title = an() ? 'Zurück zur normalen Ansicht (Esc)' : 'Das Börsenspiel auf dem ganzen Bildschirm zeigen';
    knopf.setAttribute('aria-pressed', String(an()));
  }
  function ersatzSetzen(ein) {
    if (!rahmen || ein === ersatz) return;
    if (ein) {
      alterStil = rahmen.style.cssText;
      Object.assign(rahmen.style, { position: 'fixed', top: '0', left: '0', width: '100vw', height: '100dvh',
        margin: '0', borderRadius: '0', zIndex: '5000' });
    } else rahmen.style.cssText = alterStil;
    rahmen.ownerDocument.documentElement.style.overflow = ein ? 'hidden' : '';
    ersatz = ein;
    zeigen();
  }
  knopf.onclick = async () => {
    if (ersatz) { ersatzSetzen(false); return; }
    if (document.fullscreenElement) { await document.exitFullscreen(); return; }
    try {
      if (!wurzel.requestFullscreen) throw new Error('fehlt');
      await wurzel.requestFullscreen();
    } catch { ersatzSetzen(true); }
  };
  document.addEventListener('fullscreenchange', zeigen);
  // Im echten Vollbild beendet der Browser selbst mit Esc; ein offenes Fenster geht beim Ersatz vor.
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && ersatz && !document.querySelector('dialog[open]') && document.getElementById('modalBg').classList.contains('hidden')) ersatzSetzen(false);
  }, true);
  zeigen();
})();
