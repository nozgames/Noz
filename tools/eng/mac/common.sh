# Sourced by a game's eng/mac/mac.sh, after ROOT=<the game's root>: what the scripts beside this one need of the game
# and its Mac, from eng/game.env (README.md). From any bash; nothing is started.
#   GAME, GAME_VAR   the game's NAME in small letters and in capitals: ~/$GAME-work there, ${GAME_VAR}_MAC here
#   M, SSH           the Mac and how it is asked
#   remote           a script there (stdin), which knows the work folder as $W (a game's own may add to it)
#   quote, beat      arguments for a shell there; the line a second that says somebody still waits
MAC_TOOLS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
game_env() { sed -n "s/^$1=//p" "$ROOT/eng/game.env" | tr -d '\r' | head -1; }
GAME=$(game_env NAME | tr 'A-Z' 'a-z')
GAME_VAR=$(echo "$GAME" | tr 'a-z' 'A-Z')
[ -n "$GAME" ] || { echo "$ROOT/eng/game.env has no NAME=" >&2; exit 2; }
M="${GAME_VAR}_MAC"
M=${!M:-$(game_env MAC)}
[ -n "$M" ] || { echo "Which Mac? user@address in ${GAME_VAR}_MAC, or as MAC= in eng/game.env" >&2; exit 2; }
SSH="ssh -o BatchMode=yes -o ConnectTimeout=10 $M"

remote() { { echo "W=\$HOME/$GAME-work"; cat; } | $SSH bash -s; }

# The arguments for the Mac's shell, each quoted.
quote() { local s= a; for a in "$@"; do s="$s $(printf '%q' "$a")"; done; echo "$s"; }

# A line a second for as long as mac.sh lives, sent after a script that waits in line there: when they stop it ends
# (watch_caller, lock.sh), so nothing is left there by a call that was stopped, a PC that went to sleep or a lost
# connection.
beat() { while kill -0 $$ 2>/dev/null && echo; do sleep 1; done 2>/dev/null; }

# <kind>: this worktree's folder there for a kind of work, <kind>-<worktree>, or by MAC_DEV's name.
worktree_there() { echo "$1-${MAC_DEV:-$(basename "$ROOT" | tr 'A-Z' 'a-z' | tr -c 'a-z0-9\n' '-')}"; }
