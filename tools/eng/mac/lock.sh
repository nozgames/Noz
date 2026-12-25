# Functions for a script on the Mac (sent by a game's mac.sh before a publish, a test run or a bake; W is the
# work folder): take_lock "<what this is>", drop_lock, watch_caller. Checked by lock-check.sh.
#
# One heavy job of a game at a time on this Mac: $W/build.lock, a folder with the holder's pid and what
# it is, taken over when its holder is gone. Other projects work there too (shared disk and memory, a
# native AOT compile takes several GB), each with its own ~/<project>-work/build.lock: a job also waits
# while one of those names a live process, or any native AOT compiler (ilc) runs.
#
# In the order they came: a waiting job has a ticket, $W/build.queue/<when it came, epoch s>.<its pid>, and
# takes the lock only when no earlier one waits. It touches its ticket at every look: one whose job is gone, or
# that nobody touched for a minute, counts for nothing. A project with a copy of this file is in the same line
# (all ~/<project>-work/build.queue are read); one without still comes in whenever it finds the Mac free.
#
# A job never waits while it holds the lock. It looks at the others first, takes ours, and looks again:
# if one came in between it lets ours go and starts over. Another project's job may hold its lock while
# it waits for ours (this file's own did once: two jobs then waited for each other for good), so ours must not be there for it to see. The wait is of random length: two projects
# that both step back don't come back in step.
#
# Read only outside $W: other projects' locks and processes are never taken, removed or stopped.
L="$W/build.lock"
TICKET=
take_lock() {
    local why said=
    TICKET="$W/build.queue/$(date +%s).$$"
    while :; do
        { mkdir -p "$W/build.queue" && touch "$TICKET"; } 2>/dev/null || true      # (a Mac that slept: another may have cleared it away)
        why=$(others_work)
        [ -n "$why" ] || why=$(ahead_in_line)
        if [ -z "$why" ]; then
            if mkdir "$L" 2>/dev/null; then
                echo "$1 since $(date +%H:%M:%S)" > "$L/who"
                echo $$ > "$L/pid"
                # Ours can be seen from here on: of two jobs that take theirs at once, one at least sees the other's.
                why=$(others_work)
                if [ -z "$why" ]; then rm -f "$TICKET"; return 0; fi
                rm -rf "$L"         # (not the ticket: its place in the line stays)
            elif clear_dead_lock; then
                continue
            else
                why="waiting for another job of this game there: $(cat "$L/who" 2>/dev/null || true)"
            fi
        fi
        [ "$why" = "$said" ] || echo "$why" >&2
        said=$why
        sleep $((2 + RANDOM % 4)).$((RANDOM % 10))
    done
}
drop_lock() {
    if [ -n "$TICKET" ]; then rm -f "$TICKET"; fi
    if [ "$(cat "$L/pid" 2>/dev/null)" = $$ ]; then rm -rf "$L"; fi
}

# Who came before us and still waits, in words; nothing when we are first. Of our own project the tickets of
# jobs that are gone are cleared away.
ahead_in_line() {
    local t name came pid mine=${TICKET##*/} n=0
    for t in "$(dirname "$W")"/*-work/build.queue/*.*; do
        name=${t##*/} came=${t##*/}
        came=${came%%.*} pid=${name##*.}
        case "$came$pid" in ''|*[!0-9]*) continue ;; esac       # (no ticket; also the pattern itself, when there is none)
        if [ "$came" -gt "${mine%%.*}" ] || { [ "$came" -eq "${mine%%.*}" ] && [ "$pid" -ge $$ ]; }; then continue; fi
        if ! kill -0 "$pid" 2>/dev/null || [ -n "$(find "$t" -maxdepth 0 -mmin +1 2>/dev/null)" ]; then
            if [ "${t%/*}" = "$W/build.queue" ]; then rm -f "$t"; fi
            continue
        fi
        n=$((n + 1))
    done
    if [ $n -gt 0 ]; then echo "waiting in line, $n before this; at work: $(cat "$L/who" 2>/dev/null || echo "nobody yet")"; fi
    return 0
}

# Ends this script (SIGTERM, for its traps) when nobody waits for it any more: its stdin carries a line
# a second for as long as the mac.sh that started it lives (beat, mac.sh), and they stop when that was
# stopped, its PC went to sleep or the connection was lost. The rest of stdin is read here, so the script
# must be in one piece, { ... exit; }, for bash to have all of it. $watcher is to be killed at the end.
watch_caller() {
    exec 9<&0       # (9 stays open: macOS' bash, 3.2, whose script came by stdin, aborts at the next "<" once it is closed)
    ( while IFS= read -r -t "${CALLER_QUIET:-60}" -u 9 _; do :; done; kill -TERM $$ ) > /dev/null 2>&1 3>&- &
    watcher=$!
}

# What of the other projects' work we wait for, in words; nothing when there is none.
others_work() {
    local H hp
    for H in "$(dirname "$W")"/*-work/build.lock; do
        if [ ! -d "$H" ] || [ "$H" = "$L" ]; then continue; fi
        hp=$(cat "$H/pid" 2>/dev/null || true)
        if [ -n "$hp" ] && kill -0 "$hp" 2>/dev/null; then
            echo "waiting: another project's build lock: $(cat "$H/who" 2>/dev/null || true)"
            return 0
        fi
    done
    if pgrep -x ilc > /dev/null; then echo "waiting: a native AOT compile (ilc) running"; fi
    return 0
}

# Is our lock a dead job's: its pid is gone, or it never got one. The pid is read again at the end: a
# job that just finished took its lock away itself, and what is there now may be the next one's.
lock_is_dead() {
    local pid
    pid=$(cat "$L/pid" 2>/dev/null || true)
    if [ -n "$pid" ]; then
        if kill -0 "$pid" 2>/dev/null; then return 1; fi
    elif [ -z "$(find "$L" -maxdepth 0 -mmin +1 2>/dev/null)" ]; then
        return 1
    fi
    [ "$(cat "$L/pid" 2>/dev/null || true)" = "$pid" ]
}

# Takes a dead job's lock away: true when it is gone. One job at a time ($L.clear), or the slower of
# two would take away the lock the faster one has just made.
clear_dead_lock() {
    lock_is_dead || return 1
    if ! mkdir "$L.clear" 2>/dev/null; then
        if [ -n "$(find "$L.clear" -maxdepth 0 -mmin +1 2>/dev/null)" ]; then rmdir "$L.clear" 2>/dev/null || true; fi
        return 1
    fi
    if lock_is_dead; then rm -rf "$L"; fi
    rmdir "$L.clear" 2>/dev/null || true
    [ ! -d "$L" ]
}
