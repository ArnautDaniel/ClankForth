\ A serial console in a page: a device's lines shown as they come, under a title; what is typed sent on Enter.
\   clankforth examples/serial-console.fs -- /dev/ttyUSB0 115200      (Windows: COM3)
\   clankforth examples/serial-console.fs -- program "ping localhost"   (another program as the device)
\ Ctrl-C ends it. A program that talks to a radio and draws a terminal needs no host of its own: the serial port, the
\ terminal and other programs are connections of the actors that open them, the loop is `serve`.
USING: actors net system ;

200 constant feed-most          \ lines kept: past it the older half let go

message line ( s -- )           \ a line from the device, to the screen
message typed ( s -- )          \ a line typed, to the device
message hook-up ( who -- )      \ each told who the other is (the screen's lines, the device's typing)

\ ---- the screen: the terminal's, the feed's and the line being typed ----

state: screen-state
    cell field term             \ the terminal's connection
    cell field feed             \ the lines shown, the newest last (a list of strings, the actor's)
    cell field input            \ what is being typed (bytes, the actor's)
    cell field device           \ who a typed line goes to
end-state

: esc ( s -- )  27 %c  [char] [ %c  % ;   \ (inside a build: an ANSI sequence, its text after ESC [)
: lines-shown ( -- n )  terminal-size drop 3 - 1 max ;
: title ( -- )  " 7m" esc  " serial console - Ctrl-C ends" %  " 0m" esc  " \n" % ;
: feed-lines ( -- )   \ the newest that fit
    feed @ {: l :}  l length lines-shown - {: from :}
    l [: {: s i :}  i from >= if  s %  " \n" %  then ;] each-index ;
: prompt ( -- )  27 %c  [char] [ %c  terminal-size drop %n  " ;1H" %  " 2K" esc  " > " %  input @ % ;
: frame ( -- s )  [: " 2J" esc  " H" esc  title feed-lines prompt ;] build ;
: draw ( -- )  frame string term @ net-write ;

\ the older half of the feed let go once it is long: the newer half a list of its own, the actor's
: trim-feed ( -- )
    feed @ {: l :}
    l length feed-most < if  exit  then
    l feed-most 2/ head [: dispose ;] each
    l feed-most 2/ tail rescue-actor feed !  l dispose ;

: key ( c -- )
    {: c :}
    c 3 = if  bye  exit  then   \ Ctrl-C: the end (the terminal put back as the program ends)
    c 13 = if  input @ b>string drop  device @ send typed  input @ b-clear  exit  then
    c 127 = if  input @ length if  input @ pop drop  then  exit  then   \ backspace
    c 32 >= if  c input @ push  then ;

behaviour screen
  on spawned ( -- )
      terminal-open term !  list rescue-actor feed !  <bytes> rescue-actor input !  draw ;
  on hook-up ( device -- )  device ! ;
  on line ( s -- )  rescue-actor feed @ push  trim-feed  draw ;
  on net-received ( conn -- )  {: c :}  c net-view [: key ;] each  c net-input nip c net-consume  draw ;
  on terminal-resized ( conn -- )  drop draw ;
  on net-closed ( conn -- )  drop bye ;
end-behaviour

\ ---- the device: its bytes cut into lines, each sent to the screen ----

state: device-state  cell field port  cell field shown  end-state

\ each whole line that has come sent on, the rest kept for the next bytes
: lines ( conn -- )
    {: c :}
    begin  c net-input s\" \n" s-find dup 0>=  while  {: at :}
        c net-input drop at >string drop trim  shown @ send line   \ (trim: a "\r" before the "\n" too)
        at 1+ c net-consume
    repeat  drop ;

: open-device ( -- conn )
    args {: a :}
    0 a nth string s" program" s= if  1 a nth string program-open  exit  then
    0 a nth string  a length 1 > if  1 a nth string string>int  else  115200  then  serial-open ;

behaviour reader
  on hook-up ( screen -- )  shown !  open-device port ! ;
  on net-received ( conn -- )  lines ;
  on typed ( s -- )  string port @ net-write  s\" \r\n" port @ net-write ;
  on net-closed ( conn -- )  drop  " (the device is gone)" shown @ send line ;
  on program-ended ( conn status -- )  nip  s" (it ended: {})" format drop  shown @ send line ;
end-behaviour

: ready? ( -- )   \ (said now, not by an actor that dies of it while serve waits on)
    terminal? 0= abort" no terminal to show it in"
    args length 0= abort" which device? clankforth examples/serial-console.fs -- /dev/ttyUSB0 115200" ;
ready?
screen screen-state s" screen" spawn constant the-screen
reader device-state s" device" spawn constant the-device
the-device the-screen send hook-up
the-screen the-device send hook-up
serve
