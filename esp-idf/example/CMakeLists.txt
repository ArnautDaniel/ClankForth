# ClankForth's prompt on an ESP32-P4's console:
#   idf.py set-target esp32p4 && idf.py build flash monitor
cmake_minimum_required(VERSION 3.16)
set(EXTRA_COMPONENT_DIRS "${CMAKE_CURRENT_LIST_DIR}/../components")
include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(clankforth-example)

# the flash's files (/files on the chip): this folder's, written with the image - and the chip's own to write after
fatfs_create_spiflash_image(files "${CMAKE_CURRENT_LIST_DIR}/files" FLASH_IN_PROJECT)
