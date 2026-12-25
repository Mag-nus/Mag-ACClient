---
title: The house
parent: Scripting
nav_order: 14
---

# The house

The character's house: its chests and hooks, its rent and its guests.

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
