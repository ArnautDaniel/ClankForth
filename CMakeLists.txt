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
option(CLANKFORTH_TESTS "the language's tests (ctest)" ${CLANKFORTH_TOP_LEVEL})

include(cmake/embed.cmake)
clankforth_embed("${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c" "${CMAKE_CURRENT_SOURCE_DIR}/core"
                 "${CMAKE_CURRENT_SOURCE_DIR}/basis")

# the Forth system: forth.h, the actor kernel (actors.h), and the tool's main for hosts' own tools (forth_tool_main).
# On Linux (epoll) and Windows (a completion port), x86-64 and ARM64, with POSIX threads. Everything is in by default:
# OpenSSL (TLS, and crypto's work), zlib (compression), SQLite (built in), the c vocabulary and - the clankforth
# program's - mimalloc. A part a system has no use for, or no library for, is left out by its option: its vocabulary
# then says so where a script asks for it (forth.c: left_out), and the tests that need it are skipped.
option(CLANKFORTH_OPENSSL "the crypto vocabulary and TLS connections (OpenSSL)" ON)
option(CLANKFORTH_ZLIB "the compression vocabulary (zlib)" ON)
option(CLANKFORTH_SQLITE "the sqlite vocabulary (SQLite, built in)" ON)
option(CLANKFORTH_FOREIGN "the c vocabulary: C libraries loaded as a program runs (dlopen)" ON)
option(CLANKFORTH_MIMALLOC "mimalloc as the clankforth program's malloc (Linux)" ON)
if(NOT (CMAKE_SYSTEM_NAME STREQUAL "Linux" OR WIN32))
    message(FATAL_ERROR "ClankForth builds on Linux and Windows")
endif()
add_library(clankforth STATIC src/forth.c src/objects.c src/effects.c src/actors.c src/native.c src/nodes.c src/supervisor.c src/jobs.c src/system.c src/net.c src/devices.c src/tool.c
            "${CMAKE_CURRENT_BINARY_DIR}/forth_sources.c")
target_include_directories(clankforth PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/src")
if(CLANKFORTH_OPENSSL)
    find_package(OpenSSL REQUIRED)
    target_sources(clankforth PRIVATE src/crypto.c)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_OPENSSL=1)
    target_link_libraries(clankforth PUBLIC OpenSSL::SSL OpenSSL::Crypto)
endif()
if(CLANKFORTH_ZLIB)
    find_package(ZLIB REQUIRED)
    target_sources(clankforth PRIVATE src/compress.c)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_ZLIB=1)
    target_link_libraries(clankforth PUBLIC ZLIB::ZLIB)
endif()
target_link_libraries(clankforth PUBLIC m)
# nodes (src/nodes.c), the worker pool (src/jobs.c): POSIX threads (MinGW's too)
find_package(Threads REQUIRED)
target_link_libraries(clankforth PUBLIC Threads::Threads)
if(WIN32)   # (net.c: Winsock)
    target_link_libraries(clankforth PUBLIC ws2_32)
