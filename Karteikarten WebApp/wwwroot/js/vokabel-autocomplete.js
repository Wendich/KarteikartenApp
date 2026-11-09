(() => {
    const dataElement = document.getElementById("vokabel-karten-data");
    const fields = [...document.querySelectorAll("[data-vokabel-eingabe]")];
    if (!dataElement || fields.length === 0) return;

    const dictionaryFiles = {
        de: { file: "de_DE_frami.dic", encoding: "windows-1252", label: "DE" },
        en: { file: "en_US.dic", encoding: "utf-8", label: "EN" },
        es: { file: "es_ES.dic", encoding: "utf-8", label: "ES" },
        fr: { file: "fr.dic", encoding: "utf-8", label: "FR" }
    };
    const cacheName = "blueprinthub-vokabelwoerter-v1";
    const dictionaryPromises = new Map();
    const dictionaries = new Map();
    const dictionaryBase = dataElement.dataset.woerterbuchBasis;
    const languageControls = [...document.querySelectorAll("[data-vokabel-sprache]")];
    const cards = JSON.parse(dataElement.textContent || "[]");

    for (const control of languageControls) {
        const side = control.dataset.vokabelSprache;
        control.addEventListener("change", () => {
            const field = fields.find(item => item.dataset.vokabelEingabe === side);
            if (field && document.activeElement === field) updateSuggestions(field);
        });
    }

    function normalize(value) {
        return value
            .normalize("NFKD")
            .replace(/\p{M}/gu, "")
            .replace(/ß/g, "ss")
            .replace(/œ/g, "oe")
            .replace(/æ/g, "ae")
            .replace(/[’ʼ]/g, "'");
    }

    function parseDictionary(text) {
        const entries = [];
        const lines = text.split(/\r?\n/);
        let firstContentLine = true;

        for (const line of lines) {
            let word = line.trim();
            if (!word || word.startsWith("#")) continue;
            if (firstContentLine && /^\d+$/.test(word)) {
                firstContentLine = false;
                continue;
            }
            firstContentLine = false;

            const flagSeparator = word.indexOf("/");
            if (flagSeparator >= 0) word = word.slice(0, flagSeparator);
            word = word.trim();
            if (!word || !/\p{L}/u.test(word)) continue;

            entries.push({ word, key: normalize(word).toLocaleLowerCase() });
        }

        entries.sort((left, right) => left.key < right.key ? -1 : left.key > right.key ? 1 : 0);
        return entries;
    }

    function findDictionaryMatches(entries, prefix) {
        let lower = 0;
        let upper = entries.length;
        while (lower < upper) {
            const middle = Math.floor((lower + upper) / 2);
            if (entries[middle].key < prefix) lower = middle + 1;
            else upper = middle;
        }

        const matches = [];
        for (let index = lower; index < entries.length && entries[index].key.startsWith(prefix); index++) {
            matches.push(entries[index]);
        }
        return matches;
    }

    async function readDictionaryResponse(url) {
        if ("caches" in window) {
            try {
                const cache = await caches.open(cacheName);
                const cached = await cache.match(url);
                if (cached) return cached;
            } catch {
                // The normal HTTP cache remains available if Cache Storage is blocked.
            }
        }

        const response = await fetch(url, { cache: "force-cache", credentials: "same-origin" });
        if (!response.ok) throw new Error(`HTTP ${response.status}`);

        if ("caches" in window) {
            try {
                const cache = await caches.open(cacheName);
                await cache.put(url, response.clone());
            } catch {
                // Dictionary loading does not depend on persistent browser storage.
            }
        }
        return response;
    }

    function loadDictionary(language) {
        if (dictionaries.has(language)) return Promise.resolve(dictionaries.get(language));
        if (!dictionaryPromises.has(language)) {
            const source = dictionaryFiles[language];
            const url = new URL(source.file, new URL(dictionaryBase, document.baseURI)).href;
            const promise = readDictionaryResponse(url)
                .then(response => response.arrayBuffer())
                .then(buffer => new TextDecoder(source.encoding).decode(buffer))
                .then(parseDictionary)
                .then(entries => {
                    dictionaries.set(language, entries);
                    dictionaryPromises.delete(language);
                    return entries;
                })
                .catch(error => {
                    dictionaryPromises.delete(language);
                    throw new Error(`${source.label}: ${error.message}`);
                });
            dictionaryPromises.set(language, promise);
        }
        return dictionaryPromises.get(language);
    }

    function getCurrentToken(field) {
        const caret = field.selectionStart;
        const before = field.value.slice(0, caret);
        const after = field.value.slice(caret);
        const prefixMatch = before.match(/[\p{L}\p{M}\p{N}]+(?:['’ʼ-][\p{L}\p{M}\p{N}]*)*$/u);
        if (!prefixMatch) return null;

        const suffixMatch = after.match(/^[\p{L}\p{M}\p{N}]*(?:['’ʼ-][\p{L}\p{M}\p{N}]+)*/u);
        const prefix = prefixMatch[0];
        return {
            prefix,
            key: normalize(prefix).toLocaleLowerCase(),
            start: caret - prefix.length,
            end: caret + (suffixMatch?.[0].length || 0),
            caret
        };
    }

    function makeSuggestions(field, token, languages) {
        const side = field.dataset.vokabelEingabe;
        const otherSide = side === "front" ? "back" : "front";
        const results = new Map();

        for (const card of cards) {
            const value = typeof card[side] === "string" ? card[side] : "";
            const translation = typeof card[otherSide] === "string" ? card[otherSide] : "";
            for (const match of value.matchAll(/[\p{L}\p{M}\p{N}]+(?:['’ʼ-][\p{L}\p{M}\p{N}]+)*/gu)) {
                const word = match[0];
                const key = normalize(word).toLocaleLowerCase();
                if (key.startsWith(token.key) && key !== token.key && !results.has(key)) {
                    results.set(key, { word, translation, language: "Karte" });
                }
            }
        }

        for (const language of languages) {
            const entries = dictionaries.get(language);
            if (!entries) continue;
            for (const entry of findDictionaryMatches(entries, token.key)) {
                if (entry.key !== token.key && !results.has(entry.key)) {
                    results.set(entry.key, { word: entry.word, translation: "", language: dictionaryFiles[language].label });
                }
            }
        }

        return [...results.values()]
            .sort((left, right) => {
                const leftFromCards = left.language === "Karte" ? 0 : 1;
                const rightFromCards = right.language === "Karte" ? 0 : 1;
                const typedPrefix = token.prefix.toLocaleLowerCase();
                const leftExactPrefix = left.word.toLocaleLowerCase().startsWith(typedPrefix) ? 0 : 1;
                const rightExactPrefix = right.word.toLocaleLowerCase().startsWith(typedPrefix) ? 0 : 1;
                return leftFromCards - rightFromCards
                    || leftExactPrefix - rightExactPrefix
                    || left.word.length - right.word.length
                    || left.word.localeCompare(right.word);
            })
            .slice(0, 15);
    }

    function languageFor(field) {
        const side = field.dataset.vokabelEingabe;
        const selected = languageControls.find(control => control.dataset.vokabelSprache === side)?.value || "auto";
        return dictionaryFiles[selected] ? [selected] : Object.keys(dictionaryFiles);
    }

    function createWidget(field) {
        const wrapper = field.closest(".vokabel-eingabe-rahmen");
        const list = document.createElement("div");
        const status = document.createElement("div");
        const id = `vokabel-vorschlaege-${field.dataset.vokabelEingabe}`;

        list.id = id;
        list.className = "vokabel-vorschlaege d-none";
        list.setAttribute("role", "listbox");
        status.className = "vokabel-vorschlag-status";
        status.setAttribute("aria-live", "polite");
        wrapper.append(list, status);
        field.setAttribute("aria-controls", id);
        field.setAttribute("aria-haspopup", "listbox");

        return { list, status, suggestions: [], selectedIndex: -1, token: null, requestId: 0 };
    }

    const widgets = new Map(fields.map(field => [field, createWidget(field)]));

    function closeSuggestions(field) {
        const widget = widgets.get(field);
        widget.requestId++;
        widget.list.classList.add("d-none");
        widget.list.replaceChildren();
        widget.status.textContent = "";
        field.setAttribute("aria-expanded", "false");
        field.removeAttribute("aria-activedescendant");
        widget.suggestions = [];
        widget.selectedIndex = -1;
    }

    function renderSuggestions(field, widget, token, suggestions) {
        widget.token = token;
        widget.suggestions = suggestions;
        widget.selectedIndex = -1;
        widget.list.replaceChildren();

        if (suggestions.length === 0) {
            widget.list.classList.add("d-none");
            field.setAttribute("aria-expanded", "false");
            field.removeAttribute("aria-activedescendant");
            return;
        }

        for (const [index, suggestion] of suggestions.entries()) {
            const option = document.createElement("button");
            const word = document.createElement("span");
            const detail = document.createElement("span");

            option.type = "button";
            option.id = `${widget.list.id}-option-${index}`;
            option.className = "vokabel-vorschlag";
            option.setAttribute("role", "option");
            option.setAttribute("aria-selected", "false");
            word.textContent = suggestion.word;
            detail.className = "vokabel-vorschlag-uebersetzung";
            detail.textContent = suggestion.translation
                ? `${suggestion.translation} · ${suggestion.language}`
                : suggestion.language;
            option.append(word, detail);
            option.addEventListener("pointerdown", event => event.preventDefault());
            option.addEventListener("click", () => applySuggestion(field, index));
            widget.list.append(option);
        }

        widget.list.classList.remove("d-none");
        field.setAttribute("aria-expanded", "true");
    }

    function selectSuggestion(field, index) {
        const widget = widgets.get(field);
        if (!widget.suggestions.length) return;

        widget.selectedIndex = (index + widget.suggestions.length) % widget.suggestions.length;
        [...widget.list.children].forEach((option, optionIndex) => {
            option.setAttribute("aria-selected", optionIndex === widget.selectedIndex ? "true" : "false");
        });
        const activeOption = widget.list.children[widget.selectedIndex];
        field.setAttribute("aria-activedescendant", activeOption.id);
        activeOption.scrollIntoView({ block: "nearest" });
    }

    function applySuggestion(field, index) {
        const widget = widgets.get(field);
        const suggestion = widget.suggestions[index];
        const token = getCurrentToken(field);
        if (!suggestion || !token) return;

        field.setRangeText(suggestion.word, token.start, token.end, "end");
        closeSuggestions(field);
        field.focus();
        field.dispatchEvent(new Event("input", { bubbles: true }));
    }

    async function updateSuggestions(field) {
        const widget = widgets.get(field);
        const requestId = ++widget.requestId;
        const token = getCurrentToken(field);
        const minimumLength = token?.prefix.endsWith("'") || token?.prefix.endsWith("’") ? 1 : 2;
        if (!token || token.key.length < minimumLength) {
            closeSuggestions(field);
            return;
        }

        const languages = languageFor(field);
        const localSuggestions = makeSuggestions(field, token, []);
        renderSuggestions(field, widget, token, localSuggestions);
        widget.status.textContent = "Lade lokale Wörterbücher …";

        const outcomes = await Promise.allSettled(languages.map(loadDictionary));
        if (requestId !== widget.requestId || document.activeElement !== field) return;

        const failures = outcomes
            .filter(outcome => outcome.status === "rejected")
            .map(outcome => outcome.reason.message);
        const suggestions = makeSuggestions(field, token, languages);
        renderSuggestions(field, widget, token, suggestions);
        widget.status.textContent = failures.length
            ? `Einige Wörterbücher konnten nicht geladen werden (${failures.join(", ")}).`
            : "";
    }

    for (const field of fields) {
        const widget = widgets.get(field);
        field.addEventListener("input", () => updateSuggestions(field));
        field.addEventListener("click", () => updateSuggestions(field));
        field.addEventListener("keyup", event => {
            if (["ArrowDown", "ArrowUp", "Enter", "Escape", "Tab"].includes(event.key)) return;
            updateSuggestions(field);
        });
        field.addEventListener("keydown", event => {
            if (widget.list.classList.contains("d-none")) return;
            if (event.key === "ArrowDown") {
                event.preventDefault();
                selectSuggestion(field, widget.selectedIndex + 1);
            } else if (event.key === "ArrowUp") {
                event.preventDefault();
                selectSuggestion(field, widget.selectedIndex <= 0 ? widget.suggestions.length - 1 : widget.selectedIndex - 1);
            } else if (event.key === "Enter" && widget.selectedIndex >= 0) {
                event.preventDefault();
                applySuggestion(field, widget.selectedIndex);
            } else if (event.key === "Tab" && widget.selectedIndex >= 0) {
                applySuggestion(field, widget.selectedIndex);
            } else if (event.key === "Escape") {
                closeSuggestions(field);
            }
        });
        field.addEventListener("blur", () => {
            window.setTimeout(() => {
                if (!widget.list.contains(document.activeElement)) closeSuggestions(field);
            }, 100);
        });
    }
})();
