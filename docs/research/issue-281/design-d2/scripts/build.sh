# build.sh <tree> <tag>: Checked build of the Rendering tests in <tree>, log in 281D2/logs/build-<tag>.log.
O=/tmp/claude-1000/-home-alexis--t3-worktrees-tertius-t3-79bae27f-e9dde9ea07f5a464/5369ec58-fe9a-43ba-b4b7-9915865e9603/scratchpad/281D2
cd $1 && dotnet build tests/Tertius.Rendering.Tests -c Checked -v quiet -nologo -clp:ErrorsOnly > $O/logs/build-$2.log 2>&1; echo "exit $?" >> $O/logs/build-$2.log
