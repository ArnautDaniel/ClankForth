#!/bin/sh
# Builds esp-idf/qemu and runs it on an emulated ESP32; prints what the suites said. Needs ESP-IDF's environment
# (. $IDF_PATH/export.sh) with the esp32 target's tools and QEMU:
#   $IDF_PATH/install.sh esp32 && python $IDF_PATH/tools/idf_tools.py install qemu-xtensa
# Usage: esp-idf/qemu/run.sh [build-folder] [seconds]     (the build folder: esp-idf/qemu/build unless given)
set -e
here=$(cd "$(dirname "$0")" && pwd)
build=${1:-$here/build}
seconds=${2:-600}
uart_port=${CLANKFORTH_QEMU_UART_PORT:-45871}
idf.py -C "$here" -B "$build" -D SDKCONFIG="$build/sdkconfig" build > "$build.log" 2>&1 || { tail -30 "$build.log"; exit 1; }
(cd "$build" && esptool.py --chip esp32 merge_bin -o flash.bin --fill-flash-size 4MB @flash_args > /dev/null)
# (the chip's UART 1 is a TCP port of QEMU's here: echo.py connects to it and sends back what it is sent)
python3 "$here/echo.py" "$uart_port" &
timeout "$seconds" qemu-system-xtensa -nographic -machine esp32 -m 4M -no-reboot \
    -serial mon:stdio -serial "tcp:127.0.0.1:$uart_port,server=on,wait=off" \
    -drive "file=$build/flash.bin,if=mtd,format=raw" > "$build/run.log" 2>&1 < /dev/null || true
kill $! 2> /dev/null || true
sed -n '/^=== /,$p' "$build/run.log"
grep -q '^=== done' "$build/run.log"
