\ what a chip has its own way: the flash's files, the clock, a UART as a serial port
IN: test-chip
USING: tester actors net system ;

testing a file on the flash: written, read back, appended to, listed, deleted
T{ s" forty-two" s" /files/t.txt" write-file  s" /files/t.txt" read-file s" forty-two" s= -> true }T
T{ s" !" s" /files/t.txt" append-file  s" /files/t.txt" file-size -> 10 }T
T{ s" /files/t.txt" file-exists?  s" /files/none.txt" file-exists? -> true false }T
T{ s" /files" dir?  s" /files" dir-list length 5 > -> true true }T
T{ s" /files/t.txt" delete-file  s" /files/t.txt" file-exists? -> false }T

testing a file kept open, written, synced to the flash
: logged ( -- flag )
    s" /files/log.txt" file-open-append {: l :}  s" a line" l file-write  l file-sync  l file-close
    s" /files/log.txt" read-file s" a line" s=  s" /files/log.txt" delete-file ;
T{ logged -> true }T

testing the clock: a sleep takes its time, and no more than a little over
T{ ms-now  50 sleep-ms  ms-now swap -  dup 45 >=  swap 500 < -> true true }T

testing a serial port: UART 1, what is written to it sent back by its other end (run.sh's echo.py) and read again
variable heard   variable uart   variable opened
message open-uart ( -- )
behaviour looped
  on open-uart ( -- )  s" uart1" 115200 serial-open uart !  true opened ! ;
  on net-received ( conn -- )   \ (its bytes come a few at a time: looked at once all 11 have)
      {: c :}  c net-input nip 11 >= if  c net-input s" hello, uart" s= heard !  c net-input nip c net-consume  then ;
  on net-closed ( conn -- )  drop ;
end-behaviour
: pump ( var -- )  {: v :}  200 0 do  10 net-poll drop  deliver  v @ if leave then  loop ;
looped -1 s" looped" spawn constant looper
looper send open-uart  opened pump
T{ opened @ -> true }T
s" hello, uart" uart @ net-write  heard pump
T{ heard @ -> true }T
T{ [: s" uart9" 115200 serial-open ;] catch 0<> -> true }T
T{ [: s" /dev/ttyUSB0" 115200 serial-open ;] catch 0<> -> true }T
looper kill

test-summary
