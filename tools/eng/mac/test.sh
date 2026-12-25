# Sourced by a game's mac.sh, after common.sh, with one of
#   test <suite|all> [--filter <f>] [--config Debug|Release]    what the game's drive program's `test` runs
#   test stop | test clean                                      ends this worktree's run there; and removes its folder
#   script <path in the repository> [its words]                 a script of the game's; what it writes comes back too
# Sends this worktree's HEAD to ~/<game>-work/test-<worktree>/tree, runs test-there.sh there and brings back the
# answer and the logs. ${GAME_VAR}_* variables set here hold there, and those MAC_PASSES in eng/game.env names.

DIR="$ROOT/artifacts/temp/mac-test"     # the lists a send works with, and each run's results
TEST=$(worktree_there test)

source "$MAC_TOOLS/send.sh"

run_there() {       # test|script, then its words
    local kind=$1 out code v root vars=
    shift
    case "$kind ${1:-}" in
    "test stop") stop_run; return ;;
    "test clean")
        stop_run && $SSH "rm -rf ~/$GAME-work/$TEST ~/$GAME-work/$TMPNAME" && echo "removed $M:$GAME-work/$TEST"
        return ;;
    "test "|"test -"*) echo "mac.sh test <suite|all> [--filter <f>] [--config Debug|Release]" >&2; return 2 ;;
    "script "*) [ -n "${1:-}" ] && [ -f "$ROOT/$1" ] || { echo "no script '${1:-}' in $ROOT" >&2; return 2; } ;;
    esac
    [ -z "$(git -C "$ROOT" status --porcelain)" ] || echo "note: uncommitted changes are left out: what runs there is HEAD" >&2
    SSH="$SSH -o ServerAliveInterval=30"
    send_tree || return
    for v in $(compgen -e "${GAME_VAR}_") $(game_env MAC_PASSES); do
        case "$v" in "${GAME_VAR}_MAC"|"${GAME_VAR}_ROOT") ;; *) [ -z "${!v+set}" ] || vars="$vars $v=$(printf '%q' "${!v}")" ;; esac
    done
    out="$DIR/$(date +%Y%m%d-%H%M%S)-$(basename "${1%.sh}" | tr -c 'A-Za-z0-9\n-' '-')"
    mkdir -p "$out"
    { printf 'RUN=%q\nKIND=%q\nARGS=%q\nVARS=%q\nCOMMIT=%q\nTREES=%q\n' "$(basename "$out")" "$kind" "$(quote "$@")" "$vars" \
        "$(git -C "$ROOT" rev-parse --short HEAD)" "$(git -C "$ROOT" rev-parse HEAD:src HEAD:assets HEAD:tests)"
      cat "$MAC_TOOLS/lock.sh" "$MAC_TOOLS/env.sh" "$MAC_TOOLS/test-there.sh"; beat; } | there
    code=$?
    if [ "$code" = 255 ]; then echo "the connection to $M was lost: the run there has been ended" >&2; return 255; fi
    # Ended while it still waited for its turn, what lies there is the answer of the run before.
    if [ "$($SSH "cat ~/$GAME-work/$TEST/out/run.id 2>/dev/null")" != "$(basename "$out")" ]; then
        rmdir "$out"; echo "NO ANSWER: this run was ended before it began, nothing was tested" >&2
        [ "$code" != 0 ] || code=1
        return $code
    fi
    $SSH "cd ~/$GAME-work/$TEST/out && tar -czf - ." | tar -C "$out" -xzf -
    if [ -s "$out/made.list" ]; then
        $SSH "cd ~/$GAME-work/$TEST/tree && tar -czf - -T ../out/made.list" | tar -C "$ROOT" -xzf - \
            && echo "fetched the $(wc -l < "$out/made.list") files it wrote: $out/made.list" >&2
    fi
    if [ "$kind" = test ] && [ -f "$out/answer.txt" ]; then
        # The log and trx files it names, as they lie here now.
        sed -i "s|@OUT@|artifacts/temp/mac-test/$(basename "$out")|g" "$out/answer.txt"
        cat "$out/answer.txt"
    fi
    return $code
}

set +e
run_there "$@"
exit $?
