---
title: Loot
parent: Scripting
nav_order: 7
---

# Loot
{: .no_toc }

Opening corpses and chests, and deciding what is worth taking.

1. TOC
{:toc}

## Corpses and chests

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
- A locked chest is unlocked first, with [`unlock`](items.md#using-things). A [house's](housing.md) chests and hooks are opened like any other container.

## Choosing by rules

| Function | Does |
|---|---|
| `loot.rules(list)` | Sets the rules, in place of any before |
| `loot.load(file)` | Goes by a Virindi Tank loot profile instead: a `.utl` file in the [files folder](saved.md#files). Returns `true`, or `false` and why |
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

### What a rule can ask for

A condition has the name it has in an object's table, or in what `appraise` returns:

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

- **For `max_damage` and everything below it in the table, the item has to be examined,** which is a request to the server for each item, about 0.15 s each. `loot.check` does so only when the rules before haven't decided and the rest of the rule fits. So give such a rule a `type` too.
- The numbers are the ones that the retail client's examination window shows. Armor also has `protection` there, a table of its level against each kind of damage: `appraise(item).protection.Fire`.
- When the character's skill isn't enough to tell all about an item, no rule fits it that needs it examined.

## A Virindi Tank loot profile

Put your `.utl` file in the client's [files folder](saved.md#files), and load it by its name there.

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

## The character's own corpse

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
