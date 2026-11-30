#!/usr/bin/env bash
# Tool code of #73: commits the files of an export tree on top of a base as a research branch, by git plumbing, so that
# the worktree's checkout and index stay as they are. No hook runs.
# usage: commit-research.sh <export tree> <base> <branch> <message file> <path>...
set -euo pipefail
tree=$1 base=$2 branch=$3 message=$4; shift 4
export GIT_INDEX_FILE=$(mktemp -u)
git read-tree "$base"
for f in "$@"; do git update-index --add --cacheinfo "100644,$(git hash-object -w "$tree/$f"),$f"; done
commit=$(git commit-tree "$(git write-tree)" -p "$base" < "$message")
rm -f "$GIT_INDEX_FILE"
git update-ref "refs/heads/$branch" "$commit"
git log --oneline -1 "$branch"
git diff --stat "$base" "$branch"
