#!/usr/bin/env bash
# par.sh <file>: each line is the arguments of take.sh, three at a time
xargs -P 3 -L 1 bash $(dirname $0)/take.sh < $1
