---
title: The character
parent: Scripting
nav_order: 4
---

# The character
{: .no_toc }

What the character is like now, what it can do, and what it spends its experience on.

1. TOC
{:toc}

## What it is like

| Function | Returns |
|---|---|
| `character.id()`, `character.name()`, `character.level()` | |
| `character.health()`, `character.stamina()`, `character.mana()` | As they are now |
| `character.max_health()`, `character.max_stamina()`, `character.max_mana()` | The most each can be now, with the enchantments on the character. `nil` without the [dat files](../getting-started.md#the-dat-files) |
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
| `character.posture()` | `"stand"`, `"crouch"`, `"sit"` or `"lie"`; `nil` without the dat files. See [Resting](#resting) |
| `character.property(name)` | One of the character's properties by ACE's name, such as `character.property("NumDeaths")`. `nil` when it doesn't have it |
| `character.properties()` | All that the server has told, as a table by those names |
| `character.burden()` | Two numbers: how much it carries, and how much it can before it slows down |
| `character.vitae()` | The penalty for dying, from 0 for none: 0.05 is 5% |
| `character.in_portal_space()` | `true` from the server's teleport until the character has arrived |

- **Lua passes a second value on only at the end of a list.** `print("Strength", character.attribute("Strength"))` shows both numbers, and `print(character.attribute("Strength"), "Strength")` only the base.
- **`time_left` counts any spell of the same kind that is as strong or stronger.** With Strength Self VI on, there is no need for Strength Self I, and the time is VI's. One that doesn't end gives `math.huge`. For a name that no spell has, or a name without the dat files, it is `nil` and why.
- Of several spells of one kind only the strongest works, so `character.enchantments()` has only that one. The penalty for dying isn't in it, and nor are spells on an item itself, such as Impenetrability on a coat: `character.time_left` counts one that the character cast on itself since it logged in. What worn or wielded items give the character is, without a `time_left`.
- The time runs down to 0 a while before the server ends the spell: 10 to 16 s in the retail captures.

## Experience and skill credits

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
- They take the [dat files](../getting-started.md#the-dat-files), which have the costs. Specializing a skill isn't something the retail client asks for: that is done in the world, at a temple.

## Titles

| Function | Does |
|---|---|
| `title.list()` | The titles the character has: `id`, `name`, and `shown` for the one under its name |
| `title.show(title)` | Shows another of them, by name or ID: `title.show("Warrior")`. Returns `true`, or `false` and why |

- `client_local_English.dat`, beside the other [dat files](../getting-started.md#the-dat-files), has the titles' names. Without it they are ACE's names for them, which are mostly the same.

## Resting

| Function | Does |
|---|---|
| `rest(posture)` | Has the character `"sit"`, `"crouch"`, `"lie"` down or `"stand"` up, and returns at once. It stays that way until it moves or is told otherwise |
| `rest(options)` | Has it lie down until it has recovered, waits for that, and gets it up. With no options it rests until health and stamina are full |

- Both return `true`, or `false` and why. They take the [dat files](../getting-started.md#the-dat-files).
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
