# ClankForth as an ESP-IDF component (an ESP32-P4: RISC-V, 32-bit pointers, 64-bit cells). A project names this
# folder's parent in EXTRA_COMPONENT_DIRS and its main REQUIRES clankforth - esp-idf/example is one.
#
# What is in: the language, objects, the stack checker, actors, nodes (threads: FreeRTOS's, through pthread), the
# worker pool, the system vocabulary (files: whatever filesystem the project mounts), the net vocabulary (lwIP's
# sockets and the timers, its loop poll's), the tool's prompt.
# serial-open is a UART of the chip's (port.c). What a chip has none of: as-nodes (processes), terminal-open,
# program-open - port.c answers for them.
# OpenSSL, zlib, SQLite, the c vocabulary and mimalloc are left out, as by their options =OFF.
# espnow-open (espnow.c: the chip's own Wi-Fi radio, ESP-NOW) is in where the chip has Wi-Fi - CLANKFORTH_ESPNOW. An
# ESP32-P4 has none of its own: there it is OFF unless the project brings esp_wifi_remote and an ESP-NOW that goes
# through it to the board's radio chip (`idf.py -D CLANKFORTH_ESPNOW=ON`); OFF, the word says the build has none.
#
# The libraries built in (basis/'s): CLANKFORTH_BASIS, the small ones by default - the web stack, jsondb and sql are
# half a megabyte of text a board's program doesn't load (and crypto, zip, sqlite, azure need what is left out).
# `idf.py -D CLANKFORTH_BASIS=all` builds every one in; a list (-D "CLANKFORTH_BASIS=json;http;html;...") those.
#
# What a chip's memory sets (docs/small-devices.md): the messages kept for `.recent` (32, their senders 64), the
# tasks kept between handlers (4: a task's stacks are 11 KB), how deep JSON is written (64 lists inside each other:
# each is a call on the thread's C stack).
set(clankforth_root "${CMAKE_CURRENT_LIST_DIR}/../../..")
set(CLANKFORTH_BASIS "tester;base64;checksums;json;calendar;logging;supervisor;sharing;protobuf;urls;money;xml"
    CACHE STRING "the libraries built in (basis/'s top folders); all: every one")
set(clankforth_sources_c "${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c")
if(IDF_TARGET STREQUAL "esp32p4" OR IDF_TARGET STREQUAL "esp32h2" OR IDF_TARGET STREQUAL "esp32h4")
    set(clankforth_espnow_default OFF)   # (no Wi-Fi radio of the chip's own)
else()
    set(clankforth_espnow_default ON)
endif()
option(CLANKFORTH_ESPNOW "espnow-open: ESP-NOW on the chip's Wi-Fi radio" ${clankforth_espnow_default})
set(clankforth_radio_sources "")
if(CLANKFORTH_ESPNOW)
    set(clankforth_radio_sources "espnow.c")
endif()
# (required whether it is in or not: what a component requires is asked before a -D option is known)
set(clankforth_radio_requires esp_wifi esp_event esp_netif)

idf_component_register(
    SRCS "${clankforth_root}/src/forth.c" "${clankforth_root}/src/objects.c" "${clankforth_root}/src/effects.c"
         "${clankforth_root}/src/actors.c" "${clankforth_root}/src/native.c" "${clankforth_root}/src/nodes.c"
         "${clankforth_root}/src/jobs.c" "${clankforth_root}/src/system.c" "${clankforth_root}/src/tool.c" "${clankforth_root}/src/net.c"
         "port.c" ${clankforth_radio_sources} "${clankforth_sources_c}"
    INCLUDE_DIRS "${clankforth_root}/src"
    REQUIRES pthread lwip esp_driver_uart ${clankforth_radio_requires})

if(NOT CMAKE_BUILD_EARLY_EXPANSION)   # (the first pass only asks what the component requires: nothing is written)
    include("${clankforth_root}/cmake/embed.cmake")
    if(CLANKFORTH_BASIS STREQUAL "all")
        clankforth_embed("${clankforth_sources_c}" "${clankforth_root}/core" "${clankforth_root}/basis")
    else()
        clankforth_embed("${clankforth_sources_c}" "${clankforth_root}/core" "${clankforth_root}/basis" ${CLANKFORTH_BASIS})
    endif()
    target_compile_definitions(${COMPONENT_LIB} PRIVATE FORTH_RECENT_MAX=32 FORTH_SAID_SLOTS_LOG2=6 FORTH_TASKS_KEPT=4
                               FORTH_JSON_WRITE_DEPTH_MAX=64)
    if(CLANKFORTH_ESPNOW)
        target_compile_definitions(${COMPONENT_LIB} PRIVATE FORTH_ESPNOW=1)
    endif()
    target_compile_options(${COMPONENT_LIB} PRIVATE -Wall -Wextra -Wno-unused-parameter)
    if(CLANKFORTH_WERROR)   # (this repo's CI: idf.py -D CLANKFORTH_WERROR=ON)
        target_compile_options(${COMPONENT_LIB} PRIVATE -Werror)
    endif()
endif()
