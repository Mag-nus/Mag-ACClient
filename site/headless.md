---
title: Headless client
nav_order: 5
---

# The headless client
{: .no_toc }

`Mag-ACClient-cli` has no screen to play on. It logs characters in, runs a script for each, and writes a log.

<p><a href="{{ '/assets/images/headless-client.svg' | relative_url }}"><img src="{{ '/assets/images/headless-client.svg' | relative_url }}" alt="The headless client's log: two characters log in one after the other, and a script lists what is around each"></a></p>

1. TOC
{:toc}

## One character

```sh
Mag-ACClient-cli --host play.example.com:9000 --account myaccount --password mypassword --character "My Character" --dats "C:\AC" --script hunt.lua
```

With `--character` left out, the script starts at the character list, and [logs in the characters it wants](scripting/multiboxing.md).

## Many accounts

Put them in a file, one to a line: account, password, character, script.

```
# The character is a name, or its place in the list from 0.
first,secret1,My Character,hunt.lua
second,secret2,0,
third,secret3,,mules.lua
```

```sh
Mag-ACClient-cli --host play.example.com:9000 --accounts accounts.txt --script stand.lua --dats "C:\AC"
```

- With an empty character or script, the command line's is used. Without one there either, the session starts at the character list, which takes a script.
- `--clients 10` uses the first ten lines.
- The sessions start one after another, `--launch-delay` apart: 2 seconds if not given.

{: .warning }
The file holds passwords. Keep it out of shared folders and repositories. A password given with `--password` can be seen in the system's list of processes, and the file avoids that.

## All arguments

| Argument | Short | Is |
|---|---|---|
| `--host` | `-h` | The server, with its port after a colon if you like: `play.example.com:9000` |
| `--port` | `-p` | The server's port: 9000 if not given |
| `--account` | `-a` | The account |
| `--password` | `-P`, `-v` | Its password |
| `--character` | `-c` | The character, by name |
| `--character-index` | `-i` | Or by its place in the retail client's list, from 0. The log shows the list at each login |
| `--script` | | The Lua script for every session whose line in the accounts file names none |
| `--dats` | | The folder with [the dat files](getting-started.md#the-dat-files). `none` does without |
| `--accounts` | | A file of accounts |
| `--clients` | | How many of its accounts to use |
| `--launch-delay` | | Seconds from one login to the next |
| `--log-level` | | The least that is logged: `trace`, `debug`, `information`, `warning`, `error`, `critical` or `none` |
| `--help`, `--version` | | What they say |

A long name can be written in any case. A short one can't: `-p` is the port and `-P` the password.

## While it runs

Type a command and press Enter:

| Command | Does |
|---|---|
| `/scripts` | Lists the sessions: account, character, script, and how the script is doing |
| `/script <file>` | Every session stops its script and runs this one. The same file again reloads it |
| `/script -stop` | Every session stops its script |
| `/logout` | Logs every session out |
| `/quit` | Logs the sessions out one by one and ends the program. `/quit 0.2` leaves 0.2 seconds between them |

`/script` and `/logout` can be for one session: `/script -character "My Character" hunt.lua`, `/logout -account first`.

You can't chat from here. That is the [terminal client's](terminal.md) part, or a script's.

## When the connection is lost

The session logs in again, enters the world with the same character, and starts its script from the top. It waits 5 seconds before the first try and longer before each one after, up to a minute. It does the same when the server is full or still has the character from before.

It gives up when the server says no for good, such as to a wrong password. A script that calls `logout()` ends its session too.

The program ends with the last session. Its exit code is 0 when every session ended as asked, 1 when one failed, and 2 when the command line or the accounts file couldn't be used.

## The server's questions

A script answers them with a [`confirmation`](scripting/events.md) handler. Without one the answer is no, and the log says so.

## The log

`serilog.json`, beside the program, says what is logged, how a line looks and where it goes. A copy in the folder you start from comes first. This part of it logs one session at `Warning` and the rest at `Information`:

```json
"MinimumLevel": {
  "Default": "Information",
  "Override": { "first": "Warning" }
}
```

What a script prints is under `<account>/script`.

## Load tests

- **Leave the server time between logins.** An ACE server fell behind with one every half second, and refused hundreds. With one every 4 seconds it refused none.
- **The dat files take memory.** With 150 sessions in one place it was 894 MB with them and 329 MB without. Sessions that see many characters take the most.
- `scripts/testing/stay-in-world.lua` holds sessions open. `scripts/loadtest.lua` sets characters up and has them fight, for which the accounts need the right to use server commands.
