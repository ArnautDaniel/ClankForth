cmake_minimum_required(VERSION 3.20)
# the version is forth.h's (CLANKFORTH_VERSION_*), read from there so the two can't differ
file(STRINGS "${CMAKE_CURRENT_LIST_DIR}/src/forth.h" CLANKFORTH_VERSION_LINES
     REGEX "^#define CLANKFORTH_VERSION_(MAJOR|MINOR|PATCH) ")
foreach(line ${CLANKFORTH_VERSION_LINES})
    if(line MATCHES "^#define CLANKFORTH_VERSION_([A-Z]+) ([0-9]+)")
        set(CLANKFORTH_VERSION_${CMAKE_MATCH_1} ${CMAKE_MATCH_2})
    endif()
endforeach()
project(clankforth
        VERSION ${CLANKFORTH_VERSION_MAJOR}.${CLANKFORTH_VERSION_MINOR}.${CLANKFORTH_VERSION_PATCH}
        LANGUAGES C)

# A project of its own, or inside a host (add_subdirectory): its tests by default only on its own
if(CMAKE_SOURCE_DIR STREQUAL PROJECT_SOURCE_DIR)
    set(CLANKFORTH_TOP_LEVEL ON)
    if(NOT CMAKE_BUILD_TYPE)
        set(CMAKE_BUILD_TYPE Debug)
    endif()
else()
    set(CLANKFORTH_TOP_LEVEL OFF)
endif()
if(CMAKE_SIZEOF_VOID_P LESS 8)   # (an actor's address is its node's number over 32 bits, its id under: a 64-bit cell)
    message(FATAL_ERROR "ClankForth needs a 64-bit system (a cell of 64 bits): on a Raspberry Pi, 64-bit Raspberry Pi OS")
endif()
option(CLANKFORTH_TESTS "the language's tests (ctest)" ${CLANKFORTH_TOP_LEVEL})

include(cmake/embed.cmake)
clankforth_embed("${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c" "${CMAKE_CURRENT_SOURCE_DIR}/core"
                 "${CMAKE_CURRENT_SOURCE_DIR}/basis")

# the Forth system: forth.h, the actor kernel (actors.h), and the tool's main for hosts' own tools (forth_tool_main).
# One build, on Linux (epoll) and Windows (a completion port), x86-64 and ARM64: OpenSSL (TLS, and crypto's work),
# zlib (compression) and - the clankforth program's - mimalloc, each required.
if(NOT (CMAKE_SYSTEM_NAME STREQUAL "Linux" OR WIN32))
    message(FATAL_ERROR "ClankForth builds on Linux and Windows")
endif()
add_library(clankforth STATIC src/forth.c src/objects.c src/effects.c src/actors.c src/native.c src/nodes.c src/supervisor.c src/jobs.c src/system.c src/net.c src/foreign.c src/crypto.c src/compress.c src/tool.c
            "${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c")
target_include_directories(clankforth PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/src")
if(WIN32)   # (net.c: the sockets waited for with a completion port; on Linux, epoll)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_IOCP)
else()
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_EPOLL)
endif()
find_package(OpenSSL REQUIRED)
target_link_libraries(clankforth PUBLIC OpenSSL::SSL OpenSSL::Crypto)
find_package(ZLIB REQUIRED)
target_link_libraries(clankforth PUBLIC ZLIB::ZLIB)
target_link_libraries(clankforth PUBLIC m)
# nodes (src/nodes.c): Forths on threads of their own, messaging each other's actors - where there are POSIX threads
find_package(Threads)
if(CMAKE_USE_PTHREADS_INIT)
    target_link_libraries(clankforth PUBLIC Threads::Threads)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_NODES=1)
endif()
if(WIN32)   # (net.c: Winsock)
    target_link_libraries(clankforth PUBLIC ws2_32)
endif()
# the c vocabulary (src/foreign.c): C libraries loaded as a program runs - where the system has a loader. OFF: its
# words are there and say they can't (a board with everything linked in)
option(CLANKFORTH_FOREIGN "the c vocabulary: C libraries loaded and called" ON)
if(CLANKFORTH_FOREIGN)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_FOREIGN=1)
    target_link_libraries(clankforth PUBLIC ${CMAKE_DL_LIBS})
endif()
set_target_properties(clankforth PROPERTIES C_STANDARD 11 C_STANDARD_REQUIRED ON C_EXTENSIONS ON)
if(CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
    target_compile_options(clankforth PRIVATE -Wall -Wextra -Wno-unused-parameter)
endif()
# the native backend (src/native.c): colon definitions translated to machine code, on x86-64 (ELF, or Windows with
# MinGW); elsewhere (MSVC too), or OFF, every word stays threaded. (CLANKFORTH_THREADED set in the environment turns it off at run time.)
option(CLANKFORTH_NATIVE "translate colon definitions to machine code where the machine allows" ON)
if(CLANKFORTH_NATIVE)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_NATIVE=1)
    # (its tasks switch stacks and its machine code has no endbr64: the program must not be marked for the CPU's
    # shadow stack and branch tracking - one object without the marks leaves the whole program unmarked)
    include(CheckCCompilerFlag)
    check_c_compiler_flag(-fcf-protection=none CLANKFORTH_HAS_CF_PROTECTION)
    if(CLANKFORTH_HAS_CF_PROTECTION)
        set_source_files_properties(src/native.c PROPERTIES COMPILE_OPTIONS -fcf-protection=none)
    endif()
