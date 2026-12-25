#!/bin/bash
# Run ON the Mac, from the tree mac.sh play sent, by the ssh that game_start on=mac keeps open
# (tools/drive, MacGame.cs): one game, in the foreground of that connection. Its output is
# the connection's; when the connection ends, for whatever reason, so does the game.
#   play-there.sh <this worktree's folder there> <the games' temp folder> <Debug|Release> <game args...>
T=$1 TMP=$2 CONFIG=$3
shift 3
W=$(dirname "$T")
source "$(dirname "$0")/env.sh"
work_env "$TMP"
cd "$T/tree" || exit 2
PROJECT=$(sed -n 's/^PROJECT=//p' eng/game.env | tr -d '\r' | head -1)
child=
end() {
    # Only this game's own process group.
    if [ -n "$child" ] && kill -0 -- "-$child" 2>/dev/null; then
        kill -TERM -- "-$child" 2>/dev/null; sleep 1; kill -KILL -- "-$child" 2>/dev/null
    fi
}
trap end EXIT
trap 'exit 130' HUP INT TERM
set -m
dotnet run --no-build --no-launch-profile --project "$PROJECT" -c "$CONFIG" -- "$@" < /dev/null &
child=$!
set +m
while kill -0 "$child" 2>/dev/null; do
    [ "$(ps -o ppid= -p $$ | tr -d ' ')" != 1 ] || exit 130
    sleep 0.25
done
wait "$child"
code=$?
child=
exit $code
