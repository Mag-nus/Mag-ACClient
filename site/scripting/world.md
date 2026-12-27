---
title: The world around it
parent: Scripting
nav_order: 5
---

# The world around it

Finding things near the character, and learning about them.

```lua
local monster = world.nearest("monster")
if monster then print(monster.name, monster.distance) end

for _, player in ipairs(world.objects({ kind = "player", within = 50 })) do print(player.name) end
```

## Finding things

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
| `appraise(object)` | What the server tells about it: `success`, `properties` (by ACE's names, such as `properties.Level`), `spells` (an item's own) and `enchantments` (those cast on it), a creature's `health` and `max_health`, and an item's [numbers](loot.md#what-a-rule-can-ask-for), such as `max_damage`. `nil` and a reason if the server doesn't answer in 10 s |

- `options` is a table, and every part is optional: `{ partial = true, kind = "npc", within = 50 }`.
- **Names are matched as Mag-Tools matches them:** the whole name, whatever its case. With `partial = true`, a name that has the text in it will do when no whole name matches.
- **A name with a `*` in it is a pattern**, in which each `*` stands for any run of characters: `"Relic*"`, `"*Boots*"`.
- **Selecting something asks the server about it,** as in the retail client: a creature's or a player's health, or the mana of an item the character has.
- Things more than 1 km off are left out: after a teleport the client still knows what it left behind for a while. `world.get` finds those too.
- **Kinds:** `player`, `monster`, `npc`, `vendor`, `portal`, `lifestone`, `door`, `corpse`, `container`, `item`, `unknown`.
- Wherever a function takes an object, it takes the table or the ID. The `inventory` functions that act on an item also take its name or a pattern.

## What an object holds

Every function that finds something returns a table for it. A field that doesn't apply is missing, and so `nil`.

| Field | Is |
|---|---|
| `id` | Its number, which no other object has. An item keeps it |
| `name` | Its name |
| `kind` | One of the kinds above, such as `monster` |
| `type` | The server's item type, by ACE's name: `MeleeWeapon`, `Armor`, `Gem`, `ManaStone` and so on |
| `wcid` | Its weenie class ID: the number that says what it is on the server |
| `distance` | How far away it is, in meters |
| `use_radius` | How near the server wants the character to be to use it, in meters |
| `stack`, `max_stack` | How many there are in the stack, and how many fit in one |
| `value`, `burden` | What the whole stack is worth, and what it weighs |
| `uses`, `max_uses` | Of a healing kit, a lockpick or a key: how often it can still be used, and how often a new one can |
| `material`, `workmanship` | Such as `Iron`, and from 1 to 10 |
| `spell` | The number of the spell in it, such as a wand's |
| `item_slots`, `pack_slots` | Of a container: how many items and how many packs it holds |
| `open` | Of a door: whether it is open |
| `locked` | Of a chest: whether it is locked |
| `container` | The ID of what it is in |
| `wielder`, `slot` | Who has it on, by ID, and where |
| `monarch` | Of somebody in an allegiance: the ID of its monarch |
| `house_owner` | Of what belongs to a house: the ID of the house's owner |
| `hook` | Of a house's hook, which kind it is, and of a thing that can be put on one, which kind it takes: `wall`, `floor`, `ceiling`, `yard` or `roof` |
| `icon` | The number of its icon in the dat files |

It is what was known when the function returned, and doesn't change afterwards. Ask again, with `world.get(id)`, for how it is now.
