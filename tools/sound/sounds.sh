#!/bin/sh
# sounds.cmd's twin. On a Mac it is untested, and has no `play` and no search by sound.
here=$(cd "$(dirname "$0")" && pwd)
py=${SOUNDS_PYTHON:-}
if [ -z "$py" ]; then
    py=python3
    for own in "${SOUNDS_HOME:-}/.venv/bin/python" "${SOUNDS_HOME:-}/.venv/Scripts/python.exe"; do
        [ -n "${SOUNDS_HOME:-}" ] && [ -f "$own" ] && py=$own
    done
fi
PYTHONPATH="$here" exec "$py" -P -m soundsearch "$@"