endif()
if(CLANKFORTH_SQLITE)
    # the sqlite words (src/sqlite.c): SQLite itself, its amalgamation built in (third_party/sqlite: the version pinned,
    # the same on every platform - no system's older one). Its own C, not ours: our warnings are not asked of it, and it
    # is optimized in a debug build too (unoptimized, a query takes several times as long).
    add_library(clankforth-sqlite OBJECT third_party/sqlite/sqlite3.c)
    target_include_directories(clankforth-sqlite PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/third_party/sqlite")
    # (threads: each connection used by one thread at a time - the pool's - so multi-thread mode; no extensions loaded
    # from files - a script loads C by the c vocabulary, said so; no shared cache; double-quoted text is an identifier,
    # never a string; foreign keys enforced; WAL's commits not synced each - durable at its checkpoints)
    target_compile_definitions(clankforth-sqlite PRIVATE SQLITE_THREADSAFE=2 SQLITE_OMIT_LOAD_EXTENSION=1
        SQLITE_OMIT_SHARED_CACHE=1 SQLITE_OMIT_DEPRECATED=1 SQLITE_DQS=0 SQLITE_DEFAULT_MEMSTATUS=0
        SQLITE_DEFAULT_FOREIGN_KEYS=1 SQLITE_DEFAULT_WAL_SYNCHRONOUS=1 SQLITE_LIKE_DOESNT_MATCH_BLOBS=1
        SQLITE_ENABLE_FTS5=1 SQLITE_ENABLE_MATH_FUNCTIONS=1)
    set_target_properties(clankforth-sqlite PROPERTIES POSITION_INDEPENDENT_CODE ON)
    if(CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
        target_compile_options(clankforth-sqlite PRIVATE -w $<$<OR:$<CONFIG:Debug>,$<CONFIG:>>:-O2>)
    endif()
    target_sources(clankforth PRIVATE src/sqlite.c $<TARGET_OBJECTS:clankforth-sqlite>)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_SQLITE=1)
    target_include_directories(clankforth PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/third_party/sqlite")
endif()
# the c vocabulary (src/foreign.c): C libraries loaded as a program runs (dlopen; LoadLibrary on Windows)
if(CLANKFORTH_FOREIGN)
    target_sources(clankforth PRIVATE src/foreign.c)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_FOREIGN=1)
    target_link_libraries(clankforth PUBLIC ${CMAKE_DL_LIBS})
endif()
set_target_properties(clankforth PROPERTIES C_STANDARD 11 C_STANDARD_REQUIRED ON C_EXTENSIONS ON)
if(CMAKE_C_COMPILER_ID MATCHES "GNU|Clang")
    target_compile_options(clankforth PRIVATE -Wall -Wextra -Wno-unused-parameter)
endif()
# the native backend (src/native.c): colon definitions translated to machine code, on x86-64 (ELF, or Windows with
# MinGW); elsewhere (MSVC too), or OFF, every word stays threaded. (CLANKFORTH_THREADED set in the environment turns it off at run time.)
# net.c waits for its sockets with epoll on Linux; ON, with poll - what a chip's build does (ESP-IDF's lwIP has no
# epoll): this is how that loop is tested, on a desktop
option(CLANKFORTH_NET_POLL "wait for the sockets with poll, not epoll (a chip's loop, for testing it)" OFF)
if(CLANKFORTH_NET_POLL)
    target_compile_definitions(clankforth PRIVATE CLANKFORTH_NET_POLL=1)
endif()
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
if(CLANKFORTH_MIMALLOC AND NOT WIN32 AND NOT CMAKE_C_FLAGS MATCHES "-fsanitize" AND NOT CLANKFORTH_FUZZ)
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
    # the dictionary in kilobytes (a microcontroller's: CLANKFORTH_DICTIONARY_KB), where megabytes are too coarse
    add_test(NAME dictionary_kb COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/dictionary_kb.fs")
    set_tests_properties(dictionary_kb PROPERTIES ENVIRONMENT "CLANKFORTH_DICTIONARY_KB=256")
    # a program's nodes as processes (as-nodes): the tool run as a program runs it, by a test told where it is
    add_test(NAME pool_of_nodes COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/pool_driver.fs" --
             "$<TARGET_FILE:clankforth-tool>" "${CMAKE_CURRENT_SOURCE_DIR}/tests/pool/pool.fs")
    # `bye` in a file's middle: the rest not read (its next line printing fails it)
    if(UNIX)   # out of descriptors (a limit of 64): a listener's waiting connections closed, the loop not spinning
        add_test(NAME net_out_of_descriptors COMMAND sh -c "ulimit -n 64 && exec \"$1\" \"$2\"" sh
                 $<TARGET_FILE:clankforth-tool> "${CMAKE_CURRENT_SOURCE_DIR}/tests/net_out_of_descriptors.fs")
    endif()
    find_program(CLANKFORTH_PYTHON3 python3)
    if(UNIX AND CLANKFORTH_PYTHON3)   # terminal-open under a pty: raw, its keys, its size, put back
        add_test(NAME terminal_check COMMAND ${CLANKFORTH_PYTHON3} "${CMAKE_CURRENT_SOURCE_DIR}/tests/terminal/check.py"
                 $<TARGET_FILE:clankforth-tool> "${CMAKE_CURRENT_SOURCE_DIR}/tests/terminal/terminal.fs")
    endif()
    if(UNIX)   # each line answered on a line of its own (ok - after output that ended mid-line too), then the
               # prompt: the actor it is (root: none attached) and its stack, what is typed going on after it
        add_test(NAME prompt_status COMMAND sh -c "printf '1 2\\n3 +\\n7 .\\n' | \"$1\"" sh $<TARGET_FILE:clankforth-tool>)
        set_tests_properties(prompt_status PROPERTIES PASS_REGULAR_EXPRESSION
                             "root#0 <0> ok\nroot#0 <2> 1 2 ok\nroot#0 <2> 1 5 7 \nok\nroot#0 <2> 1 5 ")
        # `bye` answered so, on its line, and the program ends there: nothing after it run, no prompt left open
        add_test(NAME prompt_bye COMMAND sh -c "printf '1 .\\nbye\\n2 .\\n' | \"$1\"" sh $<TARGET_FILE:clankforth-tool>)
        set_tests_properties(prompt_bye PROPERTIES PASS_REGULAR_EXPRESSION "1 \nok\nroot#0 <0> bye\n$"
                             FAIL_REGULAR_EXPRESSION "2 ")
    endif()
    add_test(NAME bye_mid_file COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/bye_mid_file.fs")
    set_tests_properties(bye_mid_file PROPERTIES PASS_REGULAR_EXPRESSION "bye next" FAIL_REGULAR_EXPRESSION "after bye")
    # long-lived live pages - events, timers, a watched collection - for SOAK_SECONDS (5 here; hours before a release)
    add_test(NAME soak_live COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/soak_live.fs")
    if(CLANKFORTH_FOREIGN)
        add_library(clanktest SHARED tests/foreign/clanktest.c)   # (for tests/test_c.fs to load: beside the tool)
    endif()
    add_executable(host_call tests/host_call.c)   # (the host's side, from C: forth_call from a primitive)
    target_link_libraries(host_call PRIVATE clankforth)
    add_test(NAME host_call COMMAND host_call)
    # a test that asks for a part this build leaves out (an option OFF) is skipped, not failed: forth.c's left_out
    # says "is not in this build", which no test says in a build with everything
    get_property(CLANKFORTH_ALL_TESTS DIRECTORY PROPERTY TESTS)
    set_tests_properties(${CLANKFORTH_ALL_TESTS} PROPERTIES SKIP_REGULAR_EXPRESSION "is not in this build")
    # ... and each part left out says so, by its option's name (tests/left_out: a script that asks for it)
    function(clankforth_left_out option script says)
        if(NOT ${option})
            add_test(NAME left_out_${script} COMMAND clankforth-tool "${CMAKE_CURRENT_SOURCE_DIR}/tests/left_out/no_${script}.fs")
            set_tests_properties(left_out_${script} PROPERTIES PASS_REGULAR_EXPRESSION "${says} \\(?${option}=OFF")
        endif()
    endfunction()
    clankforth_left_out(CLANKFORTH_OPENSSL crypto "USING: crypto is not in this build")
    clankforth_left_out(CLANKFORTH_OPENSSL tls "tls-connect is not in this build")
    clankforth_left_out(CLANKFORTH_ZLIB compression "USING: compression is not in this build")
    clankforth_left_out(CLANKFORTH_ZLIB qualified "compression is not in this build:")
    clankforth_left_out(CLANKFORTH_SQLITE sqlite "USING: sqlite is not in this build")
    clankforth_left_out(CLANKFORTH_FOREIGN c "USING: c is not in this build")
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
