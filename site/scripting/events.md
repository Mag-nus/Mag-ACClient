---
title: Events
parent: Scripting
nav_order: 3
---

# Events
{: .no_toc }

What happens in the world comes to a script as events. `on(event, handler)` listens to one, and `wait_for(event, seconds)` waits for the next.

1. TOC
{:toc}

```lua
on("chat", function(message)
    if message.kind == "tell" then print(message.sender .. ": " .. message.text) end
end)

local kill = wait_for("kill", 30)       -- nil after 30 seconds without one
if kill then print(kill.text) end
```

## All events

| Event | The handler gets |
|---|---|
| `allegiance` | `kind`, `id` and `name`. `online` or `offline`: a member of the allegiance has logged in or out. `joined` or `left`: the character has a new patron or vassal, or has one no longer |
| `appear` | The thing that has come into view, as an [object](world.md#what-an-object-holds) with its `kind`, `name` and `distance`: a player walks up, a monster is born, an item is dropped |
| `appraise` | What `appraise` returns, and `name`: the server has told about something that a script or the player examined |
| `avoid` | The character avoided an attack. `kind`: `evaded` for a blow or a shot, `resisted` for a spell. `attacker`: its name |
| `change` | `kind`, `before` and `now`: something about the character, or how many it has of an `item`. See [its kinds](#the-kinds-of-change) |
| `chat` | `kind`, `text`, and `sender`, `sender_id`, `channel`, `room` or `error` (ACE's name for a numbered error, such as `YoureTooBusy`) when there is one. `kind` is `speech`, `emote`, `tell`, `channel`, `room`, `servertext`, `transient`, `popup` or `error`. `type`: the retail client's kind of line, which decides its color, by ACE's name, such as `Magic` or `Combat`. What the character has [squelched](players.md#squelching) doesn't come |
| `close` | The corpse, chest or vendor whose window has closed, as an object |
| `confirmation` | `kind` and `text`: one of the server's yes-or-no questions. `kind` is `Fellowship`, `SwearAllegiance`, `AlterSkill`, `AlterAttribute`, `CraftInteraction`, `Augmentation` or `Yes_No`. Return `true` for yes and `false` for no. Return nothing to leave the question alone. |
| `death` | `text`: the line the server sends a character that has died, such as "Frozen Wight Sorcerer's attack stops you cold!" |
| `fellowship` | `kind`, `fellowship` (its name), and `player` and `player_id`: somebody, the character too, came into the character's fellowship or left it, or leads it now |
| `friend` | `kind`, `id`, `name` and `online`: somebody on the friends list has logged in or out (`online`, `offline`), or was put on it or taken off (`added`, `removed`) |
| `hit` | The character has hurt something. `target` (its name), `target_id` when that is what is selected, `damage`, and `critical`. A blow or a shot has `damage_type`, and `part`, the damage as a part of the target's health from 0 to 1; a spell has `spell`. A blow that kills is only a `kill` |
| `hurt` | An attack has hurt the character. `attacker` (its name), `damage`, `critical`, and `health`, what is left. A blow or a shot has `damage_type` and `part`, such as `Slash` and `Head`; a spell has `spell`, its name, also one that drains health |
| `kill` | The character killed something. `text`: the server's line for it, which has the creature's name in it. `creature` and `creature_id`, when it was the one the character last attacked or cast on |
| `leave` | The thing that is gone, as an object without `distance`: it died, was picked up, logged out or went through a portal, or the character has left it far behind |
| `login`, `logout` | `id` and `name` of the character that has entered or left the world. Only for a script that started at the character list |
| `miss` | An attack of the character's did nothing. `kind`: `evaded` or `resisted`. `target`, and `target_id` when that is what is selected |
| `move` | A thing around the character has moved: the object, with its new `distance` and `position` |
| `open` | The corpse, chest or vendor whose window has opened, as an object. What is in it is known by then |
| `portal` | The character has gone into a portal, or something else takes it away. `teleport` comes when it has arrived |
| `property` | `name`, `before` and `now`: one of the character's properties has changed, by ACE's name for it, such as `CoinValue` or `NumDeaths`. A side that it doesn't have is missing |
| `select` | The object that is selected now, or `nil` when none is |
| `team` | `from`, `from_id` and `script`: whose script sent the character's script a message, with `team.say` or `team.tell`. `message`: what it sent. `to_all`: whether it went to the whole team |
| `teleport` | `position`, as `character.position()` has it. The character has arrived somewhere: through a portal, by a recall or a spell, after its death, or because somebody else took it there |
| `title` | `id` and `name` of a title the character has gotten (`new`), or has chosen to show (`shown`) |
| `trade` | `kind`, and with it `player` and `player_id`, `item` and `item_id`, `side` or `reason`: a change to the character's trade with another player |
| `update` | A thing that the client knows is different: its name, value, uses, stack or wielder, for one, or a door that has opened (`open`) or a chest that is locked now (`locked`). The object as it is now |

## How handlers are called

- **An event goes to its handlers one after another,** in the order they were set. So scripts loaded together with `require` can each listen to `chat`.
- A script with a `confirmation` handler gets every question first. The first handler that returns something answers it, and the others still hear it. One that no handler returns anything for goes on as if there were no handler: the CLI answers no, and the TUI asks the player.
- The question about a craft that `craft` has begun goes to no handler: `craft` answers it. A handler's yes to any other craft goes out half a second later, because ACE often refuses one that comes at once.
- For `Fellowship` and `SwearAllegiance` the text is only the name of whoever asks.
- **`move` and `update` come often.** In a busy place that is many a second, so do little in their handlers. For one thing's place now and then, ask with `world.position`.
- **`hit`, `miss` and `avoid` go by names,** since the server says only what a creature is called. `target_id` is a guess: what is selected, when it has that name.

## What comes and goes

`appear` and `leave` tell only of what happens while the script listens. For what is around already there is `world.objects()`. After a teleport everything around the character appears.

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

## The kinds of `change`

- `health`, `stamina`, `mana`, `level` and `experience` (all that it has ever earned): `before` and `now`.
- `raised`: `name` is the skill, the attribute or the vital that was raised, and `before` and `now` are its ranks. `trained`: `name` is a skill, and they are `untrained`, `trained` or `specialized`.
- `spell`: the character has learned a spell, or with `learned` false forgotten it. `spell` is its number, and `name` its name with the dat files.
- `item`: `item` and `item_id` are what it is about. `before` is 0 when it is new, and `now` is 0 when it is gone. Putting something on, or in another pack, is no change.
- `enchantment`: a spell has begun on the character or been cast again, or has ended, with `ended` false or true. It has what `character.enchantments()` has: `name`, `spell`, `beneficial` and `time_left`. The server says so 10 to 16 s after the time has run out.

## The kinds of `trade`

- `opened`: a trade is open with `player`.
- `added`, `removed`: `item` is offered, or no longer offered, on `side`: `own` or `partner`.
- `accepted`, `declined`: `player` accepts what is offered, or takes that back. The server says so for the character itself too.
- `failed`: the character can't offer `item`, for `reason`.
- `completed`: the trade went through. A `reset` follows, and the trade stays open for another. It is also a `chat` event, with the error `TradeComplete`.
- `cleared`: a trade both had accepted didn't go through. Nothing is offered any more.
- `reset`: the offers and acceptances are cleared, by a player or after a trade that went through.
- `closed`: the trade is over. Its `reason` says little: ACE sends 1 and 2, which show as `NoMem` and `BadParam`.

`player` and `item` are names, and are missing when the client doesn't know the object. `player_id` and `item_id` are always there. `reason` is ACE's name for a numbered error, such as `AttunedItem`.

## The kinds of `fellowship`

- `joined`: the character is in a fellowship now. `player` is its leader.
- `added`, `left`, `dismissed`: `player` has come, has left, or was put out by the leader. When it is the character itself, it is in no fellowship any more.
- `leader`: `player` leads it now.
- `disbanded`: `player`, its leader, has ended it.
