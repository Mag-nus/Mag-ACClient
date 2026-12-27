---
title: Ready-made scripts
parent: Scripting
nav_order: 18
---

# Ready-made scripts
{: .no_toc }

These come with the client, in its [`scripts`](https://github.com/Mag-nus/Mag-ACClient/tree/main/scripts) folder. Each file starts with what it does and how to run it, and has its settings at the top.

1. TOC
{:toc}

## Hunting

[`hunting/hunt.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/hunting/hunt.lua) is a sample to start a hunting script from. It needs [the dat files](../getting-started.md#the-dat-files).

- It fights the monsters that come near, with a melee weapon, with a missile weapon, or as a mage with spells. It stays where it stands, unless `CHASE` is true, and goes into peace mode between fights.
- It takes what its rules for loot say from what it kills, and salvages what it took for that.
- It uses a healing kit or a spell when its health is low, and casts its spells again before they run out.
- With a `VENDOR` in its settings it goes to sell and to restock, and comes back, on foot, through portals or by recalls.
- With `LOG_OUT_ON_DEATH = false` and a `WAY_FROM_LIFESTONE` it goes back to the hunt after a death, and gets its things from its corpse.

{: .warning }
What is salvaged or sold is gone. Try your rules for loot with `keep` first.

## Macros

Four of [Mag-Tools' macros](https://github.com/Mag-nus/Mag-Plugins/tree/master/Mag-Tools/Macros), each a script that does what the macro does.

| Script | Does | Differs from Mag-Tools |
|---|---|---|
| [`AutoPercentConfirmation.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/macros/AutoPercentConfirmation.lua) | Says yes to a craft the server gives a 100 percent chance. Leaves every other question alone | |
| [`AutoRecharge.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/macros/AutoRecharge.lua) | When the server says an item is low on mana, uses an infinite mana stone if the character carries one, or else a Mana Stone that has mana in it, or else a Mana Charge | Infinite stones first. It gives up after 60 s. It uses the first charge, not the smallest |
| [`AutoTradeAccept.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/macros/AutoTradeAccept.lua) | Accepts a trade once a player on the file's list has accepted it, at most once every 2 s | The list holds names with `*`, not regular expressions |
| [`LogOutOnDeath.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/macros/LogOutOnDeath.lua) | Logs the character out when it dies | |

A character runs one script. To run several macros, write one that loads them, in the `scripts` folder:

```lua
require("macros.AutoRecharge")
require("macros.LogOutOnDeath")
```

## Trying things out

| Script | Does |
|---|---|
| [`testing/look-around.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/testing/look-around.lua) | Logs what the character sees, and logs out |
| [`testing/list-characters.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/testing/list-characters.lua) | Goes through an account's characters and writes what each carries to a file |
| [`testing/team.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/testing/team.lua) | Shows several characters working together: each takes a spot that no other has, and talks to the others |
| [`testing/stay-in-world.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/testing/stay-in-world.lua) | Keeps a character in the world |
| [`loadtest.lua`](https://github.com/Mag-nus/Mag-ACClient/blob/main/scripts/loadtest.lua) | Sets a character up, sends it to a hunting ground and has it fight. The account needs the right to use server commands |
