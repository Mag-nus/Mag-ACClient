---
title: Crafting and tinkering
parent: Scripting
nav_order: 9
---

# Crafting and tinkering

Making and improving things, with a say in how much risk is taken.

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
- A bag's name doesn't have its material in it, though the game shows it: go by `material`, as in the example.
