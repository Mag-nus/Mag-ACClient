---
title: For Mag-Tools users
parent: Scripting
nav_order: 19
---

# For Mag-Tools users

What to write for each of [Mag-Tools' commands](https://github.com/Mag-nus/Mag-Plugins/wiki/Mag%E2%80%90Tools-Command-Line).

Scripts call functions and don't type `/mt` lines. A function can hand back what it found and say why something failed, and a typed command can't. The functions match names the way Mag-Tools does.

| Mag-Tools | Script |
|---|---|
| `/mt logoff`, `/mt quit` | `logout()` |
| `/mt select[p] item` | `world.select(world.find(name))` |
| `/mt drop[p] item` | `inventory.drop(inventory.find(name))` |
| `/mt loot[p] item` | `inventory.pick_up(object)` for an item on the ground, `container.open` and `container.take` for one in a corpse or a chest |
| `/mt equip[p] item`, `/mt dequip[p] item` | `inventory.equip(name)`, `inventory.dequip(name)`, with `*` in the name for a partial match |
| `/mt click yes`, `/mt click no` | `on("confirmation", ...)` |
| `/mt use[p] item [on target]`, `usei`, `usel`, `use closestnpc` ... | `use(object)`, `use(object, target)`; `world.nearest("npc")` picks the target |
| `/mt give[p] item to target` | `give(item, target)`, with `*` in a name for a partial match |
| `/mt cast[p] spell [on target]` | `cast(spell, target)`, with `*` in a name for a partial match |
| `/mt combatstate`, `/mt attack_melee` | `combat.mode(name)`, `combat.attack(world.nearest("monster"))`. With `chase = true` it goes after a creature out of reach |
| `/mt vendor ...` | `vendor.open`, `vendor.buy`, `vendor.sell` and `vendor.close` |
| `/mt fellow ...`, `/mt trade ...` | `fellowship.create`, `recruit`, `dismiss`, `quit` and `disband`, `trade.open`, `trade.add`, `trade.accept` and so on |
| `/mt face`, `/mt jump`, `/mt movement` | `movement.turn_to(degrees)`, `movement.jump(power)`, `movement.start(direction)` and `movement.stop` |
| `/mt autopack`, `/mt opt ...`, `/mt dumpspells` | Mag-Tools' own features and settings. A script can do what autopack does with `inventory.move` |
| `/mt send`, `/mt click x y`, `/mt get xy`, `/mt client minimize` | Keys, the mouse and the window: these clients have none |
