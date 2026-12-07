# (the suites that need no file beside them: each is put in the image as text)
set(tests "${CMAKE_CURRENT_LIST_DIR}/../../../tests")
idf_component_register(SRCS "main.c" REQUIRES clankforth esp_system pthread esp_netif
    EMBED_TXTFILES ${tests}/test_strings.fs ${tests}/test_net.fs ${tests}/test_actors.fs)
