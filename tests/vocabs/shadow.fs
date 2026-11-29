\ (test_vocab.fs) a word named as the core's `each` - said once as it is defined - and one after it meaning the core's
IN: vocabs.shadow
2 constant each
: each ( -- n )  3 ;
: walked ( l -- n )  {: | n :}  [: n + to n ;] forth:each  n ;
