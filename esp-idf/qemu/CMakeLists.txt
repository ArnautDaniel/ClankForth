# ClankForth's suites run under ESP-IDF on an emulated ESP32 (Espressif's QEMU, 4 MB of PSRAM): esp-idf/qemu/run.sh.
# The chip emulated is Xtensa's, not the P4's RISC-V - QEMU has no P4, and its RISC-V chip (an ESP32-C3) has no
# room for the actors: what this shows is ClankForth on ESP-IDF's C library, threads, heap, lwIP and flash files.
cmake_minimum_required(VERSION 3.16)
set(EXTRA_COMPONENT_DIRS "${CMAKE_CURRENT_LIST_DIR}/../components")
include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(clankforth-qemu)

# the flash's files (/files on the chip): the suites run there, the vocabularies the nodes' suite starts nodes
# with, and the chip's own suite
set(tests "${CMAKE_CURRENT_LIST_DIR}/../../tests")
set(files "${CMAKE_BINARY_DIR}/files")
file(REMOVE_RECURSE "${files}")
file(MAKE_DIRECTORY "${files}/vocabs")
set(suites "${tests}/test_strings.fs" "${tests}/test_net.fs" "${tests}/test_actors.fs" "${tests}/test_nodes.fs"
           "${CMAKE_CURRENT_LIST_DIR}/test_chip.fs")
file(GLOB vocabs "${tests}/vocabs/*.fs")   # (the nodes' suite's: its nodes' programs, the messages they share)
file(COPY ${suites} DESTINATION "${files}")
file(COPY ${vocabs} DESTINATION "${files}/vocabs")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS ${suites} ${vocabs})   # (one changed: copied again)
fatfs_create_spiflash_image(files "${files}" FLASH_IN_PROJECT)
