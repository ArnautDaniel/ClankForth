# SQLite

`sqlite` is SQLite 3.54.1 from actors - built into the library (`third_party/sqlite`: the amalgamation, the same
version on every platform; nothing to install). A database is a file, or one in memory; its connections are a pool
the process shares, so every node's actors may use one db. Each request is a job on a worker thread: the actor that
asked waits, its node runs the others meanwhile - a read, a write, an fsync never holds a node. Rows are maps, as
`sql`'s are, and `sql.model`'s table words work on it too. A database is files, so the words are where the host
gives `system` (the `clankforth` tool does).

```forth
USING: json sqlite ;

s" app.db" sqlite-open constant db
s" CREATE TABLE IF NOT EXISTS tasks (id INTEGER PRIMARY KEY, title TEXT NOT NULL, done INTEGER DEFAULT 0)"
    0 db sqlite-exec drop

\ ... in a handler:
s" SELECT id, title FROM tasks WHERE done = :done ORDER BY id" s\" {\"done\":0}" json> db sqlite-query  ( -- rows )
s" INSERT INTO tasks (title) VALUES (:t) RETURNING id" params db sqlite-one  ( -- row )
```

## Opening

- `sqlite-open ( path n -- db )`: a file's name (made if it isn't there), a URI (`file:data.db?mode=ro`), or
  `:memory:` (or "") - a database in memory, every connection of the pool its (SQLite's memdb), there till it is
  closed; each `:memory:` its own. The file is read as it opens: one that isn't a database is said then. A file's
  journal is set to WAL (readers beside a writer; the file's own setting, kept), its commits synced at checkpoints
  (`synchronous=NORMAL`: a power cut may lose the last commits, never the file). Foreign keys are enforced; SQL that
  could corrupt the file (`writable_schema` ...) is refused (SQLite's defensive mode).
- `sqlite-close ( db -- )`: its handle names nothing from now (a request then: "sqlite: the database is closed"); a
  request in flight finishes first; a transaction left open is rolled back.
- **Connections**: a database opens up to 32 connections, as they are wanted - one for each request at once - and
  keeps them open till it is closed. `sqlite-connections! ( n db -- )` sets its limit (1 to 128): a web node of many
  readers more, a database that is mostly written fewer (writers take turns whatever the limit). Past it a request
  waits as for a lock. Lowered, the connections over it are closed as they come back. `sqlite-connections ( db --
  n )`: those open now. The same file opened twice (by each node, by each process of `as-nodes`) is two pools, kept in
  step by SQLite's locks - on a local disk (SQLite's locking doesn't hold on a network filesystem).
- `sqlite-version ( -- s len )`: `3.54.1`.

## Asking

- `sqlite-query ( sql n params db -- rows )`: the rows of its last statement that gives any - a list of maps, each
  column's name to its value (none: an empty list). `sqlite-one ( ... -- row | 0 )` its first row.
  `sqlite-exec ( ... -- n )`: the rows its last INSERT, UPDATE or DELETE changed (0 for another statement that
  writes - CREATE TABLE; -1 if none writes).
- **Several statements in one text** run one after another, in a transaction of their own: all or none - one that
  fails undoes those before. (A BEGIN of the text's own is ended as the request ends: no connection goes back to the
  pool in a transaction. Transactions are `sqlite-transaction`'s.)
- **Parameters**: `params` is a map of names (without `:`, `@` or `$`) to values, or 0 - bound, never put into the
  SQL's text. `:name`, `@name` and `$name` all name `name`; `?` has no name (an error). A whole number binds as an
  integer, a json-float as a real, a string as text, a bytes object as a blob (its bytes as they are), json-true and
  json-false as 1 and 0, json-null as NULL, a list as its JSON text (`>json`: `IN (SELECT value FROM
  json_each(:ids))` takes its items, each bound, none in the SQL's text); a map or other object is an error. A name the SQL has and the map
  hasn't is an error ("no value given for the parameter :x").
- **Values read**: an integer a cell (one past 4.6 x 10^18 that would pass for an object's reference: a json-float,
  as JSON's reading has it); a real a json-float; text a string; a blob a bytes object; NULL json-null. A boolean
  column reads 1 or 0 - SQLite stores those.
- **Errors**: thrown, SQLite's text after `sqlite: ` - `sqlite: no such table: missing`. `catch` it.
- An answer is 64 MB at most. A long one is made into maps a few rows at a time, giving way between (a handler's
  slice is a tenth of a millisecond: 20 000 rows don't hold the node).
- From an actor's handler the request is a job; at the prompt (or anywhere a task can't wait) it runs where it is.

## Transactions

- `sqlite-transaction ( xt db -- )`: xt `( session -- )` runs in a transaction on one connection - committed if it
  ends, rolled back if it throws (the error thrown on). Its requests take the session as their db (and `sql.model`'s
  words take it). `BEGIN IMMEDIATE`: the write lock from its start, so no two transactions deadlock on upgrading.
  Given a session, xt runs in that transaction.
- `sqlite-transaction> ( xt db -- x )`: the same, xt `( session -- x )` - its x given back once committed.
- **A transaction whose actor dies**: an actor killed in the middle of its transaction (or its task let go any other
  way: started over, its node ending) has it rolled back as its task is let go - on a worker, its write lock free at
  once; a request of its running then, as that request ends. As the kernel closes a dead actor's sockets: the
  runtime gives back what the task held (`forth_task_on_end`, forth_internal.h). An error in the xt is rolled back
  by `sqlite-transaction` itself. Behind both, a session no request has used for `sqlite-session-idle-ms! ( ms db
  -- )` (10 s) is rolled back as the next request comes - one whose rollback couldn't be queued (no memory) - and a
  transaction that means to wait longer between its requests (awaiting another actor's answer) wants a longer one.
  Its session, used after, says "the transaction is over".

## Locks, and why no worker waits on one

SQLite lets one writer at a time in. A request kept out by another's lock (`SQLITE_BUSY`), or finding all its
connections lent, isn't waited for on a worker thread: it comes back undone, and the asker waits by the clock -
`sleep-ms`, 1 ms doubling to 50 - and asks again, for as long as `sqlite-busy-ms` (5000; a value, every actor's) -
then `sqlite: the database is locked (busy for 5000 ms)`. Were the wait SQLite's busy handler, on the worker, a few
writers waiting would hold every worker while the transaction that holds the lock waits behind them for one to run
its next statement - till their timeouts. Only what can be asked again comes back busy: a statement alone (SQLite
undoes it), several (their own transaction, rolled back), a BEGIN, a COMMIT. A statement inside a transaction that
meets a lock is an error (SQLite's advice: roll the transaction back) - with `BEGIN IMMEDIATE` it holds the write lock
already, so in WAL that doesn't happen.

## `sql.model` on SQLite

`sql.model`'s words (docs/sql.md, Models) take a SQLite db, or a session of `sqlite-transaction`: get, find (jsondb's
query shape), count, insert, update and delete checked by the old values, forms. The SQL is SQLite's - `LIMIT` and
`OFFSET`, `RETURNING` for the key it numbers (`identity` on an `INTEGER PRIMARY KEY`), `changes()` for the rows an
update changed. Its types: `integer` a whole number, `boolean` yes or no (read back as 1 and 0), `real` or `double`
a float, the rest text. There is no rowversion: a model with `version:` is refused ("version: is SQL Server's").

```forth
USING: sqlite sql.model ;
s" app.db" sqlite-open constant db
model task tasks
    key: id integer identity
    column: title text
    required
    column: done boolean
end-model
\ ... 7 db task-get ( -- row|0 )   row db task-insert ( -- key )   changes row db task-update ( -- saved? )
```

## Built so

The amalgamation is compiled with: multi-thread mode (each connection one thread's at a time - the pool's); no
extensions loaded from files (`load_extension`: C comes in by the `c` vocabulary, docs/c.md); no shared cache; no
deprecated interfaces; double-quoted text an identifier, never a string (`SQLITE_DQS=0`); foreign keys on; WAL synced
at checkpoints; `LIKE` never matching a blob; FTS5 and the math functions in. To move to another SQLite: its
amalgamation's `sqlite3.c` and `sqlite3.h` into `third_party/sqlite` (third_party/sqlite/README.md), the version in
this file and `tests/test_sqlite.fs`.
