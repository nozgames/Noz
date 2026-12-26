# Sourced by a game's mac.sh for `play`, after common.sh, with `build [Debug|Release]` (what game_build on=mac runs,
# tools/drive) or `clean`: this worktree's files as they are, uncommitted changes too, sent to
# ~/<game>-work/play-<worktree>/tree, imported when they changed, the game built there. game_start on=mac then starts
# it through play-there.sh.

DIR="$ROOT/artifacts/temp/mac-play"     # the lists a send works with; there.<config>: what was built where
TEST=$(worktree_there play)

source "$MAC_TOOLS/send.sh"

play() {
    local config=${2:-Debug} code
    case "${1:-}" in
    build) ;;
    clean)
        # Its games first, each ended by the script that runs it.
        there <<'EOS' || return
games() { pgrep -f "^bash $T/tree/.*/play-there.sh $T "; }
for p in $(games); do kill -TERM "$p" && echo "ending a game of this worktree there (pid $p)"; done
for i in $(seq 1 20); do [ -n "$(games)" ] || break; sleep 0.5; done
[ -z "$(games)" ] || { echo "its games have not ended yet: $(games)"; exit 1; }
rm -rf "$T" "$TMP"
EOS
        rm -f "$DIR"/there.*
        echo "removed $M:$GAME-work/$TEST"; return ;;
    *) echo "mac.sh play build [Debug|Release] | play clean" >&2; return 2 ;;
    esac
    case "$config" in Debug|Release) ;; *) echo "play build Debug or Release, not '$config'" >&2; return 2 ;; esac
    mkdir -p "$DIR"
    rm -f "$DIR/there.$config"
    TREE_SENT=now
    send_tree || return
    { printf 'CONFIG=%q\n' "$config"; cat "$MAC_TOOLS/env.sh"; cat <<'EOS'
cd "$T/tree" || exit 2
work_env "$TMP"
# The compiler server the builds leave waiting (found through $TMP, so no other worktree's).
trap 'dotnet build-server shutdown > /dev/null 2>&1 < /dev/null' EXIT
id=$(cat "$T/tree.id")
if [ "$(cat "$T/imported.id" 2>/dev/null)" != "$id" ] || [ ! -d artifacts/assets/shader ] || [ -e artifacts/assets.importing ]; then
    s=$(date +%s)
    bash ./import.sh > "$T/import.log" 2>&1 < /dev/null || { tail -30 "$T/import.log"; echo "the import failed on the Mac"; exit 1; }
    echo "$id" > "$T/imported.id"
    echo "$(grep -E '^\[INFO\] (Up to date|Imported:)' "$T/import.log" | tail -1 | sed 's/^\[INFO\] //') ($(( $(date +%s) - s )) s with the importer's build)" >&2
fi
dotnet build "$PROJECT" -c "$CONFIG" -nologo -v:q -clp:NoSummary 2>&1 < /dev/null | sed "s|$T/tree/||g"
code=${PIPESTATUS[0]}
[ "$code" = 0 ] || exit "$code"
# Pictures nobody fetched (a running game's may be on their way).
find "$T/shots" -mindepth 1 -maxdepth 1 -mmin +60 -exec rm -rf {} + 2>/dev/null
# For game_start: this folder, and its games' temp folder.
echo "@there@ $T $TMP"
EOS
    } | there > "$DIR/build.out"
    code=$?
    grep -v '^@there@' "$DIR/build.out"
    [ "$code" = 0 ] || return "$code"
    sed -n "s|^@there@ |$M |p" "$DIR/build.out" > "$DIR/there.$config"
}

set +e
play "$@"
exit $?
