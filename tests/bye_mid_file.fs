\ `bye` in the middle of a file being loaded ends the program there - with another node running (Atlas's R26-3: the
\ rest of the file was read, and run). The test (CMakeLists.txt) fails if the line after it prints.
USING: actors ;
s" vocabs.nodeecho" start-node drop
." bye next" cr
bye
." read after bye" cr
