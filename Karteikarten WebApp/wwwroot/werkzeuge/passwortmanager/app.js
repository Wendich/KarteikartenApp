// Passwortmanager - Hauptlogik
(function () {
    const $ = id => document.getElementById(id);
    
    // Zeichenmengen
    const CHAR_SETS = {
        lowercase: 'abcdefghijklmnopqrstuvwxyz',
        uppercase: 'ABCDEFGHIJKLMNOPQRSTUVWXYZ',
        numbers: '0123456789',
        symbols: '!@#$%^&*()_+-=[]{}|;:,.<>?'
    };

    // Passwort generieren
    function generatePassword(length, settings) {
        let chars = '';
        if (settings.lowercase) chars += CHAR_SETS.lowercase;
        if (settings.uppercase) chars += CHAR_SETS.uppercase;
        if (settings.numbers) chars += CHAR_SETS.numbers;
        if (settings.symbols) chars += CHAR_SETS.symbols;

        if (!chars) {
            // Mindestens eine Option muss ausgewählt sein
            chars = CHAR_SETS.lowercase;
        }

        let password = '';
        const array = new Uint32Array(length);
        crypto.getRandomValues(array);

        for (let i = 0; i < length; i++) {
            password += chars[array[i] % chars.length];
        }

        return password;
    }

    // Passwortstärke berechnen
    function calculateStrength(password) {
        let strength = 0;
        const length = password.length;
        const hasLower = /[a-z]/.test(password);
        const hasUpper = /[A-Z]/.test(password);
        const hasNumber = /[0-9]/.test(password);
        const hasSymbol = /[!@#$%^&*()_+\-=\[\]{}|;:',.<>?]/.test(password);

        // Basispunkte für Länge
        if (length >= 8) strength += 10;
        if (length >= 12) strength += 20;
        if (length >= 16) strength += 30;
        if (length >= 20) strength += 20;

        // Bonus für Zeichenarten
        if (hasLower) strength += 10;
        if (hasUpper) strength += 15;
        if (hasNumber) strength += 15;
        if (hasSymbol) strength += 20;

        return strength;
    }

    // Stärke-Text und Farbe bestimmen
    function getStrengthTextAndClass(strength) {
        if (strength < 30) return { text: 'Schwach', className: 'weak' };
        if (strength < 50) return { text: 'Mittel', className: 'moderate' };
        if (strength < 70) return { text: 'Stark', className: 'strong' };
        return { text: 'Sehr stark', className: 'very-strong' };
    }

    // In Zwischenablage kopieren
    async function copyToClipboard(text) {
        try {
            await navigator.clipboard.writeText(text);
            const btn = $('kopieren');
            const originalText = btn.innerHTML;
            btn.innerHTML = '<i class="bi bi-check"></i> Kopiert!';
            btn.classList.add('btn-success');
            btn.classList.remove('btn-outline-secondary');
            
            setTimeout(() => {
                btn.innerHTML = originalText;
                btn.classList.remove('btn-success');
                btn.classList.add('btn-outline-secondary');
            }, 2000);
        } catch (err) {
            // Fallback für ältere Browser
            const textarea = document.createElement('textarea');
            textarea.value = text;
            textarea.style.position = 'fixed';
            textarea.style.opacity = '0';
            document.body.appendChild(textarea);
            textarea.select();
            document.execCommand('copy');
            document.body.removeChild(textarea);
            
            const btn = $('kopieren');
            btn.innerHTML = '<i class="bi bi-check"></i> Kopiert!';
            setTimeout(() => {
                btn.innerHTML = '<i class="bi bi-clipboard"></i> Kopieren';
            }, 2000);
        }
    }

    // Stärke-Indikator aktualisieren
    function updateStrength(password) {
        const strength = calculateStrength(password);
        const strengthBar = $('passwort-staerke');
        const strengthText = $('staerke-text');
        const strengthPercent = Math.min(100, (strength / 100) * 100);

        strengthBar.style.width = `${strengthPercent}%`;
        
        // Klassen entfernen
        strengthBar.classList.remove('weak', 'moderate', 'strong', 'very-strong');
        
        const strengthInfo = getStrengthTextAndClass(strength);
        strengthBar.classList.add(strengthInfo.className);
        strengthText.textContent = `${strengthInfo.text} (${strength} Punkte)`;

        return strength;
    }

    // Hauptfunktion
    function init() {
        const settings = {
            lowercase: true,
            uppercase: true,
            numbers: true,
            symbols: false
        };

        const lengthSlider = $('passwort-laenge');
        const lengthValue = $('laenge-wert');
        const resultField = $('passwort-ergebnis');
        const copyBtn = $('kopieren');
        const newBtn = $('neu-generieren');

        // Checkbox-Event-Listener
        ['grossbuchstaben', 'kleinbuchstaben', 'zahlen', 'zeichen'].forEach(id => {
            const checkbox = $(id);
            checkbox.addEventListener('change', () => {
                const newSettings = {
                    lowercase: $('kleinbuchstaben').checked,
                    uppercase: $('grossbuchstaben').checked,
                    numbers: $('zahlen').checked,
                    symbols: $('zeichen').checked
                };
                
                // Mindestens eine Option muss ausgewählt sein
                if (!newSettings.lowercase && !newSettings.uppercase && 
                    !newSettings.numbers && !newSettings.symbols) {
                    // Setze Kleinbuchstaben als Standard zurück
                    $('kleinbuchstaben').checked = true;
                    newSettings.lowercase = true;
                }

                // Passwort neu generieren mit neuen Einstellungen
                const password = generatePassword(parseInt(lengthSlider.value), newSettings);
                resultField.value = password;
                updateStrength(password);
            });
        });

        // Längen-Slider Event-Listener
        lengthSlider.addEventListener('input', () => {
            lengthValue.textContent = lengthSlider.value;
            
            const password = generatePassword(parseInt(lengthSlider.value), settings);
            resultField.value = password;
            updateStrength(password);
        });

        // Kopieren-Button
        copyBtn.addEventListener('click', () => {
            if (resultField.value) {
                copyToClipboard(resultField.value);
            }
        });

        // Neu-Button
        newBtn.addEventListener('click', () => {
            const password = generatePassword(parseInt(lengthSlider.value), settings);
            resultField.value = password;
            updateStrength(password);
        });

        // Tastatur-Shortcuts
        document.addEventListener('keydown', (e) => {
            if (e.target.tagName === 'INPUT') return;
            
            if (e.key === 'g' && !e.ctrlKey && !e.metaKey) {
                // 'g' drücken für neues Passwort
                e.preventDefault();
                newBtn.click();
            }
            
            if (e.key === 'c' && !e.ctrlKey && !e.metaKey) {
                // 'c' drücken zum Kopieren
                e.preventDefault();
                copyBtn.click();
            }
        });

        // Initiales Passwort generieren
        const initialPassword = generatePassword(16, settings);
        resultField.value = initialPassword;
        updateStrength(initialPassword);

        console.log('Passwortmanager geladen. Drücke G für neues Passwort, C zum Kopieren.');
    }

    // Init beim Laden
    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();