endif()
# (this repo's own builds - its CI - stop at a warning; a host's compiler may know warnings ours doesn't)
option(CLANKFORTH_WERROR "warnings are errors" OFF)
if(CLANKFORTH_WERROR AND CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
    target_compile_options(clankforth PRIVATE -Werror)
endif()
# optimized in a debug build too (asserts and the lent-memory checks stay: NDEBUG unset) - loading a host's scripts
# is mostly the compiler's lookups, many times slower unoptimized. Off: CLANKFORTH_OPTIMIZE=OFF, to step through it.
option(CLANKFORTH_OPTIMIZE "optimize the Forth system in a debug build" ON)
if(CLANKFORTH_OPTIMIZE AND CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
    target_compile_options(clankforth PRIVATE $<$<OR:$<CONFIG:Debug>,$<CONFIG:>>:-O2>)
endif()

add_executable(clankforth-tool src/main.c)
set_target_properties(clankforth-tool PROPERTIES OUTPUT_NAME clankforth)
target_link_libraries(clankforth-tool PRIVATE clankforth)
# the clankforth program's malloc on Linux: mimalloc's - the objects' blocks, a region's lists, a connection's buffers
# are made and let go by the thousand a second (the work queue's pages: 6% fewer instructions, 8% less memory at its
# peak). The program's only: a host linking the library keeps its own allocator. Not with the sanitizers or the
# fuzzers (their own malloc is what they watch with); not on Windows (MinGW's malloc isn't replaced by linking it).
if(NOT WIN32 AND NOT CMAKE_C_FLAGS MATCHES "-fsanitize" AND NOT CLANKFORTH_FUZZ)
    find_package(mimalloc CONFIG REQUIRED)
    target_link_libraries(clankforth-tool PRIVATE mimalloc)
endif()

if(CLANKFORTH_TESTS)
    enable_testing()
    file(GLOB CLANKFORTH_TEST_FILES "${CMAKE_CURRENT_SOURCE_DIR}/tests/test_*.fs")
    foreach(t ${CLANKFORTH_TEST_FILES})
        get_filename_component(name "${t}" NAME_WE)
        add_test(NAME ${name} COMMAND clankforth-tool "${t}")
    endforeach()
    # the native backend's test again with CLANKFORTH_CODE_MAP set: then it looks in the file for a word of its own
    add_test(NAME native_code_map COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/test_native.fs")
    set_tests_properties(native_code_map PROPERTIES ENVIRONMENT "CLANKFORTH_CODE_MAP=clankforth-code-map.tmp")
    # ... and with every word of a run sent round by its stub: the stack's top written from its registers to its
    # cells and read back at each (what happens otherwise only where a check fails and the primitive finds no fault)
    foreach(name test_native test_core test_quotations)
        add_test(NAME ${name}_stubs_only COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/${name}.fs")
        set_tests_properties(${name}_stubs_only PROPERTIES ENVIRONMENT "CLANKFORTH_STUBS_ONLY=1")
    endforeach()
    # a program's nodes as processes (as-nodes): the tool run as a program runs it, by a test told where it is
    add_test(NAME pool_of_nodes COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/pool_driver.fs" --
             "$<TARGET_FILE:clankforth-tool>" "${CMAKE_CURRENT_SOURCE_DIR}/tests/pool/pool.fs")
    if(CLANKFORTH_FOREIGN)   # a library for tests/test_c.fs to load (beside the tool: where the tests run)
        add_library(clanktest SHARED tests/foreign/clanktest.c)
    endif()
    add_executable(host_call tests/host_call.c)   # (the host's side, from C: forth_call from a primitive)
    target_link_libraries(host_call PRIVATE clankforth)
    add_test(NAME host_call COMMAND host_call)
endif()

# a fuzzer over forth_eval (tests/fuzz_eval.c): clang's libFuzzer, with the sanitizers
option(CLANKFORTH_FUZZ "the fuzzer (clang: libFuzzer)" OFF)
if(CLANKFORTH_FUZZ)
    target_compile_options(clankforth PUBLIC -fsanitize=fuzzer-no-link,address,undefined)
    target_link_options(clankforth PUBLIC -fsanitize=address,undefined)
    add_executable(fuzz_eval tests/fuzz_eval.c)
    target_link_libraries(fuzz_eval PRIVATE clankforth)
    target_link_options(fuzz_eval PRIVATE -fsanitize=fuzzer)
    add_executable(fuzz_http tests/fuzz_http.c)   # (what a server reads from the internet: tests/fuzz_http.c)
    target_include_directories(fuzz_http PRIVATE src)
    target_link_libraries(fuzz_http PRIVATE clankforth)
    target_link_options(fuzz_http PRIVATE -fsanitize=fuzzer)
endif()
