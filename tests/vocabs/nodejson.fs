\ (test_nodes.fs) run in a node of its own: a JSON value sent here written back as its text - json-true, json-null
\ the same as this node's own (they go by their place, not as copies that aren't)
IN: vocabs.nodejson
USING: actors json vocabs.nodemsgs ;
behaviour jecho
  on jv ( v -- )  >json drop  sender send jtext ;
end-behaviour
jecho -1 s" jecho" spawn  s" jecho" rot register-name
