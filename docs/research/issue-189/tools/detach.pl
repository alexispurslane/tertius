# Tool code (#189): runs a command detached from the session (double fork, setsid).
use POSIX qw(setsid);
my $pid = fork(); exit 0 if $pid;
setsid();
$pid = fork(); exit 0 if $pid;
open STDIN, '<', '/dev/null'; open STDOUT, '>', '/dev/null'; open STDERR, '>', '/dev/null';
exec @ARGV;
