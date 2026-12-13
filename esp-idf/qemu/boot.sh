#!/bin/sh
# esp-idf/example as a board starts it, on an emulated ESP32: its flash's files mounted, /files/main.fs run, then
# its prompt - lines typed to it and what it says read back. (The example is an ESP32-P4's; there is no emulator of
# that chip: this is its main.c and its files built for the ESP32 QEMU does emulate - esp-idf/qemu/boot.defaults.)
# Needs what run.sh needs. Usage: esp-idf/qemu/boot.sh [build-folder] [seconds]
set -e
here=$(cd "$(dirname "$0")" && pwd)
example=$here/../example
build=${1:-$here/build-boot}
seconds=${2:-120}
mkdir -p "$build"
idf.py -C "$example" -B "$build" -D SDKCONFIG="$build/sdkconfig" -D IDF_TARGET=esp32 \
    -D SDKCONFIG_DEFAULTS="$example/sdkconfig.defaults;$here/boot.defaults" build > "$build.log" 2>&1 \
    || { tail -30 "$build.log"; exit 1; }
(cd "$build" && esptool.py --chip esp32 merge_bin -o flash.bin --fill-flash-size 16MB @flash_args > /dev/null)
# (typed once the prompt is there: the lines a board's first minutes would see)
{
    sleep "${CLANKFORTH_BOOT_WAIT:-30}"
    printf '1 2 +x\010\n'; sleep 2      # (a key too many, taken back: backspace)
    printf '.s drop\n'; sleep 2
    printf 'USING: system ;  s" /files/main.fs" file-exists? .\n'; sleep 2
    printf 'message ping ( -- )  behaviour b  on ping ( -- ) ." pinged" cr ;  end-behaviour\n'; sleep 2
    printf 'b -1 s" room" spawn attach\n'; sleep 2
    printf 'self send ping  deliver\n'; sleep 2
    printf 'detach\n'; sleep 3
} | timeout "$seconds" qemu-system-xtensa -nographic -machine esp32 -m 4M -no-reboot -monitor none -serial stdio \
    -drive "file=$build/flash.bin,if=mtd,format=raw" > "$build/run.log" 2>&1 || true
sed -n '/ClankForth /,$p' "$build/run.log"
# what was typed was shown as it came (the console's own echo) after the prompt, the key taken back with it; main.fs
# ran, each line was answered ok on a line of its own, the prompt said its actor and its stack, a file of the flash
# was found, an actor was spawned, attached to and messaged
grep -aq 'on the chip - /files/main.fs' "$build/run.log" && grep -aq '^root#[0-9]* <0> 1 2 +x' "$build/run.log" \
    && grep -aq '^room#[0-9]* <0> detach' "$build/run.log" && grep -aq '^ok' "$build/run.log" \
    && grep -aq '^root#[0-9]* <1> 3' "$build/run.log" \
    && grep -aq '^-1 ' "$build/run.log" && grep -aq 'pinged' "$build/run.log"
