#!/usr/bin/env bash
# Tool code. The dev shell runs this at its start (flake.nix, shellHook) to point git at the repository's hooks
# (.githooks/) in the worktree that holds the current directory.
#
# A worktree owns its hooks path. The script gives the worktree the value .githooks only when the worktree has no value
# of its own, so a research or export tree that turned its hooks off keeps them off, and the start of a dev shell in
# one worktree changes no other worktree. Where the worktrees have their own configuration (extensions.worktreeConfig,
# as in the Tertius repository), the script never writes the file that they share. A build checkout that entered the
# dev shell once therefore keeps its hooks whatever a plain `git config core.hooksPath` writes into the shared file
# later.
#
# To turn the hooks off in one worktree:   git config --worktree core.hooksPath /dev/null
# To turn them on again:                   git config --worktree core.hooksPath .githooks
# Never write core.hooksPath without --worktree: that writes the shared file (#105).
set -euo pipefail

git rev-parse --git-dir > /dev/null 2>&1 || exit 0

# The worktree's own value. In a repository with one worktree and without the extension, git reads and writes the
# repository's one file here.
if git config --worktree --get core.hooksPath > /dev/null 2>&1; then
    exit 0
fi
if git config --worktree core.hooksPath .githooks 2> /dev/null; then
    exit 0
fi

# Several worktrees without their own configuration: git refuses --worktree, and one file holds the only value. Set it
# only when nothing is set, so that a value that someone chose stays.
if ! git config --get core.hooksPath > /dev/null; then
    git config core.hooksPath .githooks
fi
