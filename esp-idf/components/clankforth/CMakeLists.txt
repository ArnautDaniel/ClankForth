# ClankForth as an ESP-IDF component (an ESP32-P4: RISC-V, 32-bit pointers, 64-bit cells). A project names this
# folder's parent in EXTRA_COMPONENT_DIRS and its main REQUIRES clankforth - esp-idf/example is one.
#
# What is in: the language, objects, the stack checker, actors, nodes (threads: FreeRTOS's, through pthread), the
# worker pool, the system vocabulary (files: whatever filesystem the project mounts), the tool's prompt.
# What is not yet: net and devices (sockets, timers on the event loop, serial ports - an event loop over lwIP is
# to be written) and as-nodes (processes: a chip has none). port.c answers for them.
# OpenSSL, zlib, SQLite, the c vocabulary and mimalloc are left out, as by their options =OFF.
set(clankforth_root "${CMAKE_CURRENT_LIST_DIR}/../../..")
set(clankforth_sources_c "${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c")

idf_component_register(
    SRCS "${clankforth_root}/src/forth.c" "${clankforth_root}/src/objects.c" "${clankforth_root}/src/effects.c"
         "${clankforth_root}/src/actors.c" "${clankforth_root}/src/native.c" "${clankforth_root}/src/nodes.c"
         "${clankforth_root}/src/jobs.c" "${clankforth_root}/src/system.c" "${clankforth_root}/src/tool.c"
         "port.c" "${clankforth_sources_c}"
    INCLUDE_DIRS "${clankforth_root}/src"
    REQUIRES pthread)

if(NOT CMAKE_BUILD_EARLY_EXPANSION)   # (the first pass only asks what the component requires: nothing is written)
    include("${clankforth_root}/cmake/embed.cmake")
    clankforth_embed("${clankforth_sources_c}" "${clankforth_root}/core" "${clankforth_root}/basis")
    target_compile_options(${COMPONENT_LIB} PRIVATE -Wall -Wextra -Wno-unused-parameter)
    if(CLANKFORTH_WERROR)   # (this repo's CI: idf.py -D CLANKFORTH_WERROR=ON)
        target_compile_options(${COMPONENT_LIB} PRIVATE -Werror)
    endif()
endif()
