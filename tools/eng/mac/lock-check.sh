#!/bin/bash
# The check of lock.sh: whole jobs of made-up projects, each a process of its own, queueing in a temp
# folder. No Mac, nothing outside that folder. From any bash:
#
#   tools/eng/mac/lock-check.sh [<lock.sh>]     default: the one beside this file. Exit 1 when a case fails.
#
# The cases ("other" is another project's job with the copy that holds its lock while it waits, as ours
# did once: hold_and_wait below):
#   old         other and other: they must end up waiting for each other, or this check sees nothing
#   beside-old  ours and other
#   both-new    ours and ours in another project
#   queue       three of ours in one queue, other, and ours in a third project
#   gone        three of ours wait: the caller of one is gone, another's says nothing any more, and both
#               jobs must end; the third's is still there, and it gets its turn
#   dead        three of ours find a lock whose job died, and dead jobs' tickets before theirs in the line;
#               another project's dead lock and ticket stay where they are
#   order       five of ours, two of them another project's, come one after the other: served in that order
#   leaves      this check itself, three times over: a case fails (its jobs crash), it is stopped, it is
#               killed. No process and no folder of it may be left
# In the others but gone a "native compile" runs first, so that everyone is waiting when it ends. Then every job must get
# its turn, never two at once, and keep its lock while it works; while the compile runs no lock of ours
# is there; afterwards no ticket of ours either. Time runs 15 times faster (sleep below).
HERE="$(cd "$(dirname "$0")" && pwd)"
LIMIT=300           # seconds a case may take before it counts as stuck: a full PC needs minutes for what takes seconds

