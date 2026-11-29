\ dev.fs - while a program is written: its vocabularies' files looked at once a second, and one that changed reloaded
\ (`reload`: every caller of its words - other vocabularies', handlers, routes - gets the new ones), then every open
\ live page of the node renders again with them, its state kept. Development's, not a server's.
\
\   USING: http.dev ;
\   dev-reload                  \ at the program's top (each node its own: it reloads its own words)
IN: http.dev
USING: actors net system http.live ;

1000 value dev-check-ms   \ how often the files are looked at

<PRIVATE
message dev-look ( -- )
state: dev-state
    cell field seen     \ each file's path to its time, when last looked at (a map, the actor's)
end-state
: time-of ( path n -- t )  {: a n :}  a n file-exists? if  a n file-modified  else  0  then ;
\ the vocabulary reloaded - its error said, not the watcher's (the next save is looked at all the same)
: reload-named ( name n -- ok? )
    {: a n :}  [: a n s" reload {s}" format evaluate ;] catch ?dup if
        drop  ." http.dev: " a n type ."  didn't load: " error-message type cr  false
    else  ." http.dev: " a n type ."  reloaded" cr  true  then ;
\ every vocabulary file of the program's looked at: one whose time changed since reloaded (the first look: only noted)
: look ( -- )
    {: | first changed :}
    seen @ 0= if  <map> rescue-actor seen !  true to first  then
    vocab-files {: l :}
    l length 0 ?do
        i l nth string {: na nn :}  i 1+ l nth string {: pa pn :}
        pa pn time-of {: t :}
        pa pn seen @ s-at if  t <>  first 0= and if  na nn reload-named if  true to changed  then  then  then
        t pa pn seen @ s-at!
    2 +loop
    changed if  broadcast live-redraw  then
    dev-check-ms after drop ;
behaviour dev-watcher
    on dev-look ( -- )  look ;
    on timer-fired ( timer -- )  drop  look ;
end-behaviour
PRIVATE>

\ the program's files watched from now (this node's): a vocabulary whose file is saved is reloaded, its live pages
\ rendered again
: dev-reload ( -- )  dev-watcher dev-state s" dev-watcher" spawn send dev-look ;
