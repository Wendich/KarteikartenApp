#!/usr/bin/env bash
# Hält Entwicklungsordner und GitHub aktuell (läuft am Ende von ./backup-usb.sh, geht auch einzeln).
#   1. Worktree ~/bh-entwicklung (Zweig „entwicklung“) auf den Stand von „main“ vorspulen,
#      wenn er sauber ist und nur hinterherhinkt – nie zusammenführen, nie Änderungen verwerfen.
#   2. „main“ und „entwicklung“ zu GitHub schieben (nur vorspulen, niemals --force).
# Probleme werden gemeldet, aber nichts wird erzwungen. Rückgabe 1, wenn ein Schritt nicht ging.
set -uo pipefail

projekt="$(cd "$(dirname "$0")/.." && pwd)"
remote="${BLUEPRINTHUB_GIT_REMOTE:-github}"
status=0
git_p() { git -C "$projekt" "$@"; }
warnung() { echo "⚠ $*" >&2; status=1; }

git_p rev-parse --is-inside-work-tree >/dev/null 2>&1 || { echo "Kein Git-Ordner: $projekt" >&2; exit 1; }
[ "$(git_p symbolic-ref --short HEAD 2>/dev/null)" = main ] \
    || { echo "Im Projektordner ist nicht „main“ ausgecheckt – kein Abgleich." >&2; exit 1; }

# ---- 1. Entwicklungsordner vorspulen
wt="$(git_p worktree list --porcelain | awk '/^worktree /{w=substr($0,10)} /^branch refs\/heads\/entwicklung$/{print w}')"
if [ -z "$wt" ]; then
    echo "Kein Entwicklungsordner (Zweig „entwicklung“) gefunden – übersprungen."
elif [ -n "$(git -C "$wt" status --porcelain --untracked-files=no)" ]; then
    warnung "Entwicklungsordner $wt hat ungespeicherte Änderungen – nicht aktualisiert."
elif git_p merge-base --is-ancestor entwicklung main; then
    if [ "$(git_p rev-parse entwicklung)" = "$(git_p rev-parse main)" ]; then
        echo "✓ Entwicklungsordner ist aktuell."
    elif git -C "$wt" merge --ff-only --quiet main; then
        echo "✓ Entwicklungsordner auf den Stand von main gebracht ($(git_p rev-parse --short main))."
    else
        warnung "Entwicklungsordner konnte nicht vorgespult werden."
    fi
elif git_p merge-base --is-ancestor main entwicklung; then
    echo "ℹ Entwicklungsordner ist weiter als main ($(git_p rev-list --count main..entwicklung) Commits, noch nicht übernommen)."
else
    warnung "main und entwicklung sind auseinandergelaufen – bitte zusammenführen lassen."
fi

# ---- 2. GitHub
if ! git_p remote get-url "$remote" >/dev/null 2>&1; then
    echo "Kein Git-Ziel „$remote“ eingerichtet – GitHub übersprungen."
else
    [ -z "$(git_p status --porcelain --untracked-files=no)" ] \
        || echo "ℹ Im Projektordner gibt es ungespeicherte Änderungen; zu GitHub geht nur der gespeicherte Stand."
    if timeout 90 env GIT_TERMINAL_PROMPT=0 GIT_SSH_COMMAND="ssh -o BatchMode=yes -o ConnectTimeout=15" \
        git -C "$projekt" push --quiet "$remote" main entwicklung 2>&1; then
        echo "✓ GitHub aktuell (main und entwicklung)."
    else
        warnung "Hochladen zu GitHub fehlgeschlagen (Internet, Schlüssel oder dort neuere Änderungen)."
    fi
fi
exit "$status"
