#!/bin/sh
# Times each benchmark case: bench/run.sh [path/to/clankforth] - by default build-release's, else build's.
# (POSIX sh and awk only: MSYS2's shell has them, not always bc.)
dir=$(dirname "$0")
tool=$1
if [ -z "$tool" ]; then
    for t in "$dir/../build-release/clankforth" "$dir/../build/clankforth" build-release/clankforth build/clankforth; do
        if [ -x "$t" ] || [ -x "$t.exe" ]; then tool=$t; break; fi
    done
fi
[ -n "$tool" ] || { echo "bench/run.sh: no clankforth found - give its path" >&2; exit 1; }
for case in "30 fib drop" "50000000 sum-loop drop" "300000 collatz" "5000000 locals-loop" "5000000 tuples" "300000 lists"; do
    start=$(date +%s.%N)
    echo "$case bye" | "$tool" "$dir/bench.fs" -i >/dev/null
    end=$(date +%s.%N)
    awk -v c="$case" -v s="$start" -v e="$end" 'BEGIN { printf "%-24s %.2fs\n", c, e - s }'
done
