---
title: Items
parent: Scripting
nav_order: 6
---

# Items
{: .no_toc }

What the character carries and wears, using it, and giving it away.

1. TOC
{:toc}

## What the character carries

| Function | Does |
|---|---|
| `inventory.items()` | What is in the pack and the side packs, by name |
| `inventory.equipped()` | What is worn and wielded |
| `inventory.find(name, options)` | One thing carried or worn, by name; with `{ partial = true }` a part of it will do |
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

- **One item at a time:** until the server has answered, another request returns `false, "You can only move or use one item at a time"`. See [When two things compete](index.md#when-two-things-compete).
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

## Using things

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

## Giving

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
