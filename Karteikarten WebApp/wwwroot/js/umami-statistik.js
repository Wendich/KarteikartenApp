(() => {
    'use strict';
    const script = document.currentScript;
    const seite = script && script.getAttribute('data-seite');
    if (!seite || navigator.doNotTrack === '1' || window.doNotTrack === '1' || navigator.globalPrivacyControl === true) return;
    fetch('/statistik/erfassen', {
        method: 'POST',
        credentials: 'omit',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ seite }),
        keepalive: true
    }).then(antwort => {
        if (!antwort.ok) console.warn('Website-Statistik konnte nicht erfasst werden (HTTP ' + antwort.status + ').');
    }).catch(() => {
        console.warn('Website-Statistik ist momentan nicht erreichbar.');
    });
})();
