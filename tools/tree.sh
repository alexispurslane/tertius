# Tool code, sourced by tools/demo-timing.sh, tools/gpu-trace.sh and tools/test-all.sh (#62): the tree that a tool
# builds and times or tests. Each tool works in the git top level of the caller's directory. A copy of the repository in
# an untracked or ignored folder, such as a `git archive` export of main inside a worktree, has no repository of its
# own, so git names the enclosing tree as its top level, and the tool would build and time that tree in silence.

# tree_root: prints the git top level of the caller's directory. It fails with a message when a Tertius.slnx lies in the
# caller's directory or in a folder between it and that top level: then the caller stands in a nested copy that git does
# not own.
tree_root() {
  local top dir
  top=$(git rev-parse --show-toplevel) || return 1
  dir=$(pwd -P)
  while [[ "$dir" != "$top" && "$dir" != / ]]; do
    if [[ -e "$dir/Tertius.slnx" ]]; then
      {
        echo "$dir holds a copy of the repository, but git names $top as the top level here,"
        echo "so this tool would build and time or test $top instead of the copy."
        echo "Give the copy a repository of its own (git init, git add -A, git commit) or run the tool in $top."
      } >&2
      return 1
    fi
    dir=$(dirname "$dir")
  done
  printf '%s\n' "$top"
}

# tree_line <root>: prints one line that names the tree: its path, its commit and whether it has changes that no commit
# holds. It also sets tree_commit to that commit and tree_uncommitted to true or false, for a record of the run. It fails
# with a message when the tree has no commit, because then no record can name one.
tree_line() {
  tree_commit=$(git -C "$1" rev-parse --verify -q HEAD) || {
    echo "$1 has no commit. Commit the tree (git add -A, git commit) before the run." >&2
    return 1
  }
  tree_uncommitted=false
  [[ -z "$(git -C "$1" status --porcelain)" ]] || tree_uncommitted=true
  local changes=""
  [[ "$tree_uncommitted" == false ]] || changes=", with uncommitted changes"
  printf 'Tree: %s at commit %s%s\n' "$1" "$tree_commit" "$changes"
}
