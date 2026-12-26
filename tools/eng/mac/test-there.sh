# Run ON the Mac by test.sh (piped to its bash after lock.sh, env.sh and these variables): the tree that was sent
# to $T/tree, imported when it changed, then the `test` of the game's drive program (tools/drive) or a script of the
# game's. Everything it writes is under the work folder.
#   W the work folder; T this worktree's folder in it, TMP its temp folder; GAME, GAME_VAR the game's name, small and in
#   capitals; DRIVE its drive program's project; RUN this run's name; KIND test|script; ARGS the words after it, quoted;
#   VARS the caller's variables, quoted assignments; COMMIT, TREES what `git rev-parse` would say there (the sent tree is
#   no git repository): ${GAME_VAR}_COMMIT and _TREES for the tests, as _ROOT is the tree.
# After the script its stdin carries a line a second: when they stop, nobody waits for this run any more
# and it ends, waiting in line or at work (watch_caller, lock.sh).
{               # (in one piece, so that bash has read all of it when the watcher takes the rest of stdin)
set -o pipefail
TREE="$T/tree"
OUT="$T/out"                # what goes back: answer.txt, logs/, tests/, made.list
eval "ARGS=($ARGS)"
exec 3>&2                  # for what run says while its command writes elsewhere

echo $$ > "$T/run.pid"
child=
watcher=
ready=
end() {
    # Only this run's own processes: its process group (dotnet, test hosts, games they started).
    if [ -n "$child" ] && kill -0 -- "-$child" 2>/dev/null; then
        kill -TERM -- "-$child" 2>/dev/null; sleep 2; kill -KILL -- "-$child" 2>/dev/null
    fi
    [ -z "$watcher" ] || kill "$watcher" 2>/dev/null
    # The compiler server its builds left waiting (found through $TMP, so no other worktree's).
    [ -z "$ready" ] || dotnet build-server shutdown > /dev/null 2>&1 < /dev/null
    rm -f "$T/run.pid"
    drop_lock
}
trap end EXIT
trap 'exit 130' HUP INT TERM
trap : PIPE             # (nobody reads any more: the watcher ends it, in order; a handler, so that what it starts has its own)
watch_caller
take_lock "$KIND ${ARGS[*]} ($(basename "$T"))"

export "${GAME_VAR}_ROOT=$TREE" "${GAME_VAR}_COMMIT=$COMMIT" "${GAME_VAR}_TREES=$TREES"
[ -z "$VARS" ] || eval "export $VARS"
rm -rf "$TMP" "$OUT"
mkdir -p "$OUT"
echo "$RUN" > "$OUT/run.id"
work_env "$TMP"
ready=1
cd "$TREE" || exit 2

# A command in a process group of its own, waited for. Never in a pipeline: that
# is a shell of its own, `end` would not know the child, and a stop would wait for the pipeline's end.
run() {
    set -m
    "$@" < /dev/null &
    child=$!
    set +m
    local last= log
    while kill -0 "$child" 2>/dev/null; do
        log=$(ls -t "$TMP/$GAME-mcp/logs" 2>/dev/null | head -1)
        if [ -n "$log" ] && [ "$log" != "$last" ]; then last=$log; echo "$(date +%H:%M:%S) $log" >&3; fi
        sleep 1
    done
    wait "$child"
    local code=$?
    child=
    return $code
}

# The import, and the tools' build, only when the tree changed since they last went well
# (tree.id names what was sent).
id=$(cat "$T/tree.id")
if [ "$(cat "$T/imported.id" 2>/dev/null)" != "$id" ] || [ ! -d artifacts/assets/shader ] || [ -e artifacts/assets.importing ]; then
    s=$(date +%s)
    run bash ./import.sh > "$OUT/import.log" 2>&1 || { tail -30 "$OUT/import.log"; echo "the import failed on the Mac"; exit 1; }
    echo "$id" > "$T/imported.id"
    echo "$(grep -E '^\[INFO\] (Up to date|Imported:)' "$OUT/import.log" | tail -1 | sed 's/^\[INFO\] //') ($(( $(date +%s) - s )) s with the importer's build)" >&2
fi
touch "$T/started"
sleep 1
if [ "$KIND" = script ]; then
    mkfifo "$TMP/said"
    tee "$OUT/answer.txt" < "$TMP/said" &
    said=$!
    run bash "${ARGS[@]}" > "$TMP/said" 2>&1
    code=$?
    wait "$said"
else
    name=$(basename "$DRIVE" .csproj)
    dll=artifacts/tools/$name/bin/Release/$(sed -n 's:.*<TargetFramework>\(net[0-9.]*\)</TargetFramework>.*:\1:p' Directory.Build.props | head -1)/$name.dll
    if [ "$(cat "$T/built.id" 2>/dev/null)" != "$id" ] || [ ! -f "$dll" ]; then
        run dotnet build "$DRIVE" -c Release -nologo -v:q > "$OUT/tool-build.log" 2>&1 || { cat "$OUT/tool-build.log"; echo "$DRIVE did not build on the Mac"; exit 1; }
        echo "$id" > "$T/built.id"
    fi
    run dotnet "$dll" test "${ARGS[@]}" > "$OUT/answer.txt" 2>&1
    code=$?
    mv "$TMP/$GAME-mcp/logs" "$OUT/logs" 2>/dev/null
    mv "$TMP/$GAME-mcp/tests" "$OUT/tests" 2>/dev/null
    # The answer names files as they will lie on the PC (@OUT@, filled in by mac.sh).
    sed "s|$TMP/$GAME-mcp/|@OUT@/|g; s|$TREE/||g" "$OUT/answer.txt" > "$OUT/answer.tmp" && mv "$OUT/answer.tmp" "$OUT/answer.txt"
fi
# A script's results: what the run wrote under artifacts/temp and artifacts/shots.
if [ "$KIND" = script ] || [ -n "$VARS" ]; then
    find artifacts/temp artifacts/shots -type f -newer "$T/started" ! -path "artifacts/temp/$(basename "$DRIVE" .csproj)/*" ! -name import.log 2>/dev/null > "$OUT/made.list"
fi
exit $code
}
