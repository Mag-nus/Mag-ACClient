# Scripting

A character can run a Lua script while it is in the world, and an account one that goes through its characters. The engine is in `Source/Mag-ACClient.Core/Scripting`, so the CLI and the TUI run the same scripts.

**Status:** the engine runs, with functions for what Core can already do: chat, looking around, moving, going to an object or a place on the map and following somebody, going through portals and recalling, wearing, using, splitting, giving and salvaging items, crafting and tinkering, changing outfits, unlocking doors and chests, looting by rules, buying and selling, examining, melee and missile attacks, casting spells and the spell in a wand, and choosing the best spell for it, watching the character's health and enchantments, hearing of what comes, goes, hurts it or changes, spending its experience and skill credits, answering the server's questions, trading, fellowships, allegiances, keeping values for the next run, reading and writing files, going by a Virindi Tank loot profile, going from one of the account's characters to the next, and working together with the other scripts of the same CLI. The load test doesn't move yet: it attacks only what is within about 4 m, and moves on by teleport when nothing is. [Scripts](#scripts-in-the-repo) are in `scripts/`, and `scripts/loadtest.lua` is the load test.

## Running one

| Client | How |
|---|---|
| CLI | `--script <file>` for every session, or a fourth column in the accounts file for one. While it runs, `/script <file>`, `/script -stop` and `/scripts` at the command input ([CLI plan](Mag-ACClient-cli.md#chat-and-slash-commands)) |
| TUI | `--script <file>`. On the input line, `/script <file>`, `/script -stop`, and `/script` alone to see how it is doing |

- A script starts when its character is in the world, and from the top again each time the character comes back after a lost connection.
- **A script can also start at the character list,** and log in the characters it wants: see [Going through characters](#functions).
  - In the CLI, leave the character out: `--script` without `--character` or `--character-index`, or an accounts file line with an empty third field (`account,password,,script`).
  - In the TUI, type `/` on the list, and then `script <file>`.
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
- **One piece at a time.** A handler never runs in the middle of other code, only while that code waits. Events and timers are handled one after another, in the order they came.
- **What it sends is spaced out.** Everything a script sends the server, such as chat, item requests and attacks, goes out at least the command delay after the one before, so a list of commands isn't sent in one burst.
- **It ends** when it reaches its end with no handlers or timers left, when it calls `logout()`, when it is stopped, or on an error. With handlers or timers it stays.
- **An error stops it**, and the log names the file and line: `walk.lua:12: attempt to index a nil value`. The character stays in the world. In the CLI a session that ends with a failed script makes the exit code 1.
- **`pcall`** runs a function and catches its error, for a script that would rather carry on.
- Each script has a Lua state of its own and can't reach another session's, but through [`team`](#functions).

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
| `now()` | Seconds since the script started, with fractions |
| `every(seconds, function)` | Calls the function again and again, each time that long after its last call ended. Returns a function that stops it |
| `command_delay(seconds)` | Sets the least time between two things the script sends the server; without a number it returns it. It starts at 0.1 |
| `on(event, handler)` | Calls `handler` with each event of that kind, along with the handlers already there. Returns a function that takes this one away. `on(event, nil)` takes them all away |
| `wait_for(event, seconds)` | Waits for the next event of that kind and returns it, or `nil` when the time is up. Without `seconds` it waits as long as it takes |
| `logout()` | Takes the character out of the world and ends the script. In the CLI the session ends; in the TUI it goes back to the characters |
| `require(name)` | Loads `name.lua` from beside the script; `lib.common` is `lib/common.lua` |

**Events**

| Event | The handler gets | Its answer |
|---|---|---|
| `appear` | The thing that has come into view, as an [object](#functions) with its `kind`, `name` and `distance`: a player walks up, a monster is born, an item is dropped | — |
| `appraise` | What `appraise` returns, and `name`: the server has told about something that a script or the player examined | — |
| `avoid` | The character avoided an attack. `kind`: `evaded` for a blow or a shot, `resisted` for a spell. `attacker`: its name | — |
| `change` | `kind`, `before` and `now`: something about the character, or how many it has of an `item`. The kinds are below | — |
| `chat` | `kind`, `text`, and `sender`, `sender_id`, `channel`, `room` or `error` (ACE's name for a numbered error, such as `YoureTooBusy`) when there is one. `kind` is `speech`, `emote`, `tell`, `channel`, `room`, `servertext`, `transient`, `popup` or `error`. `type`: the retail client's kind of line, which decides its color, by ACE's name, such as `Magic` or `Combat` | — |
| `close` | The corpse, chest or vendor whose window has closed, as an object | — |
| `confirmation` | `kind` and `text`: one of the server's yes-or-no questions. `kind` is `Fellowship`, `SwearAllegiance`, `AlterSkill`, `AlterAttribute`, `CraftInteraction`, `Augmentation` or `Yes_No` | Return `true` for yes and `false` for no. Return nothing to leave the question alone |
| `death` | `text`: the line the server sends a character that has died, such as "Frozen Wight Sorcerer's attack stops you cold!" | — |
| `fellowship` | `kind`, `fellowship` (its name), and `player` and `player_id`: somebody, the character too, came into the character's fellowship or left it, or leads it now | — |
| `hit` | The character has hurt something. `target` (its name), `target_id` when that is what is selected, `damage`, and `critical`. A blow or a shot has `damage_type`, and `part`, the damage as a part of the target's health from 0 to 1; a spell has `spell`. A blow that kills is only a `kill` | — |
| `hurt` | An attack has hurt the character. `attacker` (its name), `damage`, `critical`, and `health`, what is left. A blow or a shot has `damage_type` and `part`, such as `Slash` and `Head`; a spell has `spell`, its name, also one that drains health | — |
| `kill` | The character killed something. `text`: the server's line for it, which has the creature's name in it. `creature` and `creature_id`, when it was the one the character last attacked or cast on | — |
| `leave` | The thing that is gone, as an object without `distance`: it died, was picked up, logged out or went through a portal, or the character has left it far behind | — |
| `login`, `logout` | `id` and `name` of the character that has entered or left the world. Only for a script that started at the character list | — |
| `miss` | An attack of the character's did nothing. `kind`: `evaded` or `resisted`. `target`, and `target_id` when that is what is selected | — |
| `move` | A thing around the character has moved: the object, with its new `distance` and `position` | — |
| `open` | The corpse, chest or vendor whose window has opened, as an object. What is in it is known by then | — |
| `portal` | The character has gone into a portal, or something else takes it away. `teleport` comes when it has arrived | — |
| `property` | `name`, `before` and `now`: one of the character's properties has changed, by ACE's name for it, such as `CoinValue` or `NumDeaths`. A side that it doesn't have is missing | — |
| `select` | The object that is selected now, or `nil` when none is | — |
| `team` | `from`, `from_id` and `script`: whose script sent the character's script a message, with `team.say` or `team.tell`. `message`: what it sent. `to_all`: whether it went to the whole team | — |
| `teleport` | `position`, as `character.position()` has it. The character has arrived somewhere: through a portal, by a recall or a spell, after its death, or because somebody else took it there | — |
| `trade` | `kind`, and with it `player` and `player_id`, `item` and `item_id`, `side` or `reason`: a change to the character's trade with another player | — |
| `update` | A thing that the client knows is different: its name, value, uses, stack or wielder, for one, or a door that has opened (`open`) or a chest that is locked now (`locked`). The object as it is now | — |

- **An event goes to its handlers one after another,** in the order they were set. So scripts loaded together with `require` can each listen to `chat`.
- A script with a `confirmation` handler gets every question first. The first handler that returns something answers it, and the others still hear it. One that no handler returns anything for goes on as if there were no handler: the CLI answers no, and the TUI asks the player.
- The question about a craft that `craft` has begun goes to no handler: `craft` answers it. A handler's yes to any other craft goes out half a second later, because ACE often refuses one that comes at once.
- For `Fellowship` and `SwearAllegiance` the text is only the name of whoever asks.
- **`appear` and `leave`** tell only of what happens while the script listens. For what is around already there is `world.objects()`. After a teleport everything around the character appears.

```lua
on("appear", function(thing)
    if thing.kind == "player" then
        print(thing.name .. " is here, leaving")
        logout()
    end
end)
```

  - It is the server that decides how near is in view: about 100 m on the land, and less in a dungeon.
  - The server doesn't say when something walks out of view, so there is no `leave` for that. If it comes back it appears again.
  - `leave` for what the character has left behind comes about half a minute later.
- **A `change` event's `kind`:**
  - `health`, `stamina`, `mana`, `level` and `experience` (all that it has ever earned): `before` and `now`.
  - `raised`: `name` is the skill, the attribute or the vital that was raised, and `before` and `now` are its ranks. `trained`: `name` is a skill, and they are `untrained`, `trained` or `specialized`.
  - `spell`: the character has learned a spell, or with `learned` false forgotten it. `spell` is its number, and `name` its name with the dat files.
  - `item`: `item` and `item_id` are what it is about. `before` is 0 when it is new, and `now` is 0 when it is gone. Putting something on, or in another pack, is no change.
  - `enchantment`: a spell has begun on the character or been cast again, or has ended, with `ended` false or true. It has what `character.enchantments()` has: `name`, `spell`, `beneficial` and `time_left`. The server says so 10 to 16 s after the time has run out.
- **A `trade` event's `kind`:**
  - `opened`: a trade is open with `player`.
  - `added`, `removed`: `item` is offered, or no longer offered, on `side`: `own` or `partner`.
  - `accepted`, `declined`: `player` accepts what is offered, or takes that back. The server says so for the character itself too.
  - `failed`: the character can't offer `item`, for `reason`.
  - `completed`: the trade went through. A `reset` follows, and the trade stays open for another. It is also a `chat` event, with the error `TradeComplete`.
  - `cleared`: a trade both had accepted didn't go through. Nothing is offered any more.
  - `reset`: the offers and acceptances are cleared, by a player or after a trade that went through.
  - `closed`: the trade is over. Its `reason` says little: ACE sends 1 and 2, which show as `NoMem` and `BadParam`.
- `player` and `item` are names, and are missing when the client doesn't know the object. `player_id` and `item_id` are always there. `reason` is ACE's name for a numbered error, such as `AttunedItem`.
- **A `fellowship` event's `kind`:**
  - `joined`: the character is in a fellowship now. `player` is its leader.
  - `added`, `left`, `dismissed`: `player` has come, has left, or was put out by the leader. When it is the character itself, it is in no fellowship any more.
  - `leader`: `player` leads it now.
  - `disbanded`: `player`, its leader, has ended it.

- **`move` and `update` come often.** In a busy place that is many a second, so do little in their handlers. For one thing's place now and then, ask with `world.position`.
- **`hit`, `miss` and `avoid` go by names,** since the server says only what a creature is called. `target_id` is a guess: what is selected, when it has that name.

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
| `character.health()`, `character.stamina()`, `character.mana()` | As they are now |
| `character.max_health()`, `character.max_stamina()`, `character.max_mana()` | The most each can be now, with the enchantments on the character. `nil` without the dat files: see `--dats` |
| `character.enchantments()` | What does something to the character now, as a list: `spell` (its number), `name` (with the dat files), `power`, `beneficial`, and `time_left` in seconds, which one that doesn't end hasn't got |
| `character.time_left(spell)` | How many seconds the character still has what a spell gives, by name or number: `character.time_left("Strength Self I")`. 0 when it hasn't |
| `character.position()` | `cell`, `x`, `y`, `z`, `heading` (degrees from north), `indoors`, and outdoors `north`, `east` and `coordinates` ("42.1N, 33.6E") |
| `character.attribute(name)` | Two numbers, the base and what it is now with the enchantments on it: `local base, now = character.attribute("Strength")` |
| `character.skill(name)` | By ACE's name for the skill, such as `"MeleeDefense"`: `name`, `training` (`untrained`, `trained` or `specialized`), `ranks` (what it was raised by), `bonus` (what it started with), `base` and `current` (without and with the enchantments), and for an untrained one `train_cost` in skill credits. `base`, `current` and `train_cost` take the dat files |
| `character.skills()` | All of them, as a list of the same tables |
| `character.spells()` | The spells the character knows, as a list: `spell` (its number), and with the dat files `name`, `school`, `level` (1 to 8), `mana`, `power`, `duration` in seconds, and `target` (`"self"`, `"creature"`, `"item"` or `"portal"`) |
| `character.knows_spell(spell)` | `true` or `false`, by the spell's name or number |
| `spell_info(spell)` | The same table as in `character.spells()`, for any spell, by name or number: `spell_info(2).name`. `nil` and why for one there isn't |
| `character.option(name)` | Whether the character has an option on, by the name `/config` takes: `character.option("AutoRepeatAttack")` |
| `character.option(name, value)` | Turns the option on or off, as the retail client's options panel does: `character.option("AutoAcceptFellowRequest", true)`. The server keeps it for the character |
| `character.options()` | Every option, as a table of names to `true` or `false` |
| `character.posture()` | `"stand"`, `"crouch"`, `"sit"` or `"lie"`; `nil` without the dat files. See Resting |
| `character.property(name)` | One of the character's properties by ACE's name, such as `character.property("NumDeaths")`. `nil` when it doesn't have it |
| `character.properties()` | All that the server has told, as a table by those names |
| `character.burden()` | Two numbers: how much it carries, and how much it can before it slows down |
| `character.vitae()` | The penalty for dying, from 0 for none: 0.05 is 5% |
| `character.in_portal_space()` | `true` from the server's teleport until the character has arrived |

- **Lua passes a second value on only at the end of a list.** `print("Strength", character.attribute("Strength"))` shows both numbers, and `print(character.attribute("Strength"), "Strength")` only the base.
- **`time_left` counts any spell of the same kind that is as strong or stronger.** With Strength Self VI on, there is no need for Strength Self I, and the time is VI's. One that doesn't end gives `math.huge`. For a name that no spell has, or a name without the dat files, it is `nil` and why.
- Of several spells of one kind only the strongest works, so `character.enchantments()` has only that one. The penalty for dying isn't in it, and nor are spells on an item itself, such as Impenetrability on a coat: `character.time_left` counts one that the character cast on itself since it logged in. What worn or wielded items give the character is, without a `time_left`.
- The time runs down to 0 a while before the server ends the spell: 10 to 16 s in the retail captures.

**Spending experience and skill credits**

| Function | Does |
|---|---|
| `character.experience()` | `total`, `unspent`, and `to_next_level`, which the last level hasn't got |
| `character.skill_credits()` | The credits that are left to spend |
| `character.raise_cost(name, points)` | What it takes to raise something by so many points, or by one: `character.raise_cost("Strength", 10)`. `nil` and why when it can't be raised by as many |
| `character.raise(name, points)` | Raises it, and waits until the server has: `character.raise("MeleeDefense", 5)` |
| `character.train(skill)` | Trains a skill, and waits until the server has: `character.train("Healing")` |

```lua
-- Spends what there is on whichever of these is cheapest, a point at a time.
while true do
    local best, least
    for _, name in ipairs({ "Endurance", "Health", "MeleeDefense" }) do
        local cost = character.raise_cost(name)
        if cost and (not least or cost < least) then best, least = name, cost end
    end
    if not best or not character.raise(best) then break end
end
```

- `name` is an attribute, a skill by ACE's name for it, or `"Health"`, `"Stamina"` or `"Mana"` for the most the character can have of it.
- **There is no way back.** The retail client asks its player before it trains a skill. A script isn't asked.
- `raise` asks for nothing unless there is enough for all the points. It sends them ten at a time while there are as many and then one at a time, as the retail client's two buttons do.
- Both return `true`, or `false` and why: `"That takes 4459 experience, and the character has 100 to spend"`, `"Item Enchantment isn't trained"`, or `"timed out"`. They wait 10 s at most, or as `{ timeout = 30 }` after the other arguments says.
- They take the dat files, which have the costs: see `--dats`. Specializing a skill isn't something the retail client asks for: that is done in the world, at a temple.

**The world**

| Function | Returns |
|---|---|
| `world.objects(options)` | Everything around the character, nearest first |
| `world.find(name, options)` | The nearest thing with that name |
| `world.nearest(kind)` | The nearest thing of a kind |
| `world.get(id)` | The object with that ID, wherever it is |
| `world.position(object)` | Where it is, as `character.position()` has it. `nil` for what isn't in the world by itself, such as an item in a pack |
| `world.select(object)` | Selects it, as a player does by clicking on it. `world.select(nil)` selects nothing |
| `world.selected()` | What is selected, by the script or by an attack, or `nil`. What the terminal client's player looks at isn't selected |
| `server.name()`, `server.players()`, `server.max_players()` | What the server says of itself when an account logs in. The numbers aren't updated after that |
| `appraise(object)` | What the server tells about it: `success`, `properties` (by ACE's names, such as `properties.Level`), `spells` (an item's own) and `enchantments` (those cast on it), a creature's `health` and `max_health`, and an item's [numbers](#functions), such as `max_damage`. `nil` and a reason if the server doesn't answer in 10 s |

- `options` is a table, and every part is optional: `{ partial = true, kind = "npc", within = 50 }`.
- **Names are matched as Mag-Tools matches them:** the whole name, whatever its case. With `partial = true`, a name that has the text in it will do when no whole name matches.
- **A name with a `*` in it is a pattern**, in which each `*` stands for any run of characters: `"Relic*"`, `"*Boots*"`.
- **Selecting something asks the server about it,** as in the retail client: a creature's or a player's health, or the mana of an item the character has.
- Things more than 1 km off are left out: after a teleport the client still knows what it left behind for a while. `world.get` finds those too.
- **Kinds:** `player`, `monster`, `npc`, `vendor`, `portal`, `lifestone`, `door`, `corpse`, `container`, `item`, `unknown`.
- **An object** is a table: `id`, `name`, `kind`, `wcid` (its weenie class ID, the number that says what it is on the server), `type` (the server's item type by ACE's name, such as `ManaStone`, `MeleeWeapon`, `Armor` or `Gem`), `distance` in meters, `use_radius` (how near the server wants the character to be to use it, in meters, if it says), `stack`, `value`, `burden`, `material` (such as `Iron`) and `workmanship` when it has them, `spell` (the number of the spell in it, such as a wand's) when it has one, `house_owner` (a character's `id`) when it belongs to somebody's house, `hook` (`"wall"`, `"floor"`, `"ceiling"`, `"yard"` or `"roof"`) for a house's hook and for what can be put on one, and `container`, `wielder` and `slot` when it is held. It is what was known when the function returned, and doesn't change afterwards.
- Wherever a function takes an object, it takes the table or the ID. The `inventory` functions that act on an item also take its name or a pattern.

**What the character carries**

| Function | Does |
|---|---|
| `inventory.items()` | What is in the pack and the side packs, by name |
| `inventory.equipped()` | What is worn and wielded |
| `inventory.find(name, options)` | One thing carried or worn, by name; `{ partial = true }` as above |
| `inventory.pick_up(object, options)` | Picks an item up. `options` may have `timeout`: how long to wait for the server's answer, 30 s if not given |
| `inventory.drop(item, options)` | Drops it on the ground, or `{ amount = 5 }` of a stack |
| `inventory.move(item, container)` | Puts it in a side pack or in the container that is open, or with no container in the main pack |
| `inventory.split(item, amount, container)` | Takes so many of a stack for a new one, and returns the new one: `inventory.split("Arrow", 50)`. It goes in the side pack given, or with none wherever there is room |
| `inventory.merge(item, stack, options)` | Puts a stack on another of its kind, or `{ amount = 5 }` of it, as many as there is room for |
| `inventory.salvage(items, options)` | Breaks an item, or each in a list of items, down into bags of salvage. It returns `true` and what that made |
| `inventory.equip(item, options)` | Wears or wields something from the pack, as the retail client does when its player uses the item. By name, it is the first match that isn't already on. `{ hand = "left" }` or `{ hand = "right" }` says which hand holds a weapon |
| `inventory.dequip(item)` | Takes off something worn or wielded, into the packs |
| `inventory.outfit()` | What is worn and wielded, as a list to keep: `id`, `name`, and `hand = "left"` for a weapon in the left hand |
| `inventory.wear(outfit, options)` | Changes into such a list: takes off everything else, and puts on what isn't on yet. `options` may have `timeout`: 120 s if not given |

- The server answers one item request at a time. A second one sent before the answer returns `false, "busy..."`.
- **What is picked up goes where the retail client puts it:** on a stack of the same thing with room for all of it, or else in the main pack, or else in the first side pack with room. When all are full nothing is sent, and the answer is `false, "First is completely full!"`, with the character's name.
  - Where more than one stack or side pack would do, the client may choose another than retail: it doesn't keep the order of the slots.
- **`equip` does what a double-click does in the retail client:**
  - Clothing and armor go on wherever they fit. If something worn is in the way, nothing is sent and the answer is `false, "You must remove your Leather Boots to wear that"`.
  - A weapon goes in the hand. What is in the way is put in the pack first, one request at a time: the weapon in the hand, a shield if the new weapon needs both hands, or ammunition of the wrong kind.
  - Ammunition goes to its weapon: the whole stack, or as much as there is room for when the character has the same kind on. Another kind that is on goes to the pack first. Thrown weapons are added to those in the hand in the same way. The refusals are `"Cannot be used with Yumi"` and `"You cannot wield more Arrows"`.
  - A shield goes on the arm, in place of the one there. With a bow, a two-handed weapon or a caster in the hand the answer is `"A shield may not be worn with the Yumi"`.
  - Jewelry goes where nothing is, a ring or a bracelet on the right side first. Nothing is taken off for it: `"You're already wearing jewelry on both hands."`.
- **A weapon in each hand:** `inventory.equip("Dagger", { hand = "left" })` does what dropping the dagger on the shield's place does in the retail client. Only a melee weapon for one hand can go there. A shield or a weapon that is there goes to the pack first. To move a weapon from one hand to the other, name it by its table or its ID.
- **An outfit** can be kept for later runs with `saved.set`, since an item keeps its ID. You can also write one yourself, with names: every name is for one item, and what is already on is taken first.

```lua
-- Put your melee gear on, run this once, and then change back into it from any script of this character.
saved.set("melee", inventory.outfit())

inventory.wear({ "Yumi", "Arrow", "Leather Cap" })     -- only these three
inventory.wear({ "Short Sword", { name = "Dagger", hand = "left" }, "Leather Cap" })

local ok, why = inventory.wear(saved.get("melee"))
if not ok then print(why) end                          -- "Yumi: the character carries nothing of that name; ..."
```

  - `wear` returns `true` when all of the list is on. Otherwise it does what it can and returns `false` and what is wrong with each item. Everything else comes off, so a list with a name misspelled leaves that place empty.
  - Taking things off needs room in the packs.
- **Nothing is moved, dropped, split, merged or put on** from when an attack is sent until the server says its first blow is over. Something offered in a trade isn't dropped or merged, and nothing goes in a pack that is offered.
- **`split` returns the new stack,** a table like any other object, or `false` and why. It has to leave some in the old stack.

```lua
-- Break everything down that is made of something and cost little.
local things = {}
for _, item in ipairs(inventory.items()) do
    if item.material and item.workmanship and item.value < 5000 then table.insert(things, item) end
end

local ok, made = inventory.salvage(things)
if ok then
    for _, one in ipairs(made) do print(one.units .. " " .. one.material) end
else
    print("not salvaged: " .. made)
end
```

- **What is salvaged is gone,** and `salvage` asks nothing: the script has decided. Pick by `material`, `workmanship`, `value` and `name`.
  - It takes a salvaging tool (an Ust) in the packs, and finds it by itself.
  - What it made is a list with `material`, `units`, `workmanship` and `skill`, an entry for each material. The bags are in the packs when it returns.
  - An item of no material, a full bag and an item marked as retained can't be salvaged. If one of those is in the list, nothing is sent.
  - Different materials go one after another, half a second each, unless the character's option `SalvageMultipleMaterialsAtOnce` is on.
  - `options` may have `timeout`, for each call: 10 s if not given. An ACE server that takes none of the items doesn't answer, and that ends in `"timed out"`.

**Corpses and chests**

| Function | Does |
|---|---|
| `container.open(object, options)` | Opens a corpse or a chest, and waits until what is in it is known: `container.open("Corpse of Drudge")` |
| `container.items()` | What is in the one that is open, and in the packs in it. Empty when none is open |
| `container.take(item, options)` | Takes something out of it into the character's packs, as `inventory.pick_up` does: `container.take("Pyreal")` |
| `container.take_all(options)` | Takes everything out of it. Returns `true` and how many things it took, or `false`, why and how many |
| `container.close(options)` | Closes it |
| `container.current()` | The one that is open, or `nil` |

```lua
if container.open("Corpse of Drudge") then
    for _, item in ipairs(container.items()) do
        if item.value >= 1000 then container.take(item) end
    end
    container.close()
end
```

- By name, `open` takes the nearest such container. `options` may have `timeout`: 30 s if not given.
- `open` returns `true`, or `false` and why: the server's line (`"You do not yet have the right to loot the Corpse of Drudge."`), `"The Chest is locked"`, its error, or `"timed out"`. One that is open already stays open.
- **One is open at a time.** Opening another closes the first. So does walking away from it, as in the retail client.
- For a corpse out of reach the server walks the character over, in a straight line. From further off go there first: `movement.go_to(corpse, { within = 1.5 })`.
- A corpse appears a while after the `kill` event, so a script looks for it again for some seconds. `scripts/hunting/hunt.lua` does.
- A locked chest is unlocked first with `unlock` (below). A house's chests and hooks are opened like any other container (below, under the character's house).

**Books, contracts and quests**

| Function | Returns |
|---|---|
| `book.read(object, options)` | A book, a note or a sign: `name`, `pages`, a list of `{ text, author }`, `max_pages`, and when somebody inscribed it `inscription` and `scribe`. `nil` and why when there is nothing to read |
| `contract.list()` | The contracts the character has, as the retail client's quest panel shows them |
| `contract.abandon(contract, options)` | Gives one up, by its table, its `id` or its name: `true`, or `false` and why |
| `quest.list(options)` | The quests the character has done, and when each can be done again. `nil` and why when the server doesn't tell |

```lua
for _, page in ipairs(book.read("Letter From Home").pages) do print(page.text) end

for _, one in ipairs(contract.list()) do
    print(one.name, one.status, one.progress)
end

for _, one in ipairs(quest.list() or {}) do
    if one.ready then print(one.name .. " can be done again") end
end
```

- **A contract** has `id`, `status` (`"available"`, `"in_progress"` or `"done"`), `count` and `progress` for one that is counted (`7` and `"7/20 Tuskers"`), `repeats_in` in seconds for one that is done for now, and `ends_in` for one with a time limit. With the dat files it also has `name`, `description`, who gives it (`start`) and takes it (`finish`), and where: `start_position`, `finish_position` and `area_position`, which `movement.go_to` takes.
- **A quest** has `name` (the server's own, such as `"stipendtimer_monthly"`), `message`, `solves`, `max_solves` when there is a limit, `solved_ago` in seconds, `ready`, and `ready_in` in seconds, which one that can't be done again hasn't got.
- `quest.list` is for ACE servers, and only for those that let players use `/myquests` (`quest_info_enabled`). Retail had nothing like it. It goes by the computer's clock, so a clock that is off shifts `ready`.
- `options` may have `timeout`: 60 s for a book, and 10 s for the others.

**The character's house**

| Function | Returns |
|---|---|
| `house.info()` | The character's house, or `nil` without one: `type` (`"apartment"`, `"cottage"`, `"villa"` or `"mansion"`), `rent`, `rent_paid`, `rent_due_in` in seconds, and `position` |
| `house.sign(sign, options)` | What a house's sign says: `type`, `price`, `rent`, `rent_paid`, `min_level`, and `owner` and `owner_id` when somebody has it. `nil` and why when it can't be read |
| `house.pay_rent(sign, options)` | Pays all that is owed for this period with what is in the packs: `true`, or `false` and why |
| `house.containers()` | The chests and hooks of the character's own house that are near, nearest first |
| `house.guests(options)` | The guest list: each guest's `name`, `id` and whether they may use the chests (`storage`). The list also has `open`, `allegiance` and `allegiance_storage`. `nil` and why without a house |
| `house.add_guest(name, options)`, `house.remove_guest(name, options)` | Changes it: `true`, or `false` and why. With `storage = true` or `false` a guest may use the chests, or no longer |
| `house.add_allegiance(options)`, `house.remove_allegiance(options)` | The same for the character's whole allegiance |
| `house.set_open(open, options)` | Opens the house to everyone with `true`, or to its guests alone with `false` |
| `house.show_hooks(shown, options)` | Shows the empty hooks, or hides them |

```lua
-- Pay the rent when it is owed. The character stands near its house.
local home = house.info()
if home and not home.rent_paid then print(house.pay_rent()) end

-- Put everything called a gem in the first chest.
for _, box in ipairs(house.containers()) do
    if not box.hook then
        container.open(box)
        for _, gem in ipairs(inventory.items({ kind = "gem" })) do inventory.move(gem, box) end
        container.close()
        break
    end
end
```

- **Without a sign,** `sign` and `pay_rent` take that of the character's own house, when it is near. The server walks the character over in a straight line, so from further off go there first with `movement.go_to`.
- **`rent` and `price`** are lists of `{ name, wcid, amount, paid }`.
- **Rent in pyreals** is paid with coins when there are enough, and else with trade notes first, none of them worth more than what is still owed. If the character is short of anything, nothing is paid. Somebody else's rent is only paid with `others = true`.
- **In an apartment hall the neighbors' chests are called `Storage` too.** `house.containers()` has the character's own alone.
- **On a hook** goes one thing of the right `hook` kind, with `inventory.move(thing, hook)` while the hook is open. A hook can be opened while the hooks are shown. While they are hidden, using one uses what is on it.
- `options` may have `timeout`: 30 s for a sign and the rent, and 10 s for the others.
- Buying a house and giving one up aren't offered: they can't be undone, and the first costs a lot.

**The character's own corpse**

| Function | Does |
|---|---|
| `corpse.recover(options)` | Goes back to the character's last corpse, takes everything from it, and puts on again what the character wore when it died. Returns `true` and how many things it took, or `false`, why and how many |
| `corpse.deaths()` | The deaths whose corpse the character hasn't been back to, the last one first: `text`, `ago` in seconds, `position`, and `outfit` as `inventory.outfit()` gives it |
| `corpse.last_outside()` | Where the character last died outdoors, at any time. `nil` when it never did |
| `corpse.permit(player, options)` | Lets another player loot one of the character's corpses, for an hour. By name, or an object |
| `corpse.revoke(player, options)` | Takes that back |

```lua
on("death", function(death) log.warn(death.text) end)

wait_for("death")
print(corpse.recover())         -- waits for the lifestone, walks back, and dresses
```

- **`recover` walks**, by the options of `go_to` (`path`, `unlock`), so the corpse has to be in a place that can be walked to from where the character is. Out of a dungeon with a portal in between it says `"the place can't be walked to from here"`: go near it first, with `travel` or `go_to`, and then call it. `timeout` is for all of it: 15 minutes if not given.
- It takes the place from the client, so it knows only the deaths since the character entered the world. A corpse in view is found without that.
- After a death on the way to an earlier corpse, it empties every corpse of the character's that is in view, and puts on what the character wore the first time.
- What the character has put on since comes off only where it is in the way.
- **A friend loots it** after `corpse.permit("Bob")`, if they have the option for it on: `character.option("AcceptLootPermits", true)`. New characters have it off. Then it opens as any other: `container.open("Corpse of Alice")` and `container.take_all()`. One permission is for one corpse.
- An ACE server destroys half of the character's pyreals at a death unless it is set otherwise. They aren't on the corpse.

**Choosing loot**

| Function | Does |
|---|---|
| `loot.rules(list)` | Sets the rules, in place of any before |
| `loot.load(file)` | Goes by a Virindi Tank loot profile instead: a `.utl` file in the [files folder](#functions). Returns `true`, or `false` and why |
| `loot.check(item)` | Returns what the rules say to do with an item, and the number of the rule. `"leave"` when none fits, and `nil` and a reason when the server doesn't answer. With a loot profile the rule's name comes third |

```lua
loot.rules({
    { keep = true, name = { "Pyreal", "*Trade Note*" } },
    { keep = true, type = "Weapon", max_damage = 60, wield_level = { max = 150 } },
    { keep = true, spell = { "Epic*", "Legendary*" } },
    { salvage = true, material = "Steel", workmanship = 7 },
    { sell = true, value = 5000 },
})

for _, item in ipairs(container.items()) do
    if loot.check(item) == "keep" then container.take(item) end
end
```

- **A rule** says what to do, one of `keep`, `salvage`, `sell` or `leave`, and what the item has to be like. All of its conditions have to be met. **The first rule that fits decides,** so put the ones that matter most first.
- **`loot.check` only answers.** Taking, salvaging and selling is up to the script: `scripts/hunting/hunt.lua` does all three. What is salvaged is gone, so try rules with `keep` first.
- **A number** is the least it has to be: `value = 5000` is 5,000 or more. `{ max = 150 }` is that or less, and `{ min = 5, max = 8 }` is between them.
- **A text** can have a `*` in it for anything, and its case doesn't matter. A list, `{ "Steel", "Iron" }`, is any of them.
- **An item without the number** a rule asks for doesn't fit it: a coin has no workmanship, so `workmanship = { max = 5 }` leaves coins alone.
- **A mistake in a rule stops the script** when it sets the rules, and the log says which rule and what is wrong with it.

What a rule can ask for has the name it has in an object's table, or in what `appraise` returns:

| Condition | Is |
|---|---|
| `name`, `material`, `value`, `burden`, `stack`, `workmanship` | As in the object's table |
| `type` | ACE's item type: `MeleeWeapon`, `MissileWeapon`, `Caster`, `Armor`, `Clothing`, `Jewelry`, `Gem`, `Writable` (scrolls) and so on. `Weapon` is both of the first two |
| `wcid` | One weenie class ID, or a list of them |
| `up_to` | Only while the character has fewer than this many of the same name: `{ keep = true, name = "Healing Kit", up_to = 5 }` |
| `max_damage`, `min_damage`, `speed` | A weapon's. A lower speed is faster |
| `damage_type` | `Slashing`, `Piercing`, `Bludgeoning`, `Fire`, `Cold`, `Acid`, `Electric` or `Nether` |
| `skill` | The skill a weapon is used with, such as `HeavyWeapons` |
| `damage_modifier`, `elemental_bonus` | What a bow adds: in percent, and in points |
| `attack_bonus`, `melee_defense`, `missile_defense`, `magic_defense` | A weapon's or a wand's bonuses, in percent: `15` for +15% |
| `mana_conversion`, `spell_damage` | A wand's, in percent. The second is against monsters |
| `armor` | Armor or shield level |
| `set` | The equipment set, by ACE's name, such as `Adepts` |
| `wield_level`, `wield_skill` | What it takes to wield it, and 0 when it takes nothing. Mostly you want `{ max = ... }` |
| `spell`, `spell_count` | One of its own spells by name, and how many of those it has to have: `spell = "Epic*", spell_count = 2`. The names take the dat files |
| Any of ACE's property names | As in `properties`: `GearDamage = 3`, `SlayerCreatureType = "Undead"`, `Retained = false` |

- **From `max_damage` on, the item has to be examined,** which is a request to the server for each item, about 0.15 s on FrostfACE. `loot.check` does so only when the rules before haven't decided and the rest of the rule fits. So give such a rule a `type` too.
- The numbers are the ones that the retail client's examination window shows. Armor also has `protection` there, a table of its level against each kind of damage: `appraise(item).protection.Fire`.
- When the character's skill isn't enough to tell all about an item, no rule fits it that needs it examined.

**A Virindi Tank loot profile**

```lua
local ok, why = loot.load("loot/MyLoot.utl")
if not ok then error(why) end

for _, item in ipairs(container.items()) do
    local action, rule, name = loot.check(item)
    print(item.name, action, name)
end
```

- **`loot.check` answers** `keep`, `salvage`, `sell`, `read`, `user1` to `user5`, or `leave`. A rule to keep up to a number says `keep` while the character has fewer of that name, and `leave` after that.
- It reads the files that VTClassic, Virindi Tank's own loot plugin, writes, of its version 1 and the older kind. The first rule that fits decides, as there.
- **What needs the dat files:** spells' names, the character's skills, and colors. Without them no such rule fits, and the log says how many there are.
- **What does nothing here** is told in the log, with the rule's name, when the file is loaded:
  - the color of a kind of armor ("Similar Color Armor Type"). VTClassic looks it up in a list that isn't in the profile;
  - a few of Decal's own numbers for an item, which this client doesn't keep. They count as 0;
  - a requirement of a kind that is newer than what this client knows. Its rule never fits;
  - how to combine salvage, which is after the rules in the file, is passed over without a word.
- **Not checked against Virindi Tank itself.** The way each requirement works is from VTClassic's code. The color ones are the least sure.

**Vendors**

| Function | Does |
|---|---|
| `vendor.open(object, options)` | Opens a vendor's shop, and waits until what it sells is known: `vendor.open("Shopkeeper*")` |
| `vendor.items()` | What it sells, each with `cost`, what one costs, and `amount` when it has only so many. Empty when no shop is open |
| `vendor.buy(item, options)` | Buys one of something, or `{ amount = 5 }` of it: `vendor.buy("Healing Kit", { amount = 5 })` |
| `vendor.price(item)` | What the vendor would pay for something the character carries, all of the stack, or `nil` and why it wouldn't buy it |
| `vendor.sell(item, options)` | Sells something the character carries, or `{ amount = 5 }` of a stack, or each thing in a list of items in one sale |
| `vendor.current()` | The vendor whose shop is open, or `nil`. Its `money` is what the character can spend there. For a vendor that takes something else than pyreals, `currency` is that thing's name and `currency_wcid` its number |
| `vendor.close()` | Closes the shop |

```lua
if vendor.open("Shopkeeper*") then
    local things = {}
    for _, item in ipairs(inventory.items()) do
        if item.type == "Gem" and vendor.price(item) then table.insert(things, item) end
    end
    if #things > 0 then vendor.sell(things) end
    vendor.close()
end
```

- By name, `open` takes the nearest such vendor, `buy` the first match in the shop, and `sell` and `price` the first match the character carries. `options` may have `timeout`: 30 s if not given.
- `open`, `buy` and `sell` return `true`, or `false` and why: the server's line (`"You are too encumbered to sell that!"`), what the retail client says when it won't ask the server (`"You don't have enough money"`), or `"timed out"`.
- **What is sold is gone.** `sell` takes whatever the vendor buys, worn things too, and asks nothing.
- **A sale can go through in part.** The server may take some of a list and not the rest. `sell` then returns `false` and the server's line.
- **Part of a stack** is split off first, as the retail client's player has to, and that takes a free place in the packs. If the vendor then refuses it, the two stacks stay as they are. A pack has to be empty.
- What was bought goes where the server puts it, and `inventory.items()` has it a moment after `buy` returns. So has `money` what a sale brought.
- The main pack needs a free place for each thing bought, and one for any number of something that stacks, even when there is room in a side pack. That is the retail client's rule.
- **One shop is open at a time.** It closes when the character walks away, and when it opens a corpse or a chest.
- For a vendor out of reach the server walks the character over, in a straight line. From further off go there first, as near as the server asks for: `movement.go_to(who, { within = who.use_radius })`. For most that is 3 m. One behind a counter has more, because the character gets no nearer than some 2 m.

**Giving**

| Function | Does |
|---|---|
| `give(item, target)` | Gives something the character carries to an NPC or a player nearby: `give("Trade Note*", "Town Crier")` |
| `give(item, target, options)` | The same, with `{ amount = 5 }` for part of a stack and `{ timeout = 30 }` for how long to wait for the server's answer |

- Without `amount` the whole stack is offered, as when the retail client's player drags it. Many NPCs take one of it all the same.
- It returns `true` when the server says the item, or some of the stack, left the pack. Otherwise it returns `false` and why: the server's reason (`"TradeAiDoesntWant"`), `"timed out"`, or why nothing was sent.
- **`false, "TradeAiRefuseEmote"` can be what a script wants.** An NPC that is only shown an item, and gives it back, answers so. What it says about it comes as `chat`.
- By name, the item is the first match the character carries, and the target the nearest creature or player that matches.
- It is one item request like those of `inventory`: one at a time.
- **To somebody out of reach the server walks the character over,** in a straight line, and gives up after 15 s with `"ActionCancelled"`. It opens no door. So go there first with `movement.go_to`, which does.
- **Nothing is sent** while an attack is going on, for an item offered in a trade, or for what the retail client does another way: a vendor is sold to, with `vendor.sell`, and with the option `DragItemOnPlayerOpensSecureTrade` on, a player is offered things in a trade, with `trade.open` and `trade.add`.

**Using things**

| Function | Does |
|---|---|
| `use(object)` | Uses an item the character carries, or a thing in the world such as a door or an NPC |
| `use(object, target)` | Uses one thing on another: `use("Healing Kit", character.id())` |
| `use(object, target, options)` | The same, with `{ timeout = 30 }` for how long to wait for the server's answer, 10 s if not given. With no target, `use(object, nil, options)` |
| `unlock(object, options)` | Unlocks a door or a chest with a key or a lockpick from the packs. By name, it is the nearest such door or chest |

- It waits for the server's answer and returns `true`, or `false` and why: the server's error (`"YoureTooBusy"`), `"timed out"`, or what the retail client says when it won't ask the server.
- By name, each thing is the first match the character carries, or else the nearest match in the world.
- **It sends what a double-click in the retail client sends, and nothing when that sends nothing:**
  - A thing that takes a target isn't used without one (`"Choose a target for the Mana Stone"`), and the target has to be of a kind the thing works on (`"Cannot use the Mana Stone with the Rock"`).
  - No use goes out while an item is being moved, or from when an attack is sent until the server says its first blow is over (`"You cannot move or use an item while attacking"`). A script that fights tries again.
  - Uses go out at least 0.2 s apart. A use asked for sooner waits.
  - Where a double-click wears, wields, takes off or picks up the item, `use` returns `false` and says so: that is `inventory.equip`, `dequip` and `pick_up`.
- Where the retail client asks its player first, such as before a mana stone destroys an item, `use` doesn't ask: the script has decided.

**Crafting and tinkering**

| Function | Does |
|---|---|
| `craft(tool, target, options)` | Uses one thing on another to make or change something: arrowheads on shafts, or salvage on a weapon. `{ chance = 90 }` goes on from that chance in percent: without it, only when the server says 100. `{ timeout = 20 }` is how long to wait |

It returns three values: whether it came off, what the server said of it or why it didn't, and the chance, when the server gave one.

```lua
character.option("UseCraftSuccessDialog", true)     -- once for a character: the server then says the chance first

local helm = inventory.find("Iron Helm")

for _, bag in ipairs(inventory.items()) do
    if bag.material == "Steel" and string.find(bag.name, "Salvage") then
        local ok, said, chance = craft(bag, helm)
        print(ok, said, chance)                     -- false  The chance is only 84 percent  84
        if not ok then break end
    end
end
```

- **A tinker that fails destroys the item and the bag.** So `craft` declines whatever is less than certain, and nothing is used up, unless the script asks for less with `chance`. `{ chance = 0 }` takes any.
- **The server says the chance only with the character's option `UseCraftSuccessDialog` on,** and it is off for a new character. Without it the server crafts at once. So `craft` then returns `false` and says so, except with `{ chance = 0 }`.
- The server rounds the chance: a craft at 100 percent can be 99.5.
- What can't fail, such as applying leather, the server does without a question, and there is no third value.
- **Whether it came off is in the server's wording only.** `craft` takes a line that says fail, ruined, cannot or the like for a failure. The line is the second value either way.
- Otherwise the second value is the server's reason: `"The material is not complete!"` for a bag with less than 100 units, `"YouAreTooEncumbered"`, or `"YouMustBeInPeaceModeToTrade"` when the character isn't in peace mode. Or it is what the retail client says when it won't ask: `"Cannot use the Salvage (100) with the Cap"`.
- A bag's name doesn't have its material in it, though the game shows it: go by `material`, as above.

**Casting spells**

| Function | Does |
|---|---|
| `cast(spell)` | Casts a spell that takes no target, or one on the character itself: `cast("Strength Self I")` |
| `cast(spell, target)` | Casts a spell on something: `cast("Flame Bolt I", world.nearest("monster"))` |
| `cast(spell, target, options)` | The same, with `{ timeout = 30 }` for how long to wait for the server's answer |
| `cast_wand(target, options)` | Casts the spell that is in the wand, orb or staff in the character's hand: `cast_wand(world.nearest("monster"))` |
| `magic.best(spell, options)` | The strongest spell of a kind that the character can cast now, as in `character.spells()`, or `nil` and why there is none. `magic.best("Flame Bolt")` is Flame Bolt I for a beginner and VI for somebody better. `{ chance = 0.8 }` is how likely it has to be to come off, and `{ mana = 100 }` the most it may cost |
| `magic.chance(spell)` | How likely a spell is to come off, from 0 to 1. Otherwise it fizzles |
| `magic.range(spell)` | How far it reaches, in meters |
| `magic.time_left(spell, target)` | How many seconds what the character cast on something still lasts there, 0 when it doesn't. A name without a level is any of the kind: `magic.time_left("Imperil Other", monster)`. Without a target it is `character.time_left` |
| `magic.components(name)` | How many components of a name the character carries: `magic.components("Prismatic Taper")`, or with a pattern, `magic.components("*Scarab")`. Without a name, a list of all: `name` and `count` |
| `magic.needs(spell)` | What a spell takes, as a list: `name`, `count` and `carried` |

A character that weakens a monster, unless that is on it already, and then attacks it:

```lua
local monster = world.nearest("monster")

if magic.time_left("Imperil Other", monster) == 0 then
    local weaken = magic.best("Imperil Other")
    if weaken then print(cast(weaken, monster)) end     -- true  landed, or true  resisted
end

local bolt, why = magic.best("Flame Bolt")
if bolt then cast(bolt, monster) else print(why) end
```

- **The character has to be in magic mode,** with a wand in hand: `combat.mode("magic")`. Give it 2 s to draw the wand before the first cast.
- `spell` is a name, a pattern with `*`, the spell's number, or a spell that `magic.best` or `character.spells()` gave. Several spells can have one name; one that the character knows comes first, and then the lowest number. So write enough of the name: `"Incantation of Will*"` is the one for others, and `"Incantation of Will*Self"` the one for oneself.
- By name, the target is the first match the character carries, or else the nearest in the world. An item such as a piece of armor is a target too.
- It waits for the server's answer, which comes when the gestures are done: 3 s for most spells, up to 14 s in the captures.
- **`true` means the spell came off. What it did is a second value:** `"landed"`, `"resisted"`, or `"surpassed"` when something stronger of its kind is on the target already. It is nothing when the server hasn't said, as with a bolt that is still on its way, a portal or a recall. `combat.health()` has what a bolt did.
- Otherwise it returns `false` and why: the server's reason (`"YourSpellFizzled"`, `"YouDontHaveEnoughManaToCast"`, `"YoureTooBusy"`), `"timed out"`, or what the retail client says when it won't ask the server:
  - a spell the character doesn't know, or doesn't have one of each component for. With the school's focus, or the augmentation for it, those are the scarabs and prismatic tapers;
  - no target for a spell that needs one, or one it can't be cast on.
- Right after taking something from a corpse the server is busy for up to about 2 s, while the character stands up: `"YoureTooBusy"`. Try again, as `hunt.lua` does.
- A target given for a spell on oneself, or for one without a target, is ignored, as in the retail client.
- A character that is walking stops first, as in the retail client.
- `cast` takes the dat files, which have the spells: see `--dats`. `cast_wand` doesn't.
- **`magic.best` takes the strongest spell** that the character knows, has all the components and the mana for, and is likely enough to cast. `"Flame Bolt"`, `"Flame Bolt I"` and `"Flame Bolt VI"` all name the same kind, whatever the higher levels are called: Incantation of Flame Bolt is one of them too. Where a kind exists for oneself and for others, say which: `"Heal Self"`, `"Imperil Other"`. It doesn't count on Mana Conversion making a spell cheaper.
- **`magic.time_left` knows only what the character itself cast** since it logged in, on a creature, a player or an item. Somebody else's spells aren't in it, and the server says nothing when one is taken off early. Augmentations that make spells last longer aren't counted either.
- The retail client shows no chance. `magic.chance` is worked out as ACE does it, and retail's servers let about as many spells fizzle.
- **`cast_wand` is the retail client's button for the wand's own spell.** The character needs neither to know the spell nor to have components for it. An object's `spell` says which one is in it.
  - Some wands work on others, and some only on the character: without a target it is cast on the character. With the wrong one it returns `false`, and `"Select your target before using the White Virindi Wand"`, `"Cannot use the White Virindi Wand on yourself"` or `"You can't use the Casting Stein on what you don't own"`.
  - The server may want a skill for it: `false, "Your_IsTooLowToUseItemMagic"`. The `chat` event with that error has the skill in its `text`.
  - The character isn't stopped first, as it isn't by the retail client.

**Moving**

| Function | Does |
|---|---|
| `movement.available()` | Whether the character can be moved. It takes the dat files: see `--dats` |
| `movement.start(direction)` | Sets the character off, until `movement.stop`: `"forward"`, `"backward"`, `"turn_left"`, `"turn_right"`, `"step_left"` or `"step_right"` |
| `movement.stop(direction)` | Ends that movement, or with no direction all of them |
| `movement.run(true)` | Has the character run; `false` has it walk. A new character runs |
| `movement.turn_to(degrees)` | Turns the character to a heading, in degrees from north. It returns at once: `while movement.moving() do sleep(0.05) end` waits for the turn to end |
| `movement.jump(power)` | Jumps, with a power from 0 to 1; 1 if not given. It leaves the ground after up to a second, as with the key held that long |
| `movement.face(object)` | Turns the character to an object. It returns at once, as `turn_to` does |
| `movement.go_to(object, options)` | Goes to an object, or to a place, and waits until the character is there. Returns `true`, or `false` and why |
| `movement.follow(object, options)` | Sets the character off after an object, until `movement.stop`. It returns at once |
| `movement.following()` | Whether the character still follows something |
| `movement.moving()` | Whether it walks, runs, turns or steps aside. Sitting down isn't moving |
| `movement.on_ground()` | `false` in the air |

- Those that move the character return `true`, or `false` and why.
- A forward run and a turn or step to the side go together. `"forward"` and `"backward"` don't.
- **`go_to` and `follow` take the character to the object** with the keys a player would hold: forward, and left or right to keep the object ahead. While nothing is in between, it goes straight. Otherwise it stands, looks for a way around, and goes by the places of that way.
  - The object is a table that a function returned, or an ID: something with a place of its own in the world, not something carried.
  - `options` may have `within`: how near to come, in meters, measured as an object's `distance` is. 2 for `go_to` and 3 for `follow` if not given. Two that touch are as near as they get, whatever it says.
  - That near, the character is there only when nothing but creatures is between the two. With a wall or a floor between, it goes on until it has the object in a free line.
  - The character lets go of the key at that distance and comes to a stand within a meter of there.
  - `go_to` may also have `timeout`: the seconds the way may take, 60 if not given.
  - `options` may have `path`: how a way around is looked for.
    - `"walk"`, if not given: every step of a way is tried as the character's body would take it, through the physics that moves it.
    - `"sweep"`: every step is tried by sweeping the body in a straight line over the ground. It is quicker and is not how the body moves, so the walk then checks the way found, and looks for one itself when it can't follow it or the sweep found none. Indoors the sweep gets up no ramp, so there the walk does the looking.
    - `"straight"`: no way is looked for. The character goes straight at the object, and what is in the way holds it up.
  - Whether it runs or walks is `movement.run`'s to say.
- **A place for `go_to`** is one of these:
  - what `character.position()` returned, to come back to it later: `local camp = character.position()`, and then `movement.go_to(camp)`;
  - the map's coordinates, as players write them or as numbers: `movement.go_to("42.1N, 33.6E")`, `movement.go_to({ north = 42.13, east = 33.62 })`. 0.1 is 24 m. They don't say how high the place is, so near on the map is there.
- **To a place that is far off outdoors** the character goes in legs of 40 m, and looks for a way around things as it comes to them. It doesn't look at the map ahead, so it gets around a house or a pond, and not around a lake, a range of hills or a town's wall that is wider than a search covers (below). Then `go_to` returns `false, "something is in the way"`. Give it places to go by.
  - `timeout` is 600 s for a place if not given: over 2 km for a character that runs slowly.
  - Tried over the dat files' land, 144 trips of 1.9 km straight across country, from twelve places in twelve directions: 87 arrived, all of them from ten of the places. The others came to the sea, a range of hills or something else too wide. So for a trip that a script makes again and again, give it places to go by along a road, and try it once by hand.
  - It doesn't fight, rest or heal on the way. A timer (`every`) still runs meanwhile.
- **`go_to` returns `false` and why** when it doesn't get there:
  - `"the object isn't in the world around the character"`: the client doesn't know it, somebody holds it, or it went away.
  - `"the place can't be walked to from here"`: it isn't on the map, or one of the two is in a dungeon and the other isn't in the same one.
  - `"something is in the way"`: no way around was found, or the character was still held up after 5 searches. With `path = "straight"`: it came no nearer for 3 s, which an object that runs faster does too.
  - `"timed out"`.
  - `"the server moved the character"`: it moved the character itself, as it does to use something out of reach, or it teleported it.
  - `"stopped"`: a handler told the character to do something else.
- **A way goes around what the client has loaded:** the land, the buildings and the objects, where they stand when it looks.
  - A closed door that a player may use counts as open for a way. The character stands before it, uses it as `use` does, and goes on when it has opened. A door that is locked, or hasn't opened after 5 s, counts as a wall for a minute. With `path = "straight"` no door is opened.
  - With `unlock = true` the character unlocks a locked door in its way, as `unlock` does, and goes through: `movement.go_to(place, { unlock = true })`. Each door is tried once. It isn't done unless you ask, because it can use up a key.
  - While a door opens, the server may turn the character to it or take it there. That doesn't end the way.
  - A door is used once. When the client can't use it then, because the character attacks or an item is being moved, it counts as one that didn't open.
  - A door that the character is sent to is walked up to and left as it is.
  - No way goes over a jump, or through a portal: that is `travel.portal`'s, and `travel.to`'s across the world. A portal that isn't the goal is kept clear of, because the server takes whoever touches one.
  - The ground is gone over in squares of a meter, as far as some 65 m to every side on open ground. When that finds no way it is done once more with the squares half a meter further on, because whether a walk from square to square goes through a doorway depends on where they lie. A search that finds nothing takes 6 s.
  - A character that is held up for 1.5 s on its way stands and looks again.
  - When `follow` finds no way, the character stands and looks again after 5 s, then 10 s, and so on up to a minute, for as long as the object stays where it is.
  - Indoors it is tried in one dungeon of the dat: to somebody 5.8 m away behind a wall the character went 53 m in 17 s, up a ramp, along the floor above and down into the next room.
- **`follow` goes after the object whenever it is a meter further off than `within`,** and stands while it is near. Once it has been there, near is enough: what comes between the two then doesn't make it go. It ends when the character is told anything else to do with `movement.start`, `stop`, `turn_to`, `face` or `go_to`, when the object goes away, or when the server moves the character. `movement.following()` says whether it still does. Jumping and `movement.run` don't end it.
- **A movement goes on after its script has ended,** a follow as much as a `movement.start`.
- **A character that ran straight into something** stays where it is until it steps aside or turns, even when that thing is gone. The retail client's physics does the same.

**Traveling**

| Function | Does |
|---|---|
| `travel.to(place, options)` | Takes the character anywhere in the world, on foot, through portals and by recalls, and waits until it is there |
| `travel.route(place, options)` | The way `travel.to` would take from here, without going: a list of steps, and `seconds`. `nil` and why when there is none |
| `travel.places()` | The names of the towns and other places it knows |
| `travel.portal(object, options)` | Goes to a portal and through it, and waits until the character has arrived. By name, it is the nearest such portal |
| `travel.recall(place, options)` | Recalls the character, and waits until it has arrived: `"lifestone"`, `"marketplace"`, `"house"`, `"mansion"`, `"hometown"` (the allegiance's), `"pk_arena"` or `"pkl_arena"` |

```lua
-- To a town, to a dungeon by its portal's name, and to a point on the map.
print(travel.to("Shoushi"))
print(travel.to("Facility Hub"))
print(travel.to("42.1N, 33.6E", { recalls = false }))

-- How would it go?
for _, step in ipairs(travel.route("Bandit Castle")) do
    print(step.kind, step.name, step.meters, step.position.coordinates)
end
```

- **`place`** is a town's name, the name of a portal, which stands for where it leads (`"Facility Hub"` is where the `Portal to Facility Hub` goes), the map's coordinates, or a position. Case and spaces don't matter in a name, and `*` stands for anything.
- `to` returns `true`, or `false` and why: `"no place called 'Atlantis'"`, `"No way there is known"`, `"The only way there that is known has a portal that asks for a quest or another level"`, `"The character died on the way"`, or what the last portal or walk came to when no other way is left.
- `options` may have:
  - `within`: how near is near enough, in meters. 5 if not given.
  - `timeout`: an hour for `to` if not given.
  - `recalls = false`: only on foot and through portals. Otherwise it recalls the character when that is quicker, to the marketplace, its house or its lifestone.
  - `quest_portals = true`: tries portals that ask for a quest too. The client doesn't know which quests the character has done.
- **A step** has `kind` (`"walk"`, `"portal"` or `"recall"`), `name`, `position`, where the character is after it, `seconds`, about how long it takes, and `meters` for a walk.
- **It takes the quickest way, not the safest.** It doesn't fight or heal, and walks past whatever lives there. `travel.route` first, or `on("hurt", ...)`, is the script's part.
- **Where the character's lifestone is** the client only knows once it has used it, recalled to it or died. When no other way is known, `to` recalls there and looks again.
- **When something goes wrong it looks for another way:** a portal that refuses the character, isn't there or leads elsewhere is left out for the rest of the journey, as is one that can't be walked to.
- **The portals are those of ACE's world database.** A server with a world of its own may have others. Portals that only stand at times, or that a player summons, aren't known.
- It takes the dat files.

```lua
-- One portal at a time: to the Town Network, on to Cragstone, and back to the lifestone.
local ok, why = travel.portal("Portal to Town Network")
if ok then ok, why = travel.portal("Portal to Cragstone") end
if not ok then print("didn't get there: " .. why) end
travel.recall("lifestone")
```

- `portal` and `recall` return `true` once the character stands on the other side and can move, or `false` and why. `options` may have `timeout`: 90 s for a portal, which the way to it takes from as well, and 45 s for a recall.
- **A recall takes some 22 s:** 15 for the gesture and 7 in portal space. The character stops first, and peace mode comes with it.
  - Walking doesn't move the character during the gesture, as in the retail client, but a jump breaks it off. When the character is then more than a few meters away, the recall fails with `"YouHaveMovedTooFar"`.
  - Other reasons are `"YoureTooBusy"`, `"YouMustOwnHouseToUseCommand"`, `"YouAreNotInAllegiance"`, `"YouHaveBeenInPKBattleTooRecently"`, and on ACE `"ExitTrainingAcademyToUseCommand"` for a character that hasn't left the academy.
  - A call that timed out doesn't stop the recall: the server may still teleport the character.
- **To a portal that isn't right beside it** the character goes as `movement.go_to` does, with the dat files. Without them the server walks it there in a straight line.
  - `"YouHaveBeenTeleportedTooRecently"`: ACE wants 3.5 s between two portals. Other refusals are `"YouMustCompleteQuestToUsePortal"` and `"YouAreNotPowerfulEnoughToUsePortal"`.
  - `"The portal didn't take the character anywhere"`: the server took the use, and nothing came of it for 3 s.
- One at a time: a second call meanwhile returns `false, "The character is on its way already"`.

**Fighting**

| Function | Does |
|---|---|
| `combat.mode()` | The character's combat mode: `peace`, `melee`, `missile` or `magic` |
| `combat.mode(name)` | Changes it. Returns `true`, or `false` and what the retail client says, such as "You can't enter missile mode while wielding the Mace" |
| `combat.attack(creature, options)` | Attacks from where the character stands, in melee or missile mode, and waits until the attack is over. Returns whether a blow was struck, the server's last word, how many blows the server reported on, landed or evaded, and how many missiles hit something else, such as a wall |
| `combat.health()` | How much of its health the creature last attacked has left, from 0 to 1, or `nil` if the server hasn't said |
| `combat.kills()` | How many times the server has told the character it killed something, since it entered the world. The `kill` event says when |
| `combat.cancel()` | Tells the server to stop the attack |
| `combat.peace_when_idle(seconds)` | Goes into peace mode whenever the character has neither fought nor been attacked for that long. The next `combat.attack`, `cast` or `cast_wand` draws the weapon again first. `false` ends it |

- `options` may have `height` (`"high"`, `"medium"`, `"low"`; medium if not given), `power` (0 to 1; 0.5 if not given; `accuracy` is the same thing by its name in missile mode) and `timeout` (20 if not given): the seconds an attack may go on with no blow reported. A fight in which blows keep coming is left to go on. `chase = true` has the character go after the creature (below).
- **One attack is usually one creature.** A character set to repeat its attacks (`character.option("AutoRepeatAttack")`), as a new one is, is kept attacking by the server until the creature is dead or out of reach: 1 to 31 blows in the runs below. ACE ends every attack with the error `ActionCancelled`, so that word alone doesn't mean it failed.
- **A dead creature** has `combat.health()` at 0 when the attack ends. Its body stays a while and still looks like a creature, and an attack on it ends at once with no blow.
- **`combat.kills()` can be more than the attacks made:** a weapon that sweeps kills creatures beside its target.
- **The character stays where it is.** It turns to the creature and strikes at what is within reach, which is 4 m on an ACE server (its `StickyDistance`). It doesn't go after one that is further off, or out of sight: that is `false, "The target is out of reach"`. When a creature walks out of reach during a fight, the attack is over. Against one that shoots from further off, a character with a melee weapon has to chase or leave.
  - The retail client's character is drawn up to its target with each blow, and runs to one out of reach. With this it does neither, which is the client's own doing. The server isn't told of it: it only hears that the character stands where it stood.
  - Drawing a weapon or putting it away can still move it a little, as in the retail client: 40 cm with a sword, there and back.
- **With `chase = true`** it goes to the creature, around walls and through doors as `movement.go_to` does, and again each time the creature moves off, until one of the two is dead. Its blows draw it up to the creature. It takes the dat files.

```lua
combat.mode("melee")
combat.peace_when_idle(5)       -- put the weapon away 5 seconds after a fight

while true do
    local monster = world.nearest("monster")
    if monster and monster.distance < 4 then combat.attack(monster) end
    sleep(0.5)
end
```

- **Peace mode is for recovering.** On an ACE server health and stamina come back twice as fast in it as in any combat mode, as long as the character doesn't run. Mana comes back at the same rate in both.
  - Idle is: no attack or spell going on, and for that many seconds none that ended, no blow or spell that hit, missed or was resisted, and no change of mode.
  - It is for the character and not for one script, and lasts until it leaves the world. `combat.mode("peace")` is left as it is: only a weapon that was put away for idling is drawn again by itself. That takes 2 s.
- A character not set to repeat strikes one blow, and the attack is over when the server says so.
- **In melee the character stops and the attack goes out `power` seconds later,** the time the retail client's power bar takes to get there. With a weapon in each hand the bar takes 0.8 of that. A `power` of 0 goes out at once. `combat.cancel()` or another combat mode before then means that nothing is sent.
- Attack only once the character has had time to draw its weapon after `combat.mode("melee")`: the server refuses an attack made at once. The load test waits 2 s. In missile mode there is no need to wait.
- **With a bow, a crossbow, an atlatl or thrown weapons,** `combat.mode("missile")` and then `combat.attack` do what the retail client does when its player holds the attack key:
  - The character stops. The attack is sent once it stands with its weapon drawn and loaded, and then for `accuracy` seconds more, the time the retail client's bar takes. If it isn't ready within 10 s, the answer is `false, "The character didn't get ready to shoot."`.
  - The distance is the server's to judge. Too far is `false, "MissileOutOfRange"`.
  - With nothing to shoot nothing is sent, and the answer is `false, "You are out of ammunition!"`. When the last arrow goes during an attack, the last word is `"YouAreOutOfAmmunition"`, and the server has taken the character out of combat: put on more with `inventory.equip`, and go into missile mode again.
  - Shots that all hit a wall don't keep an attack going: at the timeout it is `false, "timed out"`, and the fourth value says how many did. An attack that times out, in melee too, first waits up to 3 s for the server to end it.
- A spell is cast with `cast`.

**Resting**

| Function | Does |
|---|---|
| `rest(posture)` | Has the character `"sit"`, `"crouch"`, `"lie"` down or `"stand"` up, and returns at once. It stays that way until it moves or is told otherwise |
| `rest(options)` | Has it lie down until it has recovered, waits for that, and gets it up. With no options it rests until health and stamina are full |

- Both return `true`, or `false` and why. They take the dat files: see `--dats`.
- `options` may have:
  - `health`, `stamina` and `mana`: the part of its most to rest for, from 0 to 1. The ones left out don't matter.
  - `posture`: `"sit"`, `"crouch"` or `"lie"`; lie if not given.
  - `timeout`: the seconds it may take, 600 if not given.

```lua
while true do
    local monster = world.nearest("monster")

    if monster and monster.distance < 4 then
        combat.attack(monster)
    elseif character.health() < character.max_health() / 2 then
        print(rest({ health = 0.9 }))       -- true, or false and "the character was attacked"
    end

    sleep(0.5)
end
```

- **The lower, the faster, and the easier to hit.** On an ACE server health and stamina come back 2 times as fast crouching, 2.5 times sitting and 3 times lying down as standing at peace, and the character defends with 0.4, 0.3 and 0.2 of its skill. Mana comes back no faster.
- **An attack gets it up,** whether or not it hurts: `false, "the character was attacked"`. That is for `rest(options)`. After `rest("sit")` it stays down unless the script does something about it.
- The other answers are `"timed out"`, `"the character died"`, and `"the character got up"`, when it did something else meanwhile: a handler had it walk off or eat, for one. With nothing to recover from it doesn't lie down, and the answer is `true`.
- **In a combat mode the weapon is put away first,** as the retail client lets nobody sit in one. The next `combat.attack`, `cast` or `cast_wand` draws it again, as after `combat.peace_when_idle`.
- A character that is down can't jump. Walking and attacking get it up by themselves, and it can recall as it is.

**Trading**

| Function | Does |
|---|---|
| `trade.open(player)` | Opens a trade with another player nearby, and waits until it is open. The other player isn't asked |
| `trade.add(item)` | Offers something the character carries: `trade.add("Trade Note*")` |
| `trade.accept()` | Accepts what both sides offer. It doesn't wait for the other player |
| `trade.decline()` | Takes the acceptance back |
| `trade.reset()` | Clears what both sides offer. The trade stays open |
| `trade.close()` | Closes the trade |
| `trade.current()` | The open trade, or `nil`: `player`, `player_id`, `own_items` and `partner_items` (lists of items), `accepted`, `partner_accepted` |

```lua
if trade.open("Bob the Mule") and trade.add("Trade Note*") and trade.accept() then
    -- Bob has a minute between one thing and the next.
    local event
    repeat event = wait_for("trade", 60) until not event or event.kind == "completed"
    print(event and "traded" or "Bob didn't accept")
    trade.close()
end
```

- Each returns `true`, or `false` and why: the server's reason (`"TradeIgnoringRequests"`, `"You cannot trade that!"`), what the retail client says when it won't ask the server (`"You need to be in peace mode to trade."`), or `"timed out"`. All but `accept` take `options` last, with `timeout`: 30 s for `open` and 10 s for the others if not given.
- **The trade goes through when both players have accepted.** The `trade` event says so, and what the other player does.
- **Any change to what is offered takes back both acceptances.** So look at `partner_items` right before `accept`, and again after a change.
- By name, `open` takes the nearest such player, and `add` the first match that isn't offered yet, worn things too. So calling `add` again with the same name offers the next.
- A stack is offered whole. For a pack with things in it, those are offered and not the pack.
- An empty trade can't be accepted, as in the retail client.
- `use(player)` opens a trade too, as a double-click on a player does.
- **To somebody out of reach the server walks the character over,** in a straight line.
- **The trade closes** when the two are more than 5 m apart, and when either goes into a combat mode.
- What is offered can't be used or given away meanwhile. There is no taking back one item: `reset` clears all of them.

**Fellowships**

| Function | Does |
|---|---|
| `fellowship.create(name)` | Begins a fellowship that the character leads. Experience is shared when the character's option `FellowshipShareXP` is on |
| `fellowship.recruit(player)` | Invites a player nearby, and waits until they join or say no |
| `fellowship.dismiss(member)` | Puts a member out. Leader only, as are the next three |
| `fellowship.set_leader(member)` | Makes another member the leader |
| `fellowship.set_open(true)` | Lets every member recruit. `false` leaves that to the leader |
| `fellowship.disband()` | Ends the fellowship |
| `fellowship.quit()` | Leaves it. A leader first makes another member the leader |
| `fellowship.watch(true)` | Asks the server to keep telling the members' health, stamina and mana. `false` stops it |
| `fellowship.current()` | The fellowship, or `nil`: `name`, `leader`, `leader_id`, `open`, `locked`, `shares_xp`, `size` |
| `fellowship.members()` | The members, the character among them: `id`, `name`, `level`, `health`, `max_health`, `stamina`, `max_stamina`, `mana`, `max_mana`, `leader`, and `distance` when they are near enough to be seen |

```lua
-- Uses a healing kit on whoever in the fellowship is near and badly hurt.
fellowship.watch(true)
every(1, function()
    for _, member in ipairs(fellowship.members()) do
        local is_near = member.distance and member.distance < 3
        if is_near and member.health < member.max_health / 2 then use("*Healing Kit", member.id) end
    end
end)
```

- The ones that ask the server return `true`, or `false` and why: the server's line (`"Bob is busy."`, `"Bob has declined your offer of fellowship."`), its error, why nothing was sent, or `"timed out"`. They take `options` last, with `timeout`: 45 s for `recruit`, because the other player has 30 s to answer, and 10 s for the others.
- **An invitation to somebody else's fellowship** is a `confirmation` event of the kind `Fellowship`. Whether the character is asked at all is up to its options: `character.option("IgnoreFellowshipRequests", false)`, and with `AutoAcceptFellowRequest` on it joins without being asked.
- **Without `watch`, the members' health is as it was** when the server last told the whole fellowship. The retail client asks for it while its fellowship window is open. It holds until the character leaves the world.
- By name, `recruit` takes the nearest such player, and `dismiss` and `set_leader` a member wherever they are.
- The name gets the form of a character's name, as in the retail client: no digits, and a capital first. A fellowship has nine members at most.

**Allegiances**

| Function | Does |
|---|---|
| `allegiance.swear(player)` | Offers a player nearby the character's allegiance, and waits until they take it or say no. The server walks the character over to them |
| `allegiance.break_patron()` | Breaks with the character's patron. Its own vassals stay with it |
| `allegiance.break_vassal(vassal)` | Sends one of the character's own vassals away |
| `allegiance.refresh()` | Asks the server for the allegiance as it is now, as opening the retail client's panel does |
| `allegiance.current()` | The allegiance, or `nil`: `name`, `size` (all its members), `locked`, `monarch`, `monarch_id`, and of the character `patron` and `patron_id` (`nil` for a monarch), `rank`, `vassals` (how many it has) and `followers` (those and all below them) |
| `allegiance.members()` | Those the server tells of, which are the monarch, the patron, the character and its own vassals: `id`, `name`, `level`, `rank`, `online`, `monarch`, `patron` and `vassal` (each true or false), `loyalty`, `leadership`, `passed_up` (the experience its patron has had from it), and `distance` when they are near enough to be seen |

```lua
-- Takes on whoever asks, and says who is on.
on("confirmation", function(question)
    if question.kind == "SwearAllegiance" then return true end
end)

allegiance.refresh()
for _, member in ipairs(allegiance.members()) do
    if member.vassal and member.online then print(member.name .. " is on, level " .. tostring(member.level)) end
end
```

- **They act at once.** The retail client asks its player "are you sure?" before it swears or breaks, and a script isn't asked.
- The ones that ask the server return `true`, or `false` and why: the server's line (`"Bob is busy."`, `"Bob has declined your offer of allegiance."`), its error, why nothing was sent, or `"timed out"`. They take `options` last, with `timeout`: 60 s for `swear`, because of the way there and the 30 s that the other player has to answer, and 10 s for the others.
- **Somebody who wants to swear to the character** is a `confirmation` event of the kind `SwearAllegiance`. Whether the character is asked at all is up to its option: `character.option("IgnoreAllegianceRequests", false)`.
- **By name,** `swear` takes the nearest such player. `break_vassal` takes a vassal wherever they are, in the world or not, and does nothing when the name fits more than one.
- **How fresh it is:** on ACE, `online`, `level` and `passed_up` are as they were at the last change of who is in the allegiance, or at the last `refresh`. A retail server kept them up to date.

**What a script remembers**

| Function | Does |
|---|---|
| `saved.get(name, default)` | What was saved under that name, or `default` when there is nothing |
| `saved.set(name, value)` | Saves a value, for this run and all later ones. `saved.set(name, nil)` forgets it |
| `saved.all()` | Everything that is saved, as a table of values by name |

```lua
-- Counts kills over all runs.
on("kill", function()
    saved.set("kills", saved.get("kills", 0) + 1)
end)
```

- **Each character has its own values,** and all scripts that it runs see the same ones. A script that started at the character list has the account's instead, whichever character is in the world.
- **A value** is text, a number, `true`, `false`, or a table: a list such as `{ "Drudge", "Mite" }`, or values by name such as `{ north = 42.1, east = 33.6 }`, with more tables in it if you like. A function can't be saved, nor a table with IDs for its keys: use `tostring(id)` as the name.
- **A table is saved as it is at that moment.** After changing one, save it again.
- **They are in a file,** `saved/<server>/<character> <ID>.json` in the client's own folder, written each time a value changes. You can read it, and change it while the character's script isn't running.
- `saved.kills = 5` saves nothing, so it stops the script and says what to write. So does the same with `team`.
- `saved.set` returns `true`, or `false` and why when the file can't be written, which the log says too. A file that can't be read stops the script, so that nothing is written over it.

**Files**

| Function | Does |
|---|---|
| `file.read(name)` | The whole file as a text, or `nil` and why |
| `file.lines(name)` | The same as a list of lines |
| `file.write(name, text)` | Writes the file anew. Returns `true`, or `false` and why |
| `file.append(name, text)` | Adds to its end. The file is made when there is none |
| `file.delete(name)` | Deletes it. Returns `true`, or `false` and why |
| `file.exists(name)` | `true` or `false` |
| `file.list(folder)` | The names of the files in a folder, or without one of those that are in none |

```lua
file.append("kills.csv", os.date("%Y-%m-%d %H:%M:%S") .. "," .. character.name() .. "\n")

for _, name in ipairs(file.lines("lists/mules.txt") or {}) do print(name) end
```

- **All files are in `files/`,** in the client's own folder. `lists/mules.txt` is in a folder there, which `file.write` makes if it has to. To use files that are somewhere else, such as Virindi Tank's profiles, make `files/` or a folder in it a link to that place.
- **A script can't name a file anywhere else.** A name that leads out of the folder stops the script. So a script you got from somebody else can't read your accounts file.
- `\n` ends a line. Files are UTF-8.
- All scripts of the program have the same files, and only one of them uses them at a time. For values that belong to one character, `saved` is less work.

**Going through characters**

| Function | Does |
|---|---|
| `account.characters()` | The account's characters, in the order the retail client lists them: `id`, `name`, `place` (from 0), and `deleted_in`, in seconds, for one that is waiting to be deleted |
| `account.log_in(character, options)` | Logs a character in, by name or by its table, and returns when it is in the world. One that is in it is logged out first. Returns `true`, or `false` and why |
| `account.log_out()` | Takes the character back to the list. The script goes on |
| `account.character()` | The character that is in the world, or `nil` |
| `account.name()` | The account's name |

```lua
-- Has every character of the account say hello.
for _, who in ipairs(account.characters()) do
    if account.log_in(who) then
        chat.say("Hello from " .. who.name)
        sleep(2)
        account.log_out()
    end
end
```

- **For this a script has to start at the character list:** see [Running one](#running-one). In a script that started for a character, `account.log_in` and `account.log_out` return `false` and say so.
- **`account.log_in` tries again** every 5 s while the server is busy or still has the character from before. `{ timeout = 120 }` is how long, and 120 s if not given.
- **While no character is in the world,** the functions about the character and the world return `nil` and `"no character is in the world"`. The script goes on.
- **When the character leaves,** a function that was waiting for something in the world returns that too. Handlers, timers and what `team` has stay.
- **When the script ends** with no character in the world, or with `logout()`, the CLI's session is over. If one is still in the world, it stays there. In the TUI you are back at the list, or go on with the character.
- **After a lost connection** the script starts from the top. Keep how far it got with `saved.set`.
- In the TUI you can pick a character by hand while such a script runs. It hears of that with `login`.
- The characters can't be created or deleted by a script.

**Teamwork**

| Function | Does |
|---|---|
| `team.members()` | The characters whose scripts run in the same CLI, on the same server: `name`, `id`, `script` (its file's name), `level`, `health`, `max_health` and the same for `stamina` and `mana`, `position`, and `me`, which is `true` for the character itself |
| `team.say(message)` | Sends a message to every other script. Returns how many there are |
| `team.tell(name, message)` | Sends one to the script of one character. Returns `true`, or `false` and why |
| `team.claim(what)` | Claims something: a name you make up, such as `"north spot"`, or an object. Returns `true` if it is this script's now, or `false` and the name of the character that has it |
| `team.release(what)` | Gives it up. Returns whether the script had it |
| `team.set(name, value)` | Sets a value that every script sees. `nil` takes it away |
| `team.get(name, default)` | Reads one, or `default` when there is none |
| `team.add(name, number)` | Adds to one, 1 if no number is given, and returns the sum |

```lua
-- Calls the others to what this character fights, and helps when they call.
on("team", function(note)
    if note.message.target then combat.attack(note.message.target) end
end)

local monster = world.nearest("monster")
if monster and team.claim(monster) then
    team.say({ target = monster.id })
    combat.attack(monster)
end
```

- **Messages arrive as `team` events,** with `on("team", ...)` or `wait_for("team")`. A message can be anything that can be saved. One that comes before the script listens waits for it, up to the last 100.
- **A claim is for what only one should do:** when two ask at the same moment, one gets it. It is free again when its script ends.
- **Use `team.add` for a sum,** not `team.get` and then `team.set`: another script could change the value in between.
- **It is all in memory:** the values last as long as the program, whichever script set them. The server hears nothing of any of it.
- **A team is the scripts of one program.** Those of a second CLI, or of the TUI, aren't in it. In the TUI the character is alone in its team.

**Lua's own libraries:** `string`, `table`, `math`, `bit32` and `coroutine`, and the basic functions. Of `os` there are `time`, `date`, `clock` and `difftime`. There is no `io` or `debug`, and no `dofile` or `loadfile`: files are read with [`file`](#functions), and other scripts with `require`.

## Scripts in the repo

**`scripts/macros/`** has four of [Mag-Tools' macros](https://github.com/Mag-nus/Mag-Plugins/tree/master/Mag-Tools/Macros), each a script that does what the macro does. Settings are at the top of each file.

| Script | Does | Differs from Mag-Tools |
|---|---|---|
| `AutoPercentConfirmation.lua` | Says yes to a craft the server gives a 100 percent chance. Leaves every other question alone | |
| `AutoRecharge.lua` | When the server says an item is low on mana: uses an infinite mana stone if the character carries one, or else a Mana Stone that has mana in it, or else a Mana Charge | Infinite stones first, by the weenie class IDs in the file. It gives up after 60 s. It uses the first charge, not the smallest |
| `AutoTradeAccept.lua` | Accepts a trade once a player on the file's list has accepted it, at most once every 2 s | The list holds names with `*`, not regular expressions |
| `LogOutOnDeath.lua` | Logs the character out when it dies | |

- A session runs one script. To run several macros, run a script that loads them: from a file in `scripts/`, `require("macros.AutoRecharge")`, and from one in `scripts/macros/`, `require("AutoRecharge")`.
- `loadtest.lua` loads `AutoRecharge.lua` with `require("macros.AutoRecharge")`, and no longer uses the mana charge itself. It still gives a character without one the infinite stone at the start.

**`scripts/hunting/hunt.lua`** is a sample to start a hunting script from. The character stays where it stands, unless `CHASE` is true, and goes into peace mode between fights. It fights the monsters that come near, with a melee weapon, from where it stands with a missile weapon, or as a mage with spells, takes what its rules for loot say from what it kills, uses a healing kit or a spell when its health is low, and casts its spells again before they run out. With a `VENDOR` in its settings, it also goes to sell what it took for that and to buy what it is to have, and comes back, on foot, through portals or by recalls. With `LOG_OUT_ON_DEATH = false` and a `WAY_FROM_LIFESTONE` it goes back to the hunt after a death, and gets its things from its corpse. It salvages what it took for that once there is enough of it. What to fight, take, cast, sell, salvage and buy is at the top of the file. It needs the dat files.

**`scripts/testing/`** has scripts for trying a server or a build: `look-around.lua` logs what a character sees and logs out, `stay-in-world.lua` keeps a character in the world for a load test, and `team.lua` shows several characters working together: each counts its runs, takes a spot that no other has, and talks to the others. `list-characters.lua` goes through an account's characters and writes what each carries to a file.

## Mag-Tools commands

Scripts call functions and don't type `/mt` lines. A function can hand back what it found and say why something failed, and a typed command can't. The functions do what [Mag-Tools' commands](https://github.com/Mag-nus/Mag-Plugins/wiki/Mag%E2%80%90Tools-Command-Line) do, and match names the same way. `/mt` lines for typing in the TUI can be put on top of the same functions later.

| Mag-Tools | Script | State |
|---|---|---|
| `/mt logoff`, `/mt quit` | `logout()` | Done |
| `/mt select[p] item` | `world.select(world.find(name))` | Done |
| `/mt drop[p] item` | `inventory.drop(inventory.find(name))` | Done |
| `/mt loot[p] item` | `inventory.pick_up(object)` for an item on the ground, `container.open` and `container.take` for one in a corpse or a chest | Done |
| `/mt equip[p] item`, `/mt dequip[p] item` | `inventory.equip(name)`, `inventory.dequip(name)`, with `*` in the name for a partial match | Done |
| `/mt click yes`, `/mt click no` | `on("confirmation", ...)` | Done |
| `/mt use[p] item [on target]`, `usei`, `usel`, `use closestnpc` ... | `use(object)`, `use(object, target)`; `world.nearest("npc")` picks the target | Done |
| `/mt give[p] item to target` | `give(item, target)`, with `*` in a name for a partial match | Done |
| `/mt cast[p] spell [on target]` | `cast(spell, target)`, with `*` in a name for a partial match | Done |
| `/mt combatstate`, `/mt attack_melee` | `combat.mode(name)`, `combat.attack(world.nearest("monster"))` | Done: in melee and with missiles, and with `chase = true` for a creature out of reach |
| `/mt vendor ...` | `vendor.open`, `vendor.buy`, `vendor.sell` and `vendor.close` | Done |
| `/mt fellow ...`, `/mt trade ...` | `fellowship.create`, `recruit`, `dismiss`, `quit` and `disband`, `trade.open`, `trade.add`, `trade.accept` and so on | Done |
| `/mt face`, `/mt jump`, `/mt movement` | `movement.turn_to(degrees)`, `movement.jump(power)`, `movement.start(direction)` and `movement.stop`. `movement.face`, `go_to` and `follow` are this client's own | Done. Tried against a server: `start`, `stop` by a cast, and `go_to` |
| `/mt autopack`, `/mt opt ...`, `/mt dumpspells` | Mag-Tools' own features and settings | Not planned as commands. A script can do what autopack does with `inventory.move` |
| `/mt send`, `/mt click x y`, `/mt get xy`, `/mt client minimize` | Keys, the mouse and the window | Not applicable: these clients have no window |

## How it is built

- **[Lua-CSharp](https://github.com/nuskey8/Lua-CSharp) 0.5.8** (the `LuaCSharp` package), a Lua 5.2 interpreter in C#. It is pre-1.0.
  - A C# function called from Lua can await, which is what lets `sleep` and the server's answers pause a script without a thread.
  - Stopping a script cancels a token that the interpreter checks as it runs, so even `while true do end` stops. Tried: a waiting script and a busy one each stopped within 2 ms of being asked.
- **`Script`** runs one file for one `GameClient`: it reads the file, makes the state, runs the main part, and hands events to handlers. **`ScriptLibrary`** has the functions, and **`ScriptValues`** makes the tables.
- **Whoever runs the script gives it the server's messages** (`Script.OnMessage`), since a client's messages have one reader. The CLI's session and the TUI's loop each do.
- **One piece at a time** is a lock that the running code holds and lets go while it waits. A handler runs on a Lua thread of its own, because the main part may be in the middle of a wait.
- **`LootRule`** is one rule for loot. **`AppraisedItem`**, in Core, has an item's numbers from its appraisal, worked out and rounded as the retail client's examination window does (`ItemExamineUI`).
- **`ScriptTeam`** is what the scripts of one program share. The CLI makes one and gives it to every session, and each server's scripts have their own part of it. **`SavedValues`** is one character's file. It is written beside the old one and then put in its place, so a program that is killed leaves one or the other whole. Both hold values as JSON (`ScriptData`), because a Lua value belongs to its own script.
- **A script that starts at the character list** is the same `Script`. It follows `GameClient.StateChanged`, and its functions about the world are wrapped once, when they are made (`ScriptLibrary.World`): the wrapper answers when no character is there, and when one leaves in the middle of a wait.
- **`ScriptFiles`** has the files, and checks their names. **`LootProfiles/`**, in Core, reads and applies loot profiles: `LootProfile` is the file, `LootRequirement` one thing that a rule asks, and `ProfiledItem` the item by Decal's numbers. An answer of "it depends on the examination" is a third one beside yes and no, so an item is examined only when that decides. The sessions of a program share one copy of a file (`LootProfileCache`).
- **`ObjectSearch`** and **`ObjectClasses`**, in Core, find things by place, name and kind. The TUI's lists use the same kinds.
- **`Trade`**, in Core, is the character's trade. The retail client keeps it twice, and so does this: what its window shows (`gmSecureTradeUI`), which a script sees, and what accepting sends back (`ClientTradeSystem`, `Trade`). When the two have a different number of items, a notice goes out in place of the trade, as from the retail client. `ItemUse` opens a trade, because using a player is what does it there.
- **`Fellowship`**, in Core, is the fellowship the character is in (`ClientFellowshipSystem`), with what the buttons of the retail client's fellowship window do (`gmFellowshipUI`).
- **`Allegiance`**, in Core, is the allegiance the character is in (`ClientAllegianceSystem`), with what the buttons of the retail client's allegiance panel do (`gmAllegianceUI`). As that panel does, it asks the server anew whenever the server says who the character's patron or monarch is. That is so in every client, with a script or without.
- **`Navigator`**, in Core's `Routes/`, makes the journeys of `travel.to`, and works the way out again after every portal.
  - `RouteMap` finds the quickest way over all the portals, taking each walk for a straight line at first. Then it looks at the ground of the walks on that way alone, and starts over when one is longer or can't be made. From Holtburg to each town that takes some milliseconds, and the first time 0.15 s. It is shared by all characters of a process, and holds 4 MB.
  - `LandMap` finds the walks over land, in squares of 12 m: around ground that is too steep, by the physics' own triangles, and around landblocks that are all water. `Motion` gets around houses and trees on the way. `RoomMap` tells which places of a dungeon hang together.
  - `portals.txt` has 4,529 portals and 62 places. `tools/portals.py` makes it from a release of ACE's world database (`ACEmulator/ACE-World-16PY-Patches`, AGPL-3.0). The retail client has no such list, and nothing of it is sent.
- **`IdlePeace`**, in Core, looks twice a second whether the character is idle. **`Combat`** has `CharacterWorld` hold the character's ground: the server's word that it is to stick to its target, or go to it, is left out.
- **`Resting`**, in Core, has the weapon put away, presses the key of a posture (`ACCmdInterp::OnAction`), and looks four times a second whether the character has recovered or was attacked. In 19 of 120 retail captures a player did it, mostly lying down.
- **`Travel`**, in Core, takes the character through portals and recalls it (`ClientCommunicationSystem::DoLifestone` and the others). It goes by the teleport: the server doesn't answer a recall, and mostly answers the use of a portal after the teleport has begun.
- **`Motion.GoToAsync`**, **`GoToPlaceAsync`** and **`Follow`**, in Core, steer the character with the keys a player would hold (`Pursuit`): [ACE.Physics.md](ACE.Physics.md) says how. A script only calls them.
- **`Inventory`**, in Core, also splits and merges stacks, and `StackRules` has when that is allowed (`ItemHolder::IsMergeAttemptLegal`). The server doesn't say which stack is the new one: the client takes the next of that kind and size that it is told of, as the retail client does (`ACCWeenieObject::DeclareValid`).
- **`Salvaging`**, in Core, is the retail client's salvaging panel (`gmSalvageUI`).
- **`Locks`**, in Core, unlocks doors and chests. The retail client has nothing like it: its player uses a key on a lock, and that is what is sent. The answer to a lockpick that failed has no error in it, so the client goes by the server's word that the door or chest is no longer locked. In the retail captures that comes with the answer, or up to 0.4 s after it.
- **`Inventory.EquipAsync`** and **`Combat`**, in Core, do the equipping and the fighting as the retail client does them (`CPlayerSystem::AutoWear` and `AutoWield`, `ClientCombatSystem`). A script only calls them.
- **`Advancement`**, in Core, raises and trains as the retail client's panels do (`gmAttributeUI`, `gmSkillUI`), and `SkillRules` works out how good the character is at a skill (`CACQualities::InqSkill`). The 2013 client is older than enlightenment, which adds to each trained skill. The server counts it in the captures of 2017, so ours does too, also for running and jumping.
- **`Spellcasting`**, in Core, casts spells as the retail client does (`ClientMagicSystem::CastSpell`): `SpellCatalog` has the dat file's spells, and `SpellRules` what is checked before the server is asked. The server answers a cast as it does a use, so `ItemUse` keeps both. The spell in a wand is cast by using the wand on its target (`gmSpellcastingUI::Cast`), without the rest of what a double-click on it does. `UseRules` has what may be used on what.
- **`Crafting`**, in Core, uses one thing on another and answers the server's question by the chance in it. `CraftAttempt` reads what the server says of one craft. Retail says what came of a recipe right before its answer to the use, and of a tinker right after it. ACE answers when it asks, and has only the line when the craft is done. For both it is over when there is an answer and a line.
- **`ObjectTable.Changed`** and **`CharacterState.Changed`**, in Core, say what has come, gone or changed, right after the message that did it. The table compares an object before and after, so it doesn't matter which of the server's messages it was. The server describes a thing when it comes into view, and again when it is back, so a second description is an `appear` too. `HitTaken`, `HitDealt` and `AttackAvoided` read the attacks: a blow has a message of its own, and a spell only a line of text.
- **`Combat.Select`**, in Core, is the selection, and asks the server what the retail client asks (`gmToolbarUI::HandleSelectionChanged`). In 56 retail captures the client asked for no NPC's health, and for the mana only of what the character had.
- **`SpellEffects`**, in Core, keeps what the character's spells did. The server tells only in the chat, in a line such as "You cast Imperil Other II on Drudge Skulker, refreshing Imperil Other II", which comes before it answers the cast.
- **The levels of a spell** have no number in the dat file that they share. `SpellCatalog` takes the spells with the same category, school, target and icon for one kind. The category alone has both Flame Bolt and Flame Arc.
- **`GroundContainer`**, in Core, is the corpse or chest that is open (`ClientUISystem::SetGroundObject`, `gmExternalContainerUI`), and `PackRules` chooses where an item picked up goes (`ItemHolder::AttemptAutoMerge`, `AttemptToPlaceInContainer`).
- **`Books`**, in Core, opens a book by using it and asks for each page's text in turn, as the retail client does when its player turns the pages (`gmBookUI::OpenBook`, `SetCurPage`). The retail client also sends the text of a page that the player may write on back to the server when it turns it. `Books` only reads, and doesn't.
- **`Contracts`**, in Core, keeps what the server tells of the character's contracts, and works out how each stands (`CPlayerSystem::UpdateContractTracker`, `gmContractsUI::FillProgressString`). **`QuestLog`** reads the lines of `/myquests`. They have no end, so it takes a second of silence for one.
- **`Housing`**, in Core, keeps what the server tells of the character's house, reads signs and pays the rent (`gmHouseUI`, `gmSlumlordUI::MakePayment`). `RentPayment` chooses what to pay with. The server takes what it needs of a stack, but ACE takes the smallest trade notes first and rounds them up. So when several things are sent, a stack that isn't needed whole is split first, as the retail client does for its player.
- **A change to the guest list is checked against the list.** The server answers with a line of text alone, in words of its own. So the list is asked for right after (`@house guest list`), and what it says decides.
- **`Corpses`**, in Core, notes where the character died and what it wore when the server says that it died, which is before anything leaves it. The way back is this client's own: the retail client only tells its player where the last death outdoors was (`ClientCommunicationSystem::DoCorpse`).
- **`CharacterSettings`**, in Core, changes an option. The server doesn't answer. 21 of the options go out by themselves at once, and a change to another goes out with all of them, as when the retail client's player applies them (`CPlayerModule::IsAutoSaveOption`, `PlayerOptionPage::SaveCurrentValues`).
- **`Shop`**, in Core, is the vendor's shop that is open (`gmVendorUI`), and `ShopRules` its prices and what the vendor buys (`ShopSystem`, `VendorProfile::InqAcceptability`). A purchase or a sale is an item request and a use at once: the server answers it as both.
- **`MaximumVitals`** and **`EnchantmentRules`**, in Core, work out the most health, stamina and mana, and which enchantments work (`CACQualities::InqAttribute2nd`, `CEnchantmentRegistry`). The server sends neither.
- **`Inventory.GiveAsync`**, in Core, gives an item (`ItemHolder::AttemptPlaceIn3D`, `ACCWeenieObject::UIAttemptGive`).
- **Memory:** 1,000 states, each with the libraries open and a small script run, took 18.2 MB of managed memory: about 19 KB each.

**Checked:**

- **Over sockets, against the network tests' scripted server:** scripts that print and wait, talk, hear speech in a handler and with `wait_for`, answer the server's questions or leave them, hear of a trade and accept it, hear of a death, have several handlers for one event, find and move things, fail with the right file and line, and stop wherever they are.
- **Trading against retail captures:** `RetailTradeTests` sends a client every trade event of a capture, and has it accept wherever the capture's player did. Over 89 captures, 30 of them with a trade: all 5,794 events read, each as long as its kind is, and all 57 acceptances are byte for byte what the retail client sent. The retail trade window's three notices that its lists are out of step with the trade go out where retail sent them too. Over 588 more captures, 39 of them with a trade, all 26 acceptances are the same as well. No capture has an item taken back out of a trade (`RemoveFromTrade`): that one is read as the decompilation has it. The low-mana and mana-stone lines are server text in the captures, and the craft question is worded as `AutoPercentConfirmation.lua` expects.
- **The macros, against the scripted server:** `MacroScriptTests` runs each file in `scripts/macros/` as it is, with shorter waits written over the file's own. The craft question answered only at 100 percent; the logout on death; a trade accepted after a listed player, and not after a second acceptance at once, the character's own, an unlisted player's or an unknown one's; a recharge that examines the stones, uses the one with mana, later uses a charge, uses an infinite stone before anything else, and gives up; and the four loaded together by `require`. It also runs `scripts/loadtest.lua` as it is, with shorter waits: setting up uses nothing, and the stone is used when the server warns, with `LOG_WHAT_IS_HEARD` on and off.
- **Giving and casting against an ACE server, 2026-12-24,** two accounts, one at a time, in the training academy:
  - **Casts that came off:** on the character by name and by number, on an item carried and one worn, a bolt that killed a golem, and a ring without a target. The reasons for those that didn't came back: a fizzle, no portal to summon, and "too busy" for a second cast while the first went on to succeed. A character that was turning sent its stop right before the cast.
  - **Gives:** an item that an NPC takes, and three that NPCs refused, with the reason.
  - **Without a focus:** the client declined Flame Bolt VI until the last of the account's own three tapers was in the pack, and the server then took the cast. Shock Wave V takes one taper twice: with one, the client asked and the server declined with `"YouDontHaveAllTheComponents"`. Flame Bolt I came off; the two higher ones fizzled, the character being untrained.
  - **Not tried there:** part of a stack that is taken, and a give to a player.
  - **On the way:** `go_to` went through a closed door that had stopped the server's own walk, and some 40 m toward a golem in 10 s.
- **Looting and hunting against an ACE server, 2026-12-24,** one account, four minutes in the training academy:
  - **`hunt.lua`, with only its settings changed:** it cast two spells with the wand and took up the sword again, killed 45 golems, healed once with a kit (100 to 296 of 296, the health having been lowered with a server command), and cast the spells again when they had less time left than the setting.
  - **Corpses:** found at the script's second look, 0.5 s after the kill, and open 0.03 s after the use. Seven tokens taken.
  - **Chests:** opened in 0.15 s from beside them. One was closed by the client when the character walked off. A potion from a second chest went on the stack from the first; taking one took 0.75 s.
  - **Times and maximums:** a new spell had an hour left there, and ran down. Health at rest was the client's maximum, for two characters.
  - **A script started the moment another was stopped in the middle of looting** got `"YoureTooBusy"` until the server had finished that.
- **Vendors, long ways and the trip against an ACE server, 2026-12-24,** one account, Holtburg:
  - **Buying and selling:** six vendors opened, 13 things bought and 27 sold. The money was right to the pyreal but for one thing: ACE rounds the price of each of several things up, so three books at 21 cost 63 where the client works out 61 ([ACE-ISSUES.md](ACE-ISSUES.md), 26). It refused to buy back water that it had sold: "The Flasks of Water is unsellable."
  - **A place:** 1 km across country and back in under 100 s each way, from inside a house and into it again.
  - **`hunt.lua`, with only its settings changed:** ten kills, 35 things taken, 1 km to the shopkeeper, 22 things sold for 30,694, the 12 that this vendor doesn't buy kept, one bought, and back to the hunt.
  - **What it showed was wrong, and is put right:** doorways that a search missed from some spots, and 1.5 m being nearer than a counter lets anybody come. Nine visits to those vendors after that all came off.
  - **Not tried there:** a sale taken in part, and a vendor with a currency of its own.
- **Shooting against an ACE server, 2026-12-24,** one account, in the training academy:
  - **Each kind of weapon** killed: a bow, a crossbow, an atlatl, a slingshot (which takes atlatl darts there) and thrown daggers, at 5 to 31 m. An attack took 1.4 to 3.4 s when the first shot killed.
  - **Ammunition:** put on, added to what was on, put in the place of another kind, and refused for the wrong weapon.
  - **Out of ammunition** several times, with arrows, and with daggers thrown to the last one. ACE says it again, and leaves missile mode again, a moment after a character without any goes into that mode, even if it has put some on since: put it on first.
  - **A creature behind a wall** ended in `false, "timed out"` and a count of misses, and the next attack went out and killed. Before `combat.attack` waited for the server to end the first, the next came back at once as `ActionCancelled`.
  - **Called off** before the shot, and begun while running: the character stopped first.
  - **`hunt.lua` with a bow:** 22 kills in two runs, with arrows put on when they ran out.
  - **Not tried there:** a target out of range.
- **Trading and fellowships against an ACE server, 2026-12-24,** two accounts together in Holtburg, one of which did what the other's tells asked for:
  - **Trades:** opened with `trade.open` and by using the player, beside them and from 35 m away, where the server walked the character over in 3.7 s. Four went through, one of them with a player who ran `AutoTradeAccept.lua`. 94 things were offered one after another: ACE refused the 14 attuned ones, each with its line, and the client a sack whose contents were offered already.
  - **What ends or stops one:** declined, reset, closed by either side, by the client a second after the other walked off, and by the server at a combat mode. Refused with a weapon drawn, and to a player who ignores trades.
  - **Fellowships:** created, joined, declined, refused by a player who ignores them, opened and closed, led by the other, dismissed from both sides, quit by the leader, and disbanded. With `watch` the other's stamina came as they jumped.
  - **Not tried there:** a third member, an invitation nobody answers, a trade into a full pack, and an item that a player may have only one of.
- **Traveling against an ACE server, 2026-12-24,** two new characters, Holtburg and the Town Network:
  - **Recalls:** to the lifestone and the marketplace, 21 to 22 s each. Refused in the training academy, without a house or an allegiance, to the arenas for a character that isn't a player killer, while another was under way, and after a jump and a walk of 30 m.
  - **Portals:** from 86 m away in 19 s, and from 26 m on the other side in 14 s.
  - **`hunt.lua`, with only its settings changed:** through two portals to a vendor, back by a recall, and back to the hunt after a death.
  - **Not tried there:** the house, mansion and hometown recalls that succeed, the arenas', and a portal that refuses the character.
- **`travel.to` on FrostfACE,** on 2026-12-25, with two new characters:
  - **Through the Town Network:** Holtburg to Shoushi in 42 s, on to the Facility Hub in 33 s, out of it to Cragstone in 76 s, and 270 m on to a point of the map.
  - **Far off:** Arwic to Bandit Castle in 204 s, by two portals and 1 km on foot, and 710 m around steep ground to a portal in 149 s. The marketplace by a recall.
  - **Through a row of ten portals** near Arwic: in the first run the character brushed a wrong one, and went on from where that led. Since then walks keep clear of them, and the same way came out right.
  - **Killed by monsters** on four journeys, and told so. For the long ones the server was told not to let monsters attack.
  - **Not tried there:** a recall to the house, a portal that refuses the character, and one that isn't where the list has it.
- **Holding ground, chasing and resting on FrostfACE, 2026-12-25,** two new characters in Holtburg, against drudges:
  - **Holding:** it struck from 5 m off for 45 s without moving, and killed or outlasted up to four at a time from one spot, turning to each. One 12 m off was refused at once. For one 2.8 m off behind a house's wall the server set the character off, with and without charging: it stayed, and the attack ended within 0.2 s.
  - **Chasing:** from 5 and 12 m off it went up to the drudge and fought there.
  - **Peace when idle:** 3 to 5 s after the last blow, and the weapon out again for the next attack. In 26 s stamina went up by 9 in melee mode and by 15 in peace mode.
  - **`hunt.lua`,** as it is and with `CHASE = true`. A drudge that threw things from 5 m killed the character that held its ground.
  - **Not tried there:** going after a creature that runs away in the middle of a fight, with a bow or as a mage, and a player killer, whose place ACE works out for itself.
- **Resting on FrostfACE, 2026-12-25,** two new characters in Holtburg:
  - **Recovery:** in 25 s stamina went up by 15 standing, 30 crouching, 38 sitting and 45 lying down, and mana by 5 in each.
  - **Attacked** by a drudge while lying down: on its feet within 0.2 s of the blow.
  - **From melee mode, also right after a fight:** sitting within 0.1 s, and it stayed so. An attack from lying down drew the weapon first.
  - **It got up** for a walk, a recall, a change to melee mode, and to eat bread. A jump was refused.
  - **Not tried there:** a missile or a spell that ends a rest, and a mage's rest for mana.
- **Stacks, jewelry and salvage against an ACE server, 2026-12-24,** two new characters in Holtburg:
  - **Stacks:** split into the main pack and a sack, merged in part and whole, 7 of 250 dropped and picked up onto the stack again, and four of nine trade notes sold.
  - **Worn:** two rings, two bracelets and an amulet, a third or second of each refused; two shields, a torch, a sword and a bow in each other's place, and a shield refused with the bow.
  - **Salvage:** six things of five materials in 2.5 s.
  - **Refused:** a drop in the middle of a jump and one of something offered in a trade, by the client; splitting what is offered, by the server.
  - **Not tried there:** a cloak, a trinket, aetheria, and several materials at once.
- **Leveling against an ACE server, 2026-12-24,** two new characters given experience with a server command:
  - **Raised and trained:** four attributes, the three vitals and four skills by up to 23 points, and two skills trained, each request answered within about 0.1 s. The sample above raised 259 points in 26 s, and stopped when the next one cost too much.
  - **Refused, all by the client:** more points than there are, more experience and more credits than the character had, and training a trained skill and one that is retired. So the server's own refusals haven't been seen there.
  - **Values:** all 47 attributes, vitals and skills were as the server's own list has them: before and after, with 61 enchantments, after a death, with both, and with the enchantments gone.
- **Allegiances against an ACE server, 2026-12-24,** two characters in Holtburg:
  - **Sworn** from 8 m away in 4.3 s, with the walk, and beside each other within 0.1 s. Broken by the vassal, by the patron, and with a patron who had logged out, each within 0.1 s.
  - **Refused:** declined, ignored by the option, busy with another offer, and not answered, which ACE says after 30 s. By the client: a door, a second patron, and the character's own vassal.
  - **A patron who logged out** was still `online` until `refresh`.
  - **Not tried there:** more than two members, a full patron, a locked allegiance and a ban.
- **Books and contracts on FrostfACE,** on 2026-12-25: a letter read in the pack; five contracts that a server command gave, two of them abandoned. FrostfACE has `/myquests` off, so **`quest.list` hasn't run against a server** beyond being told so. A book that stands in the world hasn't been tried.
- **Books and contracts against retail captures:** in 819 captures all 169 books that were opened and all 20,394 messages about contracts are read. In 158 the list of pages came before the answer to the use, and in 11 after it. None had the pages' text.
- **A house on FrostfACE,** on 2026-12-25, an apartment that a new character got with a server command and gave up again:
  - Its rent, with 10,000 owed, 8,375 pyreals in the pack and five notes of 10,000: one note paid it. Refused with too few pyreals, and when it was paid already.
  - The guest list: somebody who doesn't exist, a guest with and without the chests, the house open and closed. The allegiance was refused, as the character had none.
  - The chest: a letter put in, found there by a guest, and taken out again. A helmet put on a wall hook and taken back; a letter and an attuned thing refused.
  - **Not tried there:** an allegiance's access, a house other than an apartment, and rent in anything but pyreals.
- **Houses against retail captures:** in 729 captures the 8 payments of rent come to what the server then said was paid, the 37 signs that were read are told from other things, and the 15 things put on hooks would be sent. No capture has a guest list or a change to one.
- **Corpses on FrostfACE,** on 2026-12-25, with two new characters:
  - **Recovered:** from the lifestone at Holtburg on foot, two corpses in one go: six things in 24 s, and a breastplate that went back on. In a room indoors, two things in 2 s.
  - **Not walked to:** the corpse in Holtburg from a lifestone indoors, refused at once.
  - **Permissions:** refused with the option off, given, taken back, given again, and one for somebody who isn't there. The friend took all three things from the corpse.
- **Not run against a server:** a corpse the character may not loot, a tinker, and three of the macros.
- **Equipping and fighting, against the scripted server:** boots in the way refused without a request; a two-handed weapon wielded after the sword and then the shield went to the pack; a mode the weapon doesn't allow refused; an attack through a blow landed and a blow evaded to the server's end, answered with a cancel as the retail client answers; a long fight left to go on while blows came, and given up when they stopped.
- **The combat messages against retail captures:** in 120 captures, 3,809 mode changes, 148 melee attacks and 19,974 health queries are rebuilt byte for byte, and 525 attack-done and 48,865 health events read to their last byte. 102 of the 148 attacks didn't follow a movement message, so one isn't needed ahead of an attack by a character that is standing still.
- **Melee and wands on FrostfACE,** on 2026-12-25, with two new characters that were deleted afterwards:
  - **One blow at a time,** with one-handed and two-handed weapons at a power of 0, 0.5 and 1: a stronger one took up to a second longer. It struck after running, and a cancel or peace mode 0.4 s into a full bar sent nothing. With repeated attacks, fights of 3 and 7 blows.
  - **From a wand:** a stein's spell on the character, a recall orb that took it away, and lightning that killed two drudges, 2 s each. Refused by the server: too little skill, and a dead target. By the client: no target, the wrong one, and peace mode.
- **Saved values and teamwork on FrostfACE,** on 2026-12-25, with the CLI itself and two new characters at a time, deleted afterwards:
  - **`team.lua`** twice in a row: each character counted its second run, had a spot of its own, and got the other's place.
  - **A fight together:** one claimed three drudges in turn, told the other, and both attacked: a sword and a wand's lightning. The other was refused each claim. Both added up their kills and saved them.
  - **200 questions** to a script that began to listen 3 s late: all were answered, in 2.7 s.
  - **Not tried:** more than two characters.
- **Loot rules on FrostfACE,** on 2026-12-25, with two new characters, deleted afterwards:
  - **30 random items** of the server's sixth tier were checked in 4.4 s, and each decision agrees with the item's numbers. 17 of them were salvaged in one go.
  - **`hunt.lua`, with only its settings changed:** it killed drudges, took what the rules said, and salvaged it between fights. It didn't sell in this run.
- **Gear and locks on FrostfACE,** on 2026-12-25, with two new characters, deleted afterwards:
  - **Outfits:** two weapons, a sword and a shield, a bow, and the two weapons with their hands swapped, each change in 0.2 s, and in combat mode in 2.3 to 3.5 s. One was saved, and put on by the next run.
  - **Fighting with a sword and a dagger:** three drudges killed in melee mode.
  - **Chests:** a wrong key was refused, the right one opened the chest, and a rare key that opens anything was left alone. A lockpick opened another chest at the first try, and failed ten times on a door that was too hard for it.
  - **Doors:** `go_to` with `unlock` was told that a door was locked, tried a lockpick and then the right key, and was through in 1.7 s. Without it the character turned to another way, too long for the 40 s it had.
  - **Not tried there:** an outfit with full packs, and a door that somebody else has open.
- **Gear and locks, against the scripted server:** `GearAndLockTests` has a script unlock a chest, hold a weapon in each hand and change outfits, and compares what is sent. It has the refusals, and an answer to a lockpick before and after the lock opens. `CharacterWorldTests` has a locked door left at once, unlocked on the way, and given up.
- **Gear and locks against retail captures:** `RetailLockTests` has the client read what became of 416 keys and lockpicks used in 920 captures. It has each of the 307 locks that opened and the 5 lockpicks that failed right. The server refused 103, and said nothing of one. The 27 weapons that players put in the left hand go where the client puts them.
- **Loot rules, against the scripted server:** `LootTests` has the order of the rules, what is examined and what isn't, each kind of condition, and each mistake in a rule. `HuntingScriptTests` has `hunt.lua` examine, take and salvage.
- **Appraisals against retail captures:** in 160 captures, players examined 26,337 items. All of their numbers are within what an item can have, and every spell on them is in the dat files. 11 were without success.
- **Saved values and teamwork, against the scripted server:** `SavedValuesTests` has what is saved read by the next script and by people, what can't be saved, a broken file left as it is, and a folder that can't be written. `ScriptTeamTests` has two scripts share values and messages, race for a hundred claims, and answer each other at once, and runs `team.lua`. The CLI's tests have two sessions in one team.
- **Melee, against the scripted server:** `MeleeTests` has the wait for the bar, the stop before it, and a blow that isn't sent because it was cancelled, its target is gone or the character left melee mode. `SpellcastingTests` has a script cast from a wand.
- **Melee and wands against retail captures:** in 920 captures, 74,050 melee attacks are ones the client would send, and are rebuilt byte for byte. 370 more were on something the server had just taken away. 719 attacks below full power came right after the character stopped, and all but 16 waited for the bar as the client does, most of them within 0.2 s of it. After a stop, many at full power went out sooner than a full bar, evenly spread over that second, so **the wait at full power, and the faster bar for two weapons, are by the decompilation only.** All 21 casts from a wand and 3,031 uses of one thing on another are ones the client would ask for, but for 2 with something it hadn't been told of. `RetailMeleeTests` does the same for two captures, or for a folder.
- **Shooting, against the scripted server:** `MissileTests` has a script shoot until its arrows are gone and put on more. It has the wait until the character is ready, a shot cancelled before it goes, a killing shot, one that hits a wall, one that lands after the attack is over, a character that stops first, and ammunition and thrown weapons put on, added to and put away.
- **Shooting against retail captures:** in 201 captures, 9,286 missile attacks are ones the client would send, and are rebuilt byte for byte. 12 more were on something the server had just taken away. 31 went out while the last the server had said of the character was something else than standing ready. All 1,054 weapons and stacks of ammunition wielded, and 2 added to, are what `equip` does. `RetailMissileTests` does the same for two captures, or for a folder. The attacks were all with bows and crossbows, so **thrown weapons, slings and atlatls are by the decompilation only.**
- **Items, against the scripted server:** `ItemsTests` has a script split and merge stacks, drop part of one and salvage, and puts on jewelry, shields and a weapon for the left hand. It compares what is sent byte for byte, and has the refusals and the server's answers in retail's order and in ACE's.
- **Items against retail captures:** in 812 captures, 2,917 merges, 31 splits, 7 stacks dropped in part and 770 salvagings of 1,199 items are ones the client would send, byte for byte, and there is none it wouldn't have. 74 more requests were about something it hadn't been told of, or that was just gone. Of 488 pieces of jewelry, shields and weapons for the left hand put on, 470 went where the client puts them. The other 18 look dragged there: weapons to the left hand, and a few pieces of jewelry to the left side first. `RetailItemsTests` does the same for two captures, or for a folder.
- **Raising and training, against the scripted server:** `AdvancementTests` has a script raise an attribute, a vital and a skill, train skills, and list its skills and spells with enchantments on. It compares what is sent byte for byte, and has the refusals and the server's answers as retail sent them and as ACE does.
- **Raising and training against retail captures:** in 812 captures, 2,426 raises, 1,061 of them by ten, and 35 trainings are ones the client would send, byte for byte. 20 more were raises of a vital by ten with the experience for only one, which the retail client's button lets through by mistake; the server refused each, and ours doesn't ask. After a raise the server says what the attribute or skill is now: all 2,282 times, it is what the client works out. `RetailAdvancementTests` does the same for one capture, or for a folder.
- **Events against an ACE server, 2026-12-25,** two new characters in Holtburg and the training academy: a visitor that came and logged out, monsters made and killed, 28 blows with the health left after each, items made, dropped, picked up, merged and lost at a death, a level, vitae that began and ended, and a monster's spell. A spell that hurts wasn't seen: that rests on the captures.
- **Hits, misses, files and loot profiles against an ACE server, 2026-12-25,** a new character in Holtburg and the training academy:
  - **Events:** its own hits and misses, blows taken and avoided, a kill, a death, monsters that moved, a corpse and a shop opened and closed, what was selected, changed properties, and a portal.
  - **A loot profile** of five rules, by damage, cantrips, armor, number of spells and value: for all 41 things carried, 25 of them random loot, it decided what the script worked out itself from `appraise`. Two rules by color loaded and gave believable answers, no more than that.
  - **A shop didn't open** from where the character stood, 5 m off and further, in three tries. After `go_to` it did. The commit before this work does the same. Something in the way of the server's straight line would explain it, which wasn't looked into.
- **Going through characters, against an ACE server, 2026-12-25,** two accounts: `list-characters.lua` wrote down all 4 characters of one in 53 s. On the other a script went from one straight to the next, logged out, and entered again with the same one. Entering took about 4 s and leaving 6 s, which is the server's time.
- **Files, loot profiles and the character list, against the scripted server:** `FileScriptTests`, `LootProfileTests` and `AccountScriptTests`.
- **Events against the scripted server:** `EventTests` has a script hear each kind.
- **Hits, misses, moves and properties against retail captures:** in 40 captures with 2.1 million messages, `RetailEventTests` counted 10,308 hits of the character's own, 30,129 attacks that somebody avoided, 43,797 changed properties and 516,026 moves, and what the listeners were told always agreed with the object table and the character.
- **Events against retail captures:** `RetailEventTests` adds up what the listeners are told, and has it agree with the object table: in 100 captures with 3.3 million messages, 154,000 things that appeared, 103,000 that left and 21,800 changes to what was carried, it always did. Of 6,485 hits, 5,580 came right after a loss of just that much health; the rest are mostly several at once. Listening takes no time that could be measured.
- **Crafting and tinkering, against an ACE server, 2026-12-25,** two new characters:
  - **Arrows:** 16 bundles, most at 99 percent, and none failed. Declined at 99, 98 and 95 percent without `chance`, and with the option off.
  - **Tinkering:** at 5 to 46 percent, 1 came off and 5 failed, and were told so. The bag and the item were gone. Nothing was used up by a chance that was declined.
  - **A yes sent at once** was refused with `"YoureTooBusy"` 13 times in 16. Half a second later all 24 were taken, 6 of them by `AutoPercentConfirmation.lua` after a plain `use`.
- **Crafting, against the scripted server:** `CraftingTests` has a script craft in retail's order and in ACE's, with a chance that is good enough and one that isn't, failures, refusals, somebody else tinkering nearby, and the option off.
- **Crafting against retail captures:** in 1,121 captures, players were asked about 186 crafts and declined 16. Of the rest, 152 came off, 13 failed and 3 were refused, and in each case that agrees with what became of the things. `RetailCraftTests` does the same for one capture, or for a folder.
- **Fighting with magic, against an ACE server, 2026-12-25,** two new characters as mages:
  - **`hunt.lua` as a mage** killed 5 to 7 drudges in each of three runs of 80 s. It weakened each, took loot, and looked after its stamina and mana with spells, with lower ones as the mana ran out.
  - **What spells did:** `"landed"` and `"surpassed"` were as the server's lines have them, on the character, on worn armor and on monsters. No monster resisted one, so **`"resisted"` is by the retail captures only.**
  - **`magic.best`** chose lower levels as the skill, the wanted chance and the mana allowed. The components were found by the names the items have.
- **Fighting with magic, against the scripted server:** `MagicTests` has a script choose spells by skill, components and mana, count components, and weaken a monster until it is told that the spell has landed. `HuntingScriptTests` has `hunt.lua` fight as a mage.
- **What spells did, against retail captures:** in 920 captures, the client knew what 1,874 of 1,901 enchantments, boosts and transfers had done when the server answered the cast. Of 2,032 casts that might have fizzled 88 did, and `magic.chance` expects 111. One character who did better than its skill makes half of that difference. `RetailMagicTests` does the same for one capture, or for a folder.
- **Giving and casting, against the scripted server:** `GiveTests` and `SpellcastingTests` have a script give a stack, part of one and a single item, and cast on itself, on a creature, on an item and without a target, and compare what is sent byte for byte. They have each refusal, the server's reasons as retail servers sent them and as ACE does, a second cast refused as too busy while the first goes on, and a walking character that stops first.
- **Casts against retail captures:** the client was asked about each of 124,350 casts in 339 captures. It would send 124,129 as retail did, on the same target. It would decline 175 of a spell the character didn't know, which the server refused too, and 46 on something the server had taken away up to 17 ms before. `RetailCastTests` does the same for three captures, or for a folder. Every caster in them had a focus or the augmentation, so **the components of a character without one are by the decompilation only.**
- **Gives against retail captures:** 2,578 gives in 169 captures all pass the client's checks but two, in which the player gave an NPC the character itself. All but two offered the whole stack.
- **Looting and hunting, against the scripted server:** `ContainerTests` has a script open a corpse, take a stack and a sword, and close it, and has the ways a container isn't opened, closes or is left. `HuntingScriptTests` runs `hunt.lua` as it is, from its first spell through a fight and a healing kit to a looted corpse and its death, with a bow until its arrows are gone and it puts on more, and on a trip to a vendor and back.
- **Buying and selling, against the scripted server:** `ShopTests` has a script open a shop, buy, and sell two things at once, and compares what is sent byte for byte. It has the refusals, the server's answers in either order, a sale taken in part, a vendor's own currency, and the ways a shop closes.
- **Buying and selling against retail captures:** 627 purchases and 234 sales in 488 captures are rebuilt byte for byte. All 749 whose price can be checked cost or paid what the client works out. The server refused 19, all or in part. The client wouldn't have asked for four, of things that the vendor doesn't buy, and the server took none of those things. `RetailShopTests` does the same for one capture, or for a folder.
- **Trading and fellowships, against the scripted server:** `TradeTests` and `FellowshipTests` have a script do each thing above, and compare what is sent byte for byte. They have each refusal, the server's answers as retail servers sent them or as ACE does, and what ends a trade or a fellowship in the middle of a request.
- **Ways through the world:** `RouteTests` has one to every town, by level, quest and recall, and around steep ground. An island has none by land.
- **Holding ground, chasing and resting, against the scripted server:** `HoldAndChaseTests` has a target out of reach, the server setting the character off, a creature that moves off in the middle of a fight, and the weapon put away and drawn again. `HuntingScriptTests` has `hunt.lua` stay and chase.
- **Sitting and lying down, against the scripted server:** `RestingTests` has each posture as one message, a rest that ends with recovery, a blow that missed, a motion of the server's, the timeout and death, and one from melee mode, which waits for the server to put the weapon away.
- **Traveling, against the scripted server:** `TravelTests` has a journey with `travel.to`, each recall, a portal beside the character and one it walks to, the refusals, and the `teleport` event. `HuntingScriptTests` has `hunt.lua` go through a portal, recall, and come back from a death.
- **Recalls against retail captures:** `RetailTravelTests` holds what the client takes for a recall's end against a capture, or a folder. In 812 captures, 400 recalls teleported and 14 were refused, as the client would have it. One, in one capture, had neither. The slowest teleport began 18 s after the request.
- **Allegiances, against the scripted server:** `AllegianceTests` has a script swear, break with its patron and with vassals, and list the members. It compares what is sent byte for byte, and has the refusals and the server's answers as retail sent them and as ACE does.
- **Allegiances against retail captures:** `RetailAllegianceTests` has the client swear and break where the capture's player did, and gives it what the server sent. In 3,287 captures, 52 offers and 8 breaks go out the same and come to the same end. After each of 112 changes of patron or monarch both clients ask for the allegiance anew. The test does it for two captures, or for a folder.
- **Fellowships against retail captures:** `RetailFellowshipTests` replays the fellowships of a capture, or of a folder. Over 588 captures, 69 of them with a fellowship: 270 full updates and 22,942 of a member read, 23 names that the client would send as they are, and 239 invitations that it would have sent. In the three captures where a leader with others quit, the client passes the leadership to the same member as retail. Six times a full update was the first word of a member who came or went, so the events go by those too. All 12,828 other players described there are ones whose use opens a trade.
- **Against 197 retail captures:**
  - **The maximum vitals:** 5,485 times a vital came to rest exactly on the client's number. It went over it 146 times: 127 within 10 s of an enchantment changing, and 19 in one capture, by 3 points, unexplained.
  - **Where a pick-up goes:** of 208 that retail put on a stack, the client finds one for 207, the same one for 197. Of 2,689 put in a pack, it chooses the same one for 2,146. The rest went to a side pack that the player had chosen.
- **Moving, against the scripted server:** a script runs, turns and jumps its character on the land of the dat files, turns it to somebody, takes it there and has it follow, to a place by its position and by the map's coordinates, each way of `path`, and a client without the files says why it can't. `Core.Tests/Movement` compares the movement itself with the retail client's, from captures, and has the ways a `go_to` ends and the ways around: past somebody, around a house, and to an object that others stand around.
- **In the CLI:** a session's script starts in the world and again after a drop; `logout()` ends the session; `/script` and `/scripts`; a question nobody answers, or that a script leaves, is answered no; the exit code.
- **In the TUI:** the command line's script, a question answered without a box, one the script leaves put to the player, and `/script` typed.
- **`loadtest.lua` against an ACE server, 2026-12-01**, one account, runs of four to seven minutes:
  - **Setup:** the 22 commands went out 0.1 s apart, and the teleport command took the character somewhere new each time.
  - **Gear:** boots taken off and put on again by pattern, and a pike wielded in place of the mace and the mace put back, each of which sent the mace or the pike to the pack first.
  - **Fighting:** in the last six-minute run, 14 attacks, 139 blows and 11 kills, with fights of 1 to 31 blows and none stuck. With the limit at 2 m; attacks at up to 3.5 m worked too.
  - **Out of reach:** a creature 6.3 m off got no answer in 22 s, nine times running, while the server's own position for the character wandered toward it.
  - **Moving on:** when nothing came within reach for the set time, the character teleported again and found more.
  - **Objects:** the client's count of known objects stayed between 7 and 44 across the teleports, where before it only grew.
- **Against an ACE server, 2026-12-01:** `scripts/testing/look-around.lua` (then `scripts/look.lua`) with one account read the character, 56 things nearby and an Olthoi's health, and logged out. Ten accounts ran a ticking script for two minutes, one had its script changed and another stopped while they ran, and all left on `/quit` with exit code 0 and no warnings.

**Not done:**

- **A try of `follow` and the other paths of `go_to` against a server**, and then fights further off than 4 m in the load test.
- Listing what is in a pack that is sold: its player may drop a full one on the shop.
- Locking a fellowship, which the retail client's window has no button for.
- What the retail client's `@allegiance` commands do: officers, bans, the message of the day, the name, the lock and the chat room. An event for a member who comes or goes.
- The lines for a death and a kill as `chat` events. The retail client puts both in its chat window (`ClientCombatSystem::HandleVictimNotificationEvent`).
- A loot profile's rules for combining salvage, and the color of a kind of armor.
- A team of scripts that run in more than one program.
- Limits on a script's memory or time. A script that loops without waiting holds one thread until it is stopped.
- A published Native AOT build with a script in it. Lua-CSharp says it needs no code generation at run time; that is untried here.
- 1,000 scripted sessions against a server. The 19 KB above is the states alone.
