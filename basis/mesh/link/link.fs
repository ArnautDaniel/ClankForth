\ mesh.link - a radio for the mesh over a connection that carries packets as frames: a byte of the packet's length
\ (1 to 250), then its bytes. An ESP32's ESP-NOW is one (`espnow-open`: every chip in reach on the channel hears);
\ so is a radio module on a serial port that frames so, or a socket between two programs on a desk.
\   channel node espnow-link ( -- link )         the chip's ESP-NOW radio on that Wi-Fi channel
\   " uart1:4,5" 115200 node serial-link ( -- link )
\   " 10.0.0.2" 7000 node socket-link ( -- link )
\ The link is an actor: `packet link send radio-send` sends, and `node` is told `radio-heard` of each packet that
\ comes - so `kit boots app link mesh-node` flies on it (give the mesh the link, then the link the mesh:
\ `node link send link-to`). What it carries is as the radio has it: nothing sealed, acknowledged or said again -
\ the mesh's part.
IN: mesh.link
USING: actors net mesh.radio ;

message link-espnow ( channel node -- )        \ open the chip's ESP-NOW radio; node: who is told what it hears
message link-serial ( path baud node -- )      \ ... a serial port's (path: a string)
message link-socket ( host port node -- )      \ ... a socket's (host: a string)
message link-to ( node -- )                    \ who is told from now on

250 constant packet-most       \ a packet's bytes at most: ESP-NOW's, and what a length's byte can say with room

<PRIVATE
state: link-state
    cell field conn         \ its connection (-1: none yet, or closed - a chip's first port is descriptor 0)
    cell field listener     \ who is told what is heard
end-state

\ each whole frame come so far handed on, and taken; a part of one waits for the rest (a length of 0: skipped)
: frames ( c -- )
    {: c | n :}
    begin
        c net-input nip 0= if  exit  then
        0 c net-view nth to n
        c net-input nip 1 n + < if  exit  then
        n if  c net-input 1 n s-slice >string drop  listener @ send radio-heard  then
        1 n + c net-consume
    again ;
: sent ( packet -- )
    {: p :}  conn @ 0< if  exit  then                       \ (not open, or gone: as a radio out of reach)
    p string? 0= if  exit  then  p length 1 packet-most 1+ within 0= if  exit  then
    <bytes> {: b :}  p length b b-push  p string b b-append  b b-data conn @ net-write ;
PRIVATE>

behaviour linking
    on spawned ( -- )  -1 conn ! ;      \ (a state starts at 0, and 0 is a descriptor a chip's VFS hands out)
    on link-espnow ( channel node -- )  listener !  espnow-open conn ! ;
    on link-serial ( path baud node -- )  {: path baud node :}  node listener !  path string baud serial-open conn ! ;
    on link-socket ( host port node -- )  {: host port node :}  node listener !  host string port connect conn ! ;
    on link-to ( node -- )  listener ! ;
    on net-connected ( conn -- )  drop ;
    on net-received ( conn -- )  frames ;
    on net-closed ( conn -- )  {: c :}  c net-close  c conn @ = if  -1 conn !  then ;   \ (one gone before another was opened is not the newer one's end)
    on radio-send ( packet -- )  sent ;
end-behaviour

: link ( -- link )  linking link-state s" link" spawn ;
\ a link over the chip's ESP-NOW radio, a serial port, a socket: node is told what it hears
: espnow-link ( channel node -- link )  {: channel node :}  link {: l :}  channel node l send link-espnow  l ;
: serial-link ( path baud node -- link )  {: path baud node :}  link {: l :}  path baud node l send link-serial  l ;
: socket-link ( host port node -- link )  {: host port node :}  link {: l :}  host port node l send link-socket  l ;
