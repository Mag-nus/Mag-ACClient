---
title: Lua in one page
parent: Scripting
nav_order: 1
---

# Lua in one page

Lua is a small language. This is most of what a script needs.

[Programming in Lua](https://www.lua.org/pil/contents.html) is the book, and the [5.2 manual](https://www.lua.org/manual/5.2/) the reference; 5.2 is the version this engine runs.

```lua
-- A comment runs to the end of the line.
local name = "Bob"              -- local: known only in this file or block. Always write it.
local count = 3                 -- numbers have one type
local ready = true              -- true, false, and nil for "nothing"

print("Hello " .. name)         -- .. joins text

if count > 2 and ready then     -- and, or, not; ~= is "not equal"
    print("many")
elseif count == 0 then
    print("none")
else
    print("few")
end

for i = 1, 3 do print(i) end    -- counts 1, 2, 3

local list = { "a", "b", "c" }  -- a list. The first item is list[1], and #list is how many
for i, item in ipairs(list) do print(i, item) end

local thing = { name = "Sword", value = 50 }    -- a table with named fields
print(thing.name, thing.value, thing.missing)   -- a field that isn't there is nil

local function double(x)        -- a function
    return x * 2
end

while true do                   -- loops until break
    if double(count) > 4 then break end
    count = count + 1
end
```

- Only `false` and `nil` count as false. `0` and `""` are true.
- A function can return several values: `local ok, why = inventory.drop(item)`.
- To add to a list, `table.insert(list, thing)` stays quick however long the list gets. `list[#list + 1] = thing` gets slow after some ten thousand.
- `require("common")` runs `common.lua` from the script's folder once and returns what it returned. That is how scripts share code.

## What is built in

These of Lua's own libraries are there: `string`, `table`, `math`, `bit32` and `coroutine`, and the basic functions. Of `os` there are `time`, `date`, `clock` and `difftime`. There is no `io` or `debug`, and no `dofile` or `loadfile`: files are read with [`file`](saved.md#files), and other scripts with `require`.
