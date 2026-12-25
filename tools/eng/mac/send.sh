# Sourced by test.sh, play.sh and a game's own: a worktree's files on the Mac, in its own folder there, $T =
# ~/<game>-work/$TEST, only what changed since the last send. Uses common.sh; the caller sets DIR (the lists
# a send works with, here) and TEST (worktree_there).

# The temp folder of what runs there, outside $T and named by a hash: a .NET pipe is a socket in it, and
# macOS allows a socket's path 103 characters, which a worktree's long name would use up.
TMPNAME="tmp/$(printf '%s' "$TEST" | git hash-object --stdin | cut -c1-8)"

# A script there (stdin) that knows this worktree's folder as $T, its temp folder as $TMP, and the game.
there() {
    { printf 'T="$W/%s"\nTMP="$W/%s"\nGAME=%q\nGAME_VAR=%q\nPROJECT=%q\nDRIVE=%q\n' \
        "$TEST" "$TMPNAME" "$GAME" "$GAME_VAR" "$(game_env PROJECT)" "$(game_env DRIVE)"; cat; } | remote
}

# This worktree's run there (its pid in $T/run.pid) ended, and waited for.
stop_run() {
    there <<'EOF'
p=$(cat "$T/run.pid" 2>/dev/null)
if [ -z "$p" ] || ! kill -0 "$p" 2>/dev/null; then echo "no run of this worktree there"; exit 0; fi
kill -TERM "$p"
for i in $(seq 1 30); do kill -0 "$p" 2>/dev/null || { echo "stopped"; exit 0; }; sleep 0.5; done
echo "pid $p has not ended yet"; exit 1
EOF
}

# $TREE_SENT (a commit, or `now`: the files as they are, uncommitted changes too; HEAD when not set), the
# engine's files in it (a submodule: tools/whole-tree.sh), as $T/tree: all of it the first time, then
# the files whose blob changed. $T/tree.list (git ls-tree's lines) says what is there; what a test or
# an import wrote or added there since is sent again or removed, so the tree there is always that one.
# git archive gives the files themselves (Git LFS's too, those this PC has), with LF ends as in a
# clone on the Mac.
send_tree() {
    local tree sent
    mkdir -p "$DIR"
    source "$MAC_TOOLS/../../whole-tree.sh" || return 1
    rm -rf "$DIR/objects"
    local -x GIT_OBJECT_DIRECTORY
    GIT_OBJECT_DIRECTORY=$(whole_tree_store "$ROOT" "$DIR/objects") || return 1
    sent=$(whole_tree "$ROOT" "${TREE_SENT:-HEAD}") || { echo "git could not say what is in $ROOT" >&2; return 1; }
    { printf 'FROM=%q\n' "$ROOT"; cat <<'EOF'
mkdir -p "$T/tree"
from=$(cat "$T/from" 2>/dev/null || echo "$FROM")
if [ "$from" != "$FROM" ]; then echo "$T belongs to $from: give this worktree another name with MAC_DEV=<name>" >&2; exit 2; fi
pid=$(cat "$T/run.pid" 2>/dev/null)
if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then echo "a run of this worktree is going on there already (eng/mac/mac.sh $(basename "$T" | cut -d- -f1) stop ends it)" >&2; exit 2; fi
echo "$FROM" > "$T/from"
cd "$T/tree" || exit 2
: > "$T/tree.touched"
if [ -s "$T/tree.list" ]; then
    find . \( -path ./artifacts -o -name .DS_Store \) -prune -o -type f -newer "$T/tree.list" -print | sed 's|^\./||' > "$T/tree.touched"
    while IFS= read -r f; do rm -f "$f"; done < "$T/tree.touched"
    awk -F '\t' 'FILENAME == ARGV[1] { touched[$0] = 1; next } !($2 in touched)' "$T/tree.touched" "$T/tree.list"
fi
EOF
    } | there > "$DIR/there" || return 2
    (
        export LC_ALL=C
        cd "$DIR" || exit 1
        git -C "$ROOT" -c core.quotepath=false ls-tree -r "$sent" | sort > list
        sort -o there there
        comm -12 there list > kept
        comm -13 there list > changed
        comm -23 <(cut -f2 there | sort) <(cut -f2 list | sort) > gone
    ) || return 1
    if [ -s "$DIR/changed" ] || [ -s "$DIR/gone" ]; then
        # What is about to change is off the list until it has arrived, so that the next send makes
        # up for one cut short.
        { echo 'cd "$T/tree" || exit 1'; echo 'cat > "$T/tree.list" <<"=end="'; cat "$DIR/kept"; echo '=end='
          echo 'while IFS= read -r f; do rm -f "$f"; done <<"=end="'; cat "$DIR/gone"; echo '=end='; } | there || return 1
    fi
    if [ -s "$DIR/changed" ]; then
        # A git tree of the changed files alone, with every .gitattributes (git archive reads them there).
        tree=$(
            cd "$ROOT" && rm -f "$DIR/index" && export GIT_INDEX_FILE="$DIR/index"
            { cat "$DIR/changed"; grep -E $'\t(.*/)?\\.gitattributes$' "$DIR/list"; } | git update-index --index-info && git write-tree
        ) || return 1
        git -C "$ROOT" -c core.autocrlf=false archive --format=tar "$tree" | $SSH "tar -C ~/$GAME-work/$TEST/tree -xmf -"
        [ "${PIPESTATUS[*]}" = "0 0" ] || { echo "sending the files to $M failed" >&2; return 1; }
    fi
    # tree.id: what the tree is, for the import and the builds that need not run again.
    { echo 'cat > "$T/tree.list" <<"=end="'; cat "$DIR/list"; echo '=end='; echo "echo $(git hash-object "$DIR/list") > \"\$T/tree.id\""; } | there || return 1
    echo "sent ${sent:0:9} to $M:$GAME-work/$TEST: $(wc -l < "$DIR/changed") files, $(wc -l < "$DIR/gone") removed ($SECONDS s)" >&2
}
