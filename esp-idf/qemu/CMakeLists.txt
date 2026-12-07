# ClankForth's suites run under ESP-IDF on an emulated ESP32 (Espressif's QEMU, 4 MB of PSRAM): esp-idf/qemu/run.sh.
# The chip emulated is Xtensa's, not the P4's RISC-V - QEMU has no P4, and its RISC-V chip (an ESP32-C3) has no
# room for the actors: what this shows is ClankForth on ESP-IDF's C library, threads, heap and lwIP.
cmake_minimum_required(VERSION 3.16)
set(EXTRA_COMPONENT_DIRS "${CMAKE_CURRENT_LIST_DIR}/../components")
include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(clankforth-qemu)