# lock.sh's take_lock as it once was: takes its lock, then waits with it.
hold_and_wait() {
    L="$W/build.lock"
    drop_lock() { if [ "$(cat "$L/pid" 2>/dev/null)" = $$ ]; then rm -rf "$L"; fi; }
    take_lock() {
        local holder why H hp
        until mkdir "$L" 2>/dev/null; do
            holder=$(cat "$L/pid" 2>/dev/null || true)
            if [ -n "$holder" ] && ! kill -0 "$holder" 2>/dev/null; then rm -rf "$L"; continue; fi
            sleep 5
        done
        echo $$ > "$L/pid"
        echo "$1" > "$L/who"
        while :; do
            why=
            for H in "$(dirname "$W")"/*-work/build.lock; do
                if [ ! -d "$H" ] || [ "$H" = "$L" ]; then continue; fi
                hp=$(cat "$H/pid" 2>/dev/null || true)
                if [ -n "$hp" ] && kill -0 "$hp" 2>/dev/null; then why=lock; break; fi
            done
            if [ -z "$why" ] && pgrep -x ilc > /dev/null; then why=ilc; fi
            [ -n "$why" ] || break
            sleep 15
        done
    }
}

# One job, in a process of its own: --job <case folder> <name> <project> <ours|other> <lock.sh> [called]
if [ "$1" = --job ]; then
    C=$2 NAME=$3 W="$2/$4-work" LOCK=$6
    sleep() { command sleep "$(awk "BEGIN { print $1 / 15 }")"; }
    pgrep() { [ -e "$C/ilc" ]; }
    if [ "$5" = other ]; then hold_and_wait; else . "$LOCK"; fi
    watcher=
    trap '[ -z "$watcher" ] || kill "$watcher"; drop_lock' EXIT
    trap 'exit 130' HUP INT TERM
    echo $$ > "$C/$NAME.pid"
    if [ "$7" = called ] && declare -F watch_caller > /dev/null; then CALLER_QUIET=12; watch_caller; fi
    take_lock "$NAME" 2> "$C/$NAME.said"
    mkdir "$C/working" 2>/dev/null || echo "$NAME worked beside $(cat "$C/working/who" 2>/dev/null)" >> "$C/wrong"
    echo "$NAME" > "$C/working/who"
    command sleep 0.4 < /dev/null &
    wait $! || echo "$NAME could not start its work" >> "$C/wrong"
    [ "$(cat "$L/pid" 2>/dev/null)" = $$ ] || echo "$NAME lost its lock while it worked" >> "$C/wrong"
    rm -rf "$C/working"
    drop_lock
    echo "$NAME" >> "$C/done"
    exit 0
fi

LOCK=${1:-$HERE/lock.sh}
[ -f "$LOCK" ] || { echo "no $LOCK" >&2; exit 2; }
ROOT=$(mktemp -d "${TMPDIR:-/tmp}/lock-check.XXXXXX") || exit 2       # (named: without, a Mac's mktemp ignores TMPDIR)

# Everything the cases start is one process group, $CASES, and is ended as one: a job that crashed
# leaves its watcher and its caller's loop behind, which nobody else knows. The guard, a group of its own,
# does it when this script is killed and can't.
CASES=
GUARD=
group_alive() { kill -0 -- "-$1" 2>/dev/null; }
end_group() {
    local i
    group_alive "$1" || return 0
    kill -TERM -- "-$1" 2>/dev/null
    for i in 1 2 3 4 5 6 7 8 9 10; do group_alive "$1" || return 0; sleep 0.2; done
    kill -KILL -- "-$1" 2>/dev/null
}
clean_up() {
    if [ -n "$CASES" ]; then end_group "$CASES"; wait "$CASES"; fi 2>/dev/null
    rm -rf "$ROOT"
    if [ -n "$GUARD" ]; then kill -KILL -- "-$GUARD"; wait "$GUARD"; fi 2>/dev/null
}
trap clean_up EXIT
trap 'exit 130' HUP INT TERM

all_started() {     # <case folder> <how many jobs>
    local s=$SECONDS
    while [ "$(ls "$1"/*.pid 2>/dev/null | wc -l)" -lt "$2" ] && [ $((SECONDS - s)) -lt $LIMIT ]; do sleep 0.1; done
}
no_tickets() {      # <a project's folder>
    [ -z "$(ls "$1/build.queue" 2>/dev/null)" ] || echo "tickets left behind in ${1##*/}: $(ls "$1/build.queue" | tr '\n' ' ')" >> "${1%/*}/wrong"
}
alive() { kill -0 "$(cat "$1" 2>/dev/null)" 2>/dev/null; }

# Jobs with a caller: a pipe to their stdin with a line now and then, as mac.sh's beat.
case_gone() {
    local c="$ROOT/gone" s job
    mkdir -p "$c/a-work"
    touch "$c/ilc" "$c/done"
    # (the job's script comes by stdin too, before the lines, as mac.sh sends one)
    job() { bash -s -- --job "$c" "$1" a ours "$LOCK" called; }
    ( cat "$HERE/lock-check.sh"; while [ ! -e "$c/hangup" ]; do echo; sleep 0.5; done ) | job left &
    ( cat "$HERE/lock-check.sh"; while [ ! -e "$c/hangup" ]; do echo; sleep 0.5; done; while [ ! -e "$c/over" ]; do sleep 0.5; done ) | job silent &
    ( cat "$HERE/lock-check.sh"; while [ ! -e "$c/over" ]; do echo; sleep 0.5; done ) | job here &
    all_started "$c" 3
    sleep 1
    for job in left silent here; do alive "$c/$job.pid" || echo "$job ended while its caller was there" >> "$c/wrong"; done
    touch "$c/hangup"
    s=$SECONDS
    while { alive "$c/left.pid" || alive "$c/silent.pid"; } && [ $((SECONDS - s)) -lt $LIMIT ]; do sleep 0.2; done
    for job in left silent; do ! alive "$c/$job.pid" || echo "$job still waits, for nobody" >> "$c/wrong"; done
    alive "$c/here.pid" || echo "here ended while its caller was there" >> "$c/wrong"
    rm -f "$c/ilc"
    while [ $((SECONDS - s)) -lt $LIMIT ] && alive "$c/here.pid"; do sleep 0.2; done
    touch "$c/over"
    grep -q here "$c/done" || echo "here never got its turn" >> "$c/wrong"
    no_tickets "$c/a-work"
    if [ ! -f "$c/wrong" ]; then echo "ok    gone: done in $((SECONDS - s)) s" > "$c/result"
    else { echo "FAIL  gone:"; sed 's/^/      /' "$c/wrong"; } > "$c/result"; fi
}

# This check started by itself (--nested: only the case "gone") and ended in three ways.
case_leaves() {
    local c="$ROOT/leaves" way pid root group i s=$SECONDS
    mkdir -p "$c"
    { cat "$LOCK"; echo 'take_lock() { kill -KILL $$; }'; } > "$c/crashes.sh"
    for way in fails stopped killed; do
        ( mkdir "$c/$way"
          lock=$LOCK; [ $way != fails ] || lock="$c/crashes.sh"
          TMPDIR="$c/$way" bash "$HERE/lock-check.sh" "$lock" --nested "$c/$way.group" > "$c/$way.said" 2>&1 &
          pid=$!
          # until its three jobs are there
          for i in $(seq 1 $((LIMIT * 5))); do [ "$(ls "$c/$way"/*/gone/*.pid 2>/dev/null | wc -l)" -lt 3 ] && kill -0 $pid 2>/dev/null || break; sleep 0.2; done
          [ -n "$(ls "$c/$way")" ] || echo "$way: its folder isn't where this looks for it" >> "$c/wrong"
          case $way in stopped) kill -TERM $pid ;; killed) kill -KILL $pid ;; esac
          wait $pid
          code=$?
          [ $way != fails ] || [ $code = 1 ] || echo "fails: its jobs crashed and it said $code" >> "$c/wrong"
          group=$(cat "$c/$way.group")
          [ -n "$group" ] || echo "$way: it never began" >> "$c/wrong"
          # (killed: the guard looks once a second)
          [ $way != killed ] || for i in $(seq 1 $((LIMIT * 5))); do group_alive "$group" || [ -n "$(ls "$c/$way")" ] || break; sleep 0.2; done
          ! group_alive "$group" || echo "$way: processes left behind" >> "$c/wrong"
          [ -z "$(ls "$c/$way")" ] || echo "$way: its folder left behind" >> "$c/wrong"
          ! group_alive "$group" || kill -KILL -- "-$group"
        ) 2>/dev/null &
    done
    wait
    if [ ! -f "$c/wrong" ]; then echo "ok    leaves: nothing, in $((SECONDS - s)) s" > "$c/result"
    else { echo "FAIL  leaves:"; sed 's/^/      /' "$c/wrong"; } > "$c/result"; fi
}

# run_case <name> <done|stuck> <job:project:ours|other>...
run_case() {
    local name=$1 want=$2 c="$ROOT/$1" job n=0 got=stuck s=$SECONDS held=
    shift 2
    for job in "$@"; do mkdir -p "$c/$(echo "$job" | cut -d: -f2)-work"; done
    touch "$c/ilc" "$c/done"
    if [ "$name" = dead ]; then
        ( exit 0 ) & local gone=$!
        wait "$gone"
        mkdir "$c/a-work/build.lock" "$c/z-work" "$c/z-work/build.lock"
        echo "$gone" | tee "$c/a-work/build.lock/pid" > "$c/z-work/build.lock/pid"
        # A dead job's ticket, and one nobody touches any more whose pid is somebody else's by now (ours).
        mkdir "$c/a-work/build.queue" "$c/z-work/build.queue"
        touch "$c/a-work/build.queue/1000.$gone" "$c/z-work/build.queue/1000.$gone"
        touch -t 202001010000 "$c/a-work/build.queue/1001.$$" "$c/z-work/build.queue/1001.$$"
    fi
    for job in "$@"; do
        n=$((n + 1))
        bash "$HERE/lock-check.sh" --job "$c" "$(echo "$job" | cut -d: -f1)" "$(echo "$job" | cut -d: -f2)" "$(echo "$job" | cut -d: -f3)" "$LOCK" &
        if [ "$name" = order ]; then        # the next one comes when this one has its ticket, a second later: a ticket's time is in whole seconds
            for _ in $(seq 1 $((LIMIT * 5))); do [ "$(ls "$c"/*-work/build.queue 2>/dev/null | grep -c '\.')" -lt "$n" ] || break; sleep 0.2; done
            sleep 1.1
        fi
    done
    all_started "$c" "$n"
    # Everybody waits for the compile: none of ours may have its lock.
    for _ in 1 2 3 4 5 6; do
        sleep 0.3
        for job in "$@"; do
            case $job in *:ours) [ "$name" = dead ] || [ ! -f "$c/$(echo "$job" | cut -d: -f2)-work/build.lock/pid" ] || held=1 ;; esac
        done
    done
    rm -f "$c/ilc"
    # For "old" ten seconds are plenty: 15 s of its waits is one.
    [ "$want" = done ] || LIMIT=10
    s=$SECONDS
    while [ $((SECONDS - s)) -lt $LIMIT ]; do
        if [ "$(wc -l < "$c/done")" -ge "$n" ]; then got=done; break; fi
        sleep 0.2
    done
    if [ "$got" = stuck ]; then echo "$(wc -l < "$c/done" | tr -d ' ') of $n jobs had their turn; locks still held: $(cat "$c"/*-work/build.lock/who 2>/dev/null | tr '\n' ' ')" > "$c/why"; fi
    [ -z "$held" ] || echo "one of ours held its lock while it waited" >> "$c/wrong"
    if [ "$name" = dead ] && [ ! -f "$c/z-work/build.lock/pid" ]; then echo "another project's lock was taken away" >> "$c/wrong"; fi
    if [ "$name" = dead ] && [ "$(ls "$c/z-work/build.queue" | wc -l)" -ne 2 ]; then echo "another project's tickets were taken away" >> "$c/wrong"; fi
    if [ "$name" = order ] && [ "$(tr '\n' ' ' < "$c/done")" != "$(for job in "$@"; do echo "${job%%:*}"; done | tr '\n' ' ')" ]; then echo "served in the order $(tr '\n' ' ' < "$c/done")" >> "$c/wrong"; fi
    for job in $(printf '%s\n' "$@" | sed -n 's/.*:\(.*\):ours$/\1/p' | sort -u); do no_tickets "$c/$job-work"; done
    if [ "$got" = "$want" ] && [ ! -f "$c/wrong" ]; then echo "ok    $name: $got in $((SECONDS - s)) s" > "$c/result"
    else { echo "FAIL  $name: $got, wanted $want"; cat "$c/why" "$c/wrong" 2>/dev/null | sed 's/^/      /'; } > "$c/result"; fi
}

all_cases() {
    if [ -n "$NOTE" ]; then case_gone; return; fi
    run_case old stuck x:a:other y:b:other &
    run_case beside-old done x:a:ours y:b:other &
    run_case both-new done x:a:ours y:b:ours &
    run_case queue done x1:a:ours x2:a:ours x3:a:ours y:b:other v:c:ours &
    run_case dead done x1:a:ours x2:a:ours x3:a:ours &
    run_case order done x1:a:ours x2:a:ours y1:b:ours x3:a:ours y2:b:ours &
    case_gone &
    case_leaves &
    wait
}

WANT=8
NOTE=
if [ "$2" = --nested ]; then NOTE=$3 WANT=1; fi
set -m              # (each of the two a process group)
all_cases &
CASES=$!
( while kill -0 $$; do sleep 1; done; end_group "$CASES"; rm -rf "$ROOT" ) > /dev/null 2>&1 &
GUARD=$!
set +m
[ -z "$NOTE" ] || echo "$CASES" > "$NOTE"
wait "$CASES"
cat "$ROOT"/*/result
[ "$(cat "$ROOT"/*/result | grep -c '^ok')" = $WANT ]
