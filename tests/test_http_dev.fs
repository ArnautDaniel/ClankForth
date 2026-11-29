\ http.dev (basis/http/dev): a vocabulary's file saved, reloaded by the watcher - what was compiled for its old words
\ runs the new ones; one that fails to load said, the watcher going on
IN: test-http-dev
USING: tester actors net system http.dev ;

: watched-path ( -- s len )  source-dir s" /vocabs/devwatched.fs" s+ ;
: write-version ( n -- )
    {: n :}  n s" IN: vocabs.devwatched  : dev-answer ( -- n )  {} ;" format  watched-path write-file ;
: pump ( ms -- )  {: ms :}  ms-now ms + {: end :}  begin  ms-now end <  while  10 net-poll drop  deliver  repeat ;

1 write-version
s" USING: vocabs.devwatched ;  : asked ( -- n )  dev-answer ;" evaluate
50 to dev-check-ms
dev-reload  200 pump   \ (its first look: the files' times noted, nothing reloaded)

testing the file saved again: reloaded, what was compiled for its word runs the new one
T{ s" asked" evaluate -> 1 }T
1100 pump  2 write-version   \ (a time a second later: file times are seconds)
: settle ( n -- )  {: want :}  300 0 do  s" asked" evaluate want = if  unloop exit  then  10 pump  loop ;
T{ 2 settle  s" asked" evaluate -> 2 }T
testing a file that fails to load: said, the old word kept, the watcher going on (the next save loaded)
1100 pump  s" IN: vocabs.devwatched  : dev-answer ( -- n )  no-such-word ;" watched-path write-file  500 pump
T{ s" asked" evaluate -> 2 }T
1100 pump  3 write-version
T{ 3 settle  s" asked" evaluate -> 3 }T

watched-path delete-file
test-summary
