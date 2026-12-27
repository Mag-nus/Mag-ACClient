---
title: Vendors
parent: Scripting
nav_order: 8
---

# Vendors

Buying and selling.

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
