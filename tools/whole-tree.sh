# To be sourced. A repository with submodules as one git tree, the submodules' files in their places, for
# what sends or archives a whole working copy: git archive, ls-tree and diff see only a commit's name where
# a submodule lies.
#
#   export GIT_OBJECT_DIRECTORY=$(whole_tree_store <root> <folder>)     once: what is made goes there
#   tree=$(whole_tree <root> <commit>)                                  that commit, each submodule as it names it
#   tree=$(whole_tree <root> now)                                       the files as they are, uncommitted and new
#                                                                       ones too, what is ignored left out
#   git archive $tree ...; git ls-tree -r $tree; git diff $tree1 $tree2
#
# <folder> is the caller's to delete, and belongs where git ignores it. The repositories and their indexes
# are only read. One level of submodules.

whole_tree_store() {
    local root=$1 store=$2 at
    mkdir -p "$store/info" || return 1
    store=$(cd "$store" && { pwd -W 2>/dev/null || pwd; }) || return 1
    # Each repository's objects are found through the list of alternates; none is written to.
    {
        env -u GIT_OBJECT_DIRECTORY git -C "$root" rev-parse --path-format=absolute --git-path objects || return 1
        git -C "$root" ls-files -s | awk -F '\t' '/^160000 / { print $2 }' | while IFS= read -r at; do
            [ -e "$root/$at/.git" ] || { echo "$at is empty: git submodule update --init" >&2; continue; }
            env -u GIT_OBJECT_DIRECTORY git -C "$root/$at" rev-parse --path-format=absolute --git-path objects
        done
    } > "$store/info/alternates" || return 1
    echo "$store"
}

whole_tree() (
    root=$1 what=$2 store=$GIT_OBJECT_DIRECTORY
    [ -n "$store" ] && [ -s "$store/info/alternates" ] || { echo "whole_tree: whole_tree_store first" >&2; exit 1; }
    # <repository> <index file>: its files as they are, as a tree.
    as_it_is() {
        cp -p "$(git -C "$1" rev-parse --path-format=absolute --git-path index)" "$2" || return 1
        GIT_INDEX_FILE=$2 git -C "$1" add -A 2>/dev/null && GIT_INDEX_FILE=$2 git -C "$1" write-tree
    }
    index=$(mktemp "$store/index.XXXXXX") || exit 1
    trap 'rm -f "$index" "$index.sub"' EXIT
    rm -f "$index"      # (git won't read an empty one)
    if [ "$what" = now ]; then
        as_it_is "$root" "$index" > /dev/null || exit 1
    else
        GIT_INDEX_FILE=$index git -C "$root" read-tree "$what" || exit 1
    fi
    export GIT_INDEX_FILE=$index
    list=$(git -C "$root" ls-files -s | awk -F '\t' '/^160000 / { split($1, a, " "); print a[2] " " $2 }') || exit 1
    while read -r commit at; do
        [ -n "$at" ] || continue
        if [ "$what" = now ]; then
            [ -e "$root/$at/.git" ] || { echo "$at is empty: git submodule update --init" >&2; exit 1; }
            tree=$(as_it_is "$root/$at" "$index.sub") || exit 1
        else
            tree=$(git -C "$root" rev-parse --verify -q "$commit^{tree}") ||
                { echo "$at has no commit $commit here: git submodule update --init" >&2; exit 1; }
        fi
        git -C "$root" update-index --force-remove "$at" && git -C "$root" read-tree --prefix="$at/" "$tree" || exit 1
    done <<< "$list"
    git -C "$root" write-tree
)
