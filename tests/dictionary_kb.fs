\ run with CLANKFORTH_DICTIONARY_KB=256 (CMakeLists.txt): the tool's dictionary in kilobytes - a small board's
IN: test-dictionary-kb
USING: tester ;

testing a dictionary of 256 KB: the language's own words in it, room for a program's, a node with as much
T{ unused 262144 <  unused 131072 > -> true true }T
: twice ( n -- n' )  2* ;
T{ 21 twice -> 42 }T

test-summary
