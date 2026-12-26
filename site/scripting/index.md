---
title: Scripting
nav_order: 6
---

# Scripting
{: .no_toc }

A script plays a character for you: it fights, loots, trades, travels, or answers a tell. Scripts are written in Lua and run the same in both clients.

1. TOC
{:toc}

## What one looks like

```lua
-- Fights what comes near, and empties the corpses.
local emptied = {}

combat.mode("melee")

while true do
    local monster = world.nearest("monster")
    if monster and monster.distance < 4 then combat.attack(monster) end

    for _, corpse in ipairs(world.objects({ kind = "corpse", within = 5 })) do
        if not emptied[corpse.id] and container.open(corpse) then
            print("took", container.take_all())
            container.close()
            emptied[corpse.id] = true
        end
    end

    sleep(1)
end
```

New to Lua? [Lua in one page](lua.md) is enough to read and change the examples here. There are [ready-made scripts](samples.md) to start from.

## Running a script

| Client | How |
|---|---|
| [Headless](../headless.md) | `--script <file>`, or the last column of the accounts file. While it runs, `/script <file>`, `/script -stop` and `/scripts` |
| [Terminal](../terminal.md) | `--script <file>`. On the input line, `/script <file>`, `/script -stop`, and `/script` alone to see how it is doing |

- A script starts when its character is in the world, and from the top again each time the character comes back after a lost connection.
- **A script can also start at the character list,** and log in [the characters it wants](multiboxing.md#one-after-another).
  - In the headless client, name no character: `--script` without `--character` or `--character-index`, or a line with an empty third field in the accounts file (`account,password,,script`).
  - In the terminal client, type `/` on the list, and then `script <file>`.
- The file is read each time it starts, so giving the same file again reloads it.
- A path is from the folder you started the client in.
- What a script prints goes to the log, under `<account>/script`.

## How a script runs

- **From the top, in order.** A call that has to wait, such as `sleep` or anything that asks the server, pauses the script until it is done. Nothing else is held up, however many sessions there are.
- **Events come to handlers.** `on("chat", function(message) ... end)` asks to be told. A handler runs while the rest of the script is waiting, or after it has reached its end.
- **One piece at a time.** A handler never runs in the middle of other code, only while that code waits. Events and timers are handled one after another, in the order they came.
- **The character does one thing at a time.** What a second piece asks for meanwhile [is refused](#when-two-things-compete).
- **What it sends is spaced out.** Everything a script sends the server, such as chat, item requests and attacks, goes out at least the command delay after the one before, so a list of commands isn't sent in one burst.
- **It ends** when it reaches its end with no handlers or timers left, when it calls `logout()`, when it is stopped, or on an error. With handlers or timers it stays.
- **An error stops it**, and the log names the file and line: `walk.lua:12: attempt to index a nil value`. The character stays in the world. In the CLI a session that ends with a failed script makes the exit code 1.
- **A script that runs away is stopped,** with the file and line in the log: one whose code runs for 10 s without a wait, or that holds more than about 100 MB. `pcall` doesn't catch that. In a long calculation, a `sleep(0)` now and then is a wait.
- **`pcall`** runs a function and catches its error, for a script that would rather carry on.
- Each script has a Lua state of its own and can't reach another session's, except through [`team`](multiboxing.md#together).

## When two things compete

One piece of a script picks something up, and at that moment another one attacks. What the character is doing goes on, and the second is refused at once: nothing is sent for it. What the player does with the client's keys counts too.

| While the character is | asking it to | gives |
|---|---|---|
| moving an item, buying or selling | move or use an item, buy or sell | `false, "You can only move or use one item at a time"` |
| | attack, cast or recall | `false, "YoureTooBusy"` |
| using something, casting or recalling | do any of these | `false, "YoureTooBusy"` |
| attacking | move or use an item | `false, "You cannot move or use an item while attacking"` |
| | attack | `false, "YoureTooBusy"` |

- These are the retail client's words, and `YoureTooBusy` is ACE's name for the server's "You're too busy!".
- **Wait a moment and ask again,** if it still matters:

```lua
-- Drinks a potion as soon as the character is free, or gives up after 5 seconds.
for try = 1, 10 do
    local ok, why = use("Health Elixir")
    if ok or why == "timed out" then break end
    sleep(0.5)
end
```

- **A fight leaves room.** Between the blows of an attack that repeats, items can be used and moved.
- **So does what takes many steps:** `container.take_all`, `inventory.wear`, `unlock`, `corpse.recover`, `travel.portal` and `travel.to`. Something else can come between two of them.
- **Moving isn't refused,** as in the retail client: `movement.go_to` and the others end what the character is doing.

## What a function gives back

- Looking for something returns it, or `nil` when there is none.
- Asking the server for something returns `true`, or `false` and the reason.
- Only a call that is wrong in itself, such as a number where a name belongs, is an error.

```lua
local ok, why = inventory.drop("Pyreal")
if not ok then print("still have them: " .. why) end
```

- A name can have a `*` in it for any text: `"Corpse of*"`, `"*Healing Kit*"`. Its case doesn't matter.
- An argument called `options` is a table, and every part of it can be left out: `{ timeout = 30 }`.
