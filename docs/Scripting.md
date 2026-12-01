# Scripting

A character can run a Lua script while it is in the world. The engine is in `Source/Mag-ACClient.Core/Scripting`, so the CLI and the TUI run the same scripts.

**Status:** the engine runs, with functions for what Core can already do: chat, looking around, moving items, examining, and answering the server's questions. It can't yet use, give, cast, fight, trade or move. Examples are in `scripts/`.

## Running one

| Client | How |
|---|---|
| CLI | `-script <file>` for every session, or a fourth column in the accounts file for one. While it runs, `/script <file>`, `/script -stop` and `/scripts` at the command input ([CLI plan](Mag-ACClient-cli.md#chat-and-slash-commands)) |
| TUI | `-script <file>`. On the input line, `/script <file>`, `/script -stop`, and `/script` alone to see how it is doing |

- A script starts when its character is in the world, and from the top again each time the character comes back after a lost connection.
- The file is read each time it starts, so giving the same file again reloads it.
- A relative path is from the working directory.
- What a script prints goes to the log, under the logger named `<account>/script`.

## Lua in one page

Lua is a small language. [Programming in Lua](https://www.lua.org/pil/contents.html) is the book, and the [5.2 manual](https://www.lua.org/manual/5.2/) the reference; 5.2 is the version this engine runs.

```lua
-- A comment runs to the end of the line.
local name = "Bob"              -- local: known only in this file or block. Always write it.
local count = 3                 -- numbers have one type
local ready = true              -- true, false, and nil for "nothing"

print("Hello " .. name)         -- .. joins text

if count > 2 and ready then     -- and, or, not; ~= is "not equal"
    print("many")
elseif count == 0 then
    print("none")
else
    print("few")
end

for i = 1, 3 do print(i) end    -- counts 1, 2, 3

local list = { "a", "b", "c" }  -- a list. The first item is list[1], and #list is how many
for i, item in ipairs(list) do print(i, item) end

local thing = { name = "Sword", value = 50 }    -- a table with named fields
print(thing.name, thing.value, thing.missing)   -- a field that isn't there is nil

local function double(x)        -- a function
    return x * 2
end

while true do                   -- loops until break
    if double(count) > 4 then break end
    count = count + 1
end
```

- Only `false` and `nil` count as false. `0` and `""` are true.
- A function can return several values: `local ok, why = inventory.drop(item)`.
- `require("common")` runs `common.lua` from the script's folder once and returns what it returned. That is how scripts share code.

## How a script runs

- **From the top, in order.** A call that has to wait, such as `sleep` or anything that asks the server, pauses the script until it is done. Nothing else is held up, however many sessions there are.
- **Events come to handlers.** `on("chat", function(message) ... end)` asks to be told. A handler runs while the rest of the script is waiting, or after it has reached its end.
- **One piece at a time.** A handler never runs in the middle of other code, only while that code waits. Events are handled one after another, in the order they came.
- **It ends** when it reaches its end with no handlers left, when it calls `logout()`, when it is stopped, or on an error. With handlers it stays, listening.
- **An error stops it**, and the log names the file and line: `walk.lua:12: attempt to index a nil value`. The character stays in the world. In the CLI a session that ends with a failed script makes the exit code 1.
- **`pcall`** runs a function and catches its error, for a script that would rather carry on.
- Each script has a Lua state of its own and can't reach another session's.

**What a function gives back**

- Looking for something returns it, or `nil` when there is none.
- Asking the server for something returns `true`, or `false` and the reason.
- Only a call that is wrong in itself, such as a number where a name belongs, is an error.

## Functions

**The script**

| Function | Does |
|---|---|
| `print(...)` | Writes to the log, at information |
| `log.debug(text)`, `log.info`, `log.warn`, `log.error` | Writes to the log at that level |
| `sleep(seconds)` | Waits. Fractions are fine |
| `on(event, handler)` | Calls `handler` with each event of that kind. `on(event, nil)` stops |
| `wait_for(event, seconds)` | Waits for the next event of that kind and returns it, or `nil` when the time is up. Without `seconds` it waits as long as it takes |
| `logout()` | Takes the character out of the world and ends the script. In the CLI the session ends; in the TUI it goes back to the characters |
| `require(name)` | Loads `name.lua` from beside the script; `lib.common` is `lib/common.lua` |

**Events**

| Event | The handler gets | Its answer |
|---|---|---|
| `chat` | `kind`, `text`, and `sender`, `sender_id`, `channel` or `room` when there is one. `kind` is `speech`, `emote`, `tell`, `channel`, `room`, `servertext`, `transient`, `popup` or `error` | — |
| `confirmation` | `kind` and `text`: one of the server's yes-or-no questions. `kind` is `Fellowship`, `SwearAllegiance`, `AlterSkill`, `AlterAttribute`, `CraftInteraction`, `Augmentation` or `Yes_No` | Return `true` for yes; anything else is no |

- A script with a `confirmation` handler answers every question. Without one, the CLI answers no and the TUI asks the player.
- For `Fellowship` and `SwearAllegiance` the text is only the name of whoever asks.

**Chat**

| Function | Does |
|---|---|
| `chat.say(text)` | Says it aloud |
| `chat.tell(who, text)` | Tells one player, by name or as an object found below |
| `chat.emote(text)` | An emote |
| `chat.send(line)` | Does what typing the line in the retail client would: `/tell Bob, hi`, `/f hello`, `@acehelp`. Returns `true`, or `false` and what the retail client would say |

**The character**

| Function | Returns |
|---|---|
| `character.id()`, `character.name()`, `character.level()` | |
| `character.health()`, `character.stamina()`, `character.mana()` | As they are now. The most each can be needs the dat files, and isn't there |
| `character.position()` | `cell`, `x`, `y`, `z`, `heading` (degrees from north), `indoors`, and outdoors `north`, `east` and `coordinates` ("42.1N, 33.6E") |
| `character.attribute(name)` | The base number: `character.attribute("Strength")` |
| `character.skill(name)` | `training` (`trained`, `specialized`, ...), `ranks` and `bonus`, by ACE's name for the skill: `"MeleeDefense"` |
| `character.knows_spell(id)` | `true` or `false` |

**The world**

| Function | Returns |
|---|---|
| `world.objects(options)` | Everything around the character, nearest first |
| `world.find(name, options)` | The nearest thing with that name |
| `world.nearest(kind)` | The nearest thing of a kind |
| `world.get(id)` | The object with that ID, wherever it is |
| `appraise(object)` | What the server tells about it: `success`, `properties` (by ACE's names, such as `properties.Level`), `spells`, and a creature's `health` and `max_health`. `nil` and a reason if the server doesn't answer in 10 s |

- `options` is a table, and every part is optional: `{ partial = true, kind = "npc", within = 50 }`.
- **Names are matched as Mag-Tools matches them:** the whole name, whatever its case. With `partial = true`, a name that has the text in it will do when no whole name matches.
- **Kinds:** `player`, `monster`, `npc`, `vendor`, `portal`, `lifestone`, `door`, `corpse`, `container`, `item`, `unknown`.
- **An object** is a table: `id`, `name`, `kind`, `distance` in meters, `stack`, `value`, `burden`, and `container`, `wielder` and `slot` when it is held. It is what was known when the function returned, and doesn't change afterwards.
- Wherever a function takes an object, it takes the table or the ID.

**What the character carries**

| Function | Does |
|---|---|
| `inventory.items()` | What is in the pack and the side packs, by name |
| `inventory.equipped()` | What is worn and wielded |
| `inventory.find(name, options)` | One thing carried or worn, by name; `{ partial = true }` as above |
| `inventory.pick_up(object)` | Picks an item up into the main pack |
| `inventory.drop(object)` | Drops it on the ground |
| `inventory.move(object, container)` | Puts it in a side pack, or with no container in the main pack. That is also how something worn is taken off |

- The server answers one item request at a time. A second one sent before the answer returns `false, "busy..."`.

**Lua's own libraries:** `string`, `table`, `math`, `bit32` and `coroutine`, and the basic functions. There is no `io`, `os` or `debug`, and no `dofile` or `loadfile`: a script reads no files but the ones `require` finds beside it.

## Mag-Tools commands

Scripts call functions and don't type `/mt` lines. A function can hand back what it found and say why something failed, and a typed command can't. The functions do what [Mag-Tools' commands](https://github.com/Mag-nus/Mag-Plugins/wiki/Mag%E2%80%90Tools-Command-Line) do, and match names the same way. `/mt` lines for typing in the TUI can be put on top of the same functions later.

| Mag-Tools | Script | State |
|---|---|---|
| `/mt logoff`, `/mt quit` | `logout()` | Done |
| `/mt select[p] item` | `inventory.find`, `world.find`: a script holds what it found, and there is no selection | Done |
| `/mt drop[p] item` | `inventory.drop(inventory.find(name))` | Done |
| `/mt loot[p] item` | `inventory.pick_up(object)` for an item on the ground | Done. From a corpse or chest it needs `use`, to open it |
| `/mt dequip[p] item` | `inventory.move(item)` | Done |
| `/mt click yes`, `/mt click no` | `on("confirmation", ...)` | Done |
| `/mt use[p] item [on target]`, `usei`, `usel`, `use closestnpc` ... | `use(object)`, `use(object, target)`; `world.nearest("npc")` picks the target | Not yet: Core doesn't send use |
| `/mt equip[p] item` | `inventory.wield(item)` | Not yet: the retail client picks the slot, and that isn't derived |
| `/mt give[p] item to target` | `give(item, target)` | Not yet |
| `/mt cast[p] spell [on target]` | `cast(spell, target)` | Not yet. Spells' names are in the dat files |
| `/mt combatstate`, `/mt attack_melee` | | Not yet |
| `/mt fellow ...`, `/mt trade ...`, `/mt vendor ...` | | Not yet |
| `/mt face`, `/mt jump`, `/mt movement` | | Not yet: Core can't move a character |
| `/mt autopack`, `/mt opt ...`, `/mt dumpspells` | Mag-Tools' own features and settings | Not planned as commands. A script can do what autopack does once `use` and movement are in |
| `/mt send`, `/mt click x y`, `/mt get xy`, `/mt client minimize` | Keys, the mouse and the window | Not applicable: these clients have no window |

## How it is built

- **[Lua-CSharp](https://github.com/nuskey8/Lua-CSharp) 0.5.8** (the `LuaCSharp` package), a Lua 5.2 interpreter in C#. It is pre-1.0.
  - A C# function called from Lua can await, which is what lets `sleep` and the server's answers pause a script without a thread.
  - Stopping a script cancels a token that the interpreter checks as it runs, so even `while true do end` stops. Tried: a waiting script and a busy one each stopped within 2 ms of being asked.
- **`Script`** runs one file for one `GameClient`: it reads the file, makes the state, runs the main part, and hands events to handlers. **`ScriptLibrary`** has the functions, and **`ScriptValues`** makes the tables.
- **Whoever runs the script gives it the server's messages** (`Script.OnMessage`), since a client's messages have one reader. The CLI's session and the TUI's loop each do.
- **One piece at a time** is a lock that the running code holds and lets go while it waits. A handler runs on a Lua thread of its own, because the main part may be in the middle of a wait.
- **`ObjectSearch`** and **`ObjectClasses`**, in Core, find things by place, name and kind. The TUI's lists use the same kinds.
- **Memory:** 1,000 states, each with the libraries open and a small script run, took 18.2 MB of managed memory: about 19 KB each.

**Checked:**

- **Over sockets, against the network tests' scripted server:** scripts that print and wait, talk, hear speech in a handler and with `wait_for`, answer the server's questions, find and move things, fail with the right file and line, and stop wherever they are.
- **In the CLI:** a session's script starts in the world and again after a drop; `logout()` ends the session; `/script` and `/scripts`; an unanswered question is answered no; the exit code.
- **In the TUI:** the command line's script, a question answered without a box, and `/script` typed.
- **Against an ACE server, 2026-12-01:** `scripts/look.lua` with one account read the character, 56 things nearby and an Olthoi's health, and logged out. Ten accounts ran a ticking script for two minutes, one had its script changed and another stopped while they ran, and all left on `/quit` with exit code 0 and no warnings.

**Not done:**

- The functions marked "not yet" above. `use` and `give` are next, then movement.
- Events for objects appearing and leaving, and for the character's own changes.
- A pool of values that scripts share.
- Limits on a script's memory or time. A script that loops without waiting holds one thread until it is stopped.
- A published Native AOT build with a script in it. Lua-CSharp says it needs no code generation at run time; that is untried here.
- 1,000 scripted sessions against a server. The 19 KB above is the states alone.
