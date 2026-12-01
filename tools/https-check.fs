\ https-check.fs - an https GET to a public site, its certificate verified by the trusted certificates the program
\ finds (the release checks each packaged program with it): prints the status (0: no response - the certificate not
\ verified, or no network) and exits 1 unless it is 200.   clankforth tools/https-check.fs
USING: actors net http.client ;
message fetch ( -- )
variable status   variable done
behaviour fetcher
    on fetch ( -- )  s" https://github.com/" http-get res-status status !  true done ! ;
end-behaviour
fetcher -1 s" fetcher" spawn send fetch
: wait-done ( -- )  1500 0 do  10 net-poll drop  deliver  done @ if  leave  then  loop ;
wait-done
." https status: " status @ . cr
status @ 200 <> 1 and exit-status
