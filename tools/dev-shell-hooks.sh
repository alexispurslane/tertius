#!/usr/bin/env bash
# Tool code. The dev shell runs this at its start (flake.nix, shellHook) to point git at the repository's hooks
# (.githooks/) in the worktree that holds the current directory.
#
# A worktree owns its hooks path. The script gives the worktree the value .githooks only when the worktree has no value
# of its own, so a research or export tree that turned its hooks off keeps them off, and the start of a dev shell in
# one worktree changes no other worktree. Where the worktrees have their own configuration (extensions.worktreeConfig,
# as in the Tertius repository), the script never writes the file that they share. A build checkout that entered the
# dev shell once therefore keeps its hooks whatever a plain `git config core.hooksPath` writes into the shared file
# later. A worktree that has no value of its own gets .githooks at its next dev shell, also when the shared file turns
# the hooks off: only a worktree's own value turns its hooks off.
#
# To turn the hooks off in one worktree:   git config --worktree core.hooksPath /dev/null
# To turn them on again:                   git config --worktree core.hooksPath .githooks
# Never write core.hooksPath without --worktree: that writes the shared file (#105).
set -euo pipefail

git rev-parse --git-dir > /dev/null 2>&1 || exit 0

# The file that holds this worktree's value: its own file where worktrees have one, and the repository's file where
# they do not. Without the extension, git refuses --worktree in a repository with several worktrees, and one file holds
# the only value. The read ignores the user's and the system's configuration: only the repository's value counts.
if [[ "$(git config --bool --get extensions.worktreeConfig 2> /dev/null || true)" == "true" ]]; then
    file=--worktree
else
    file=--local
fi

# Set the value only when the file holds none, so that a value that someone chose stays. A write that fails ends the
# script with git's error. It never goes to another file.
if ! git config "$file" --get core.hooksPath > /dev/null; then
    git config "$file" core.hooksPath .githooks
fi
