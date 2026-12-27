---
title: Saved values and files
parent: Scripting
nav_order: 16
---

# Saved values and files

What a script keeps for its next run: values for one character, and files for anything else.

## Saved values

| Function | Does |
|---|---|
| `saved.get(name, default)` | What was saved under that name, or `default` when there is nothing |
| `saved.set(name, value)` | Saves a value, for this run and all later ones. `saved.set(name, nil)` forgets it |
| `saved.all()` | Everything that is saved, as a table of values by name |

```lua
-- Counts kills over all runs.
on("kill", function()
    saved.set("kills", saved.get("kills", 0) + 1)
end)
```

- **Each character has its own values,** and all scripts that it runs see the same ones. A script that started at the character list has the account's instead, whichever character is in the world.
- **A value** is text, a number, `true`, `false`, or a table: a list such as `{ "Drudge", "Mite" }`, or values by name such as `{ north = 42.1, east = 33.6 }`, with more tables in it if you like. A function can't be saved, nor a table with IDs for its keys: use `tostring(id)` as the name.
- **A table is saved as it is at that moment.** After changing one, save it again.
- **They are in a file,** `saved/<server>/<character> <ID>.json` in the client's own folder, written each time a value changes. You can read it, and change it while the character's script isn't running.
- `saved.kills = 5` saves nothing, so it stops the script and says what to write. So does the same with `team`.
- `saved.set` returns `true`, or `false` and why when the file can't be written, which the log says too. A file that can't be read stops the script, so that nothing is written over it.

## Files

| Function | Does |
|---|---|
| `file.read(name)` | The whole file as a text, or `nil` and why |
| `file.lines(name)` | The same as a list of lines |
| `file.write(name, text)` | Writes the file anew. Returns `true`, or `false` and why |
| `file.append(name, text)` | Adds to its end. The file is made when there is none |
| `file.delete(name)` | Deletes it. Returns `true`, or `false` and why |
| `file.exists(name)` | `true` or `false` |
| `file.list(folder)` | The names of the files in a folder, or without one of those that are in none |

```lua
file.append("kills.csv", os.date("%Y-%m-%d %H:%M:%S") .. "," .. character.name() .. "\n")

for _, name in ipairs(file.lines("lists/mules.txt") or {}) do print(name) end
```

- **All files are in `files/`,** in the client's own folder. `lists/mules.txt` is in a folder there, which `file.write` makes if it has to. To use files that are somewhere else, such as Virindi Tank's profiles, make `files/` or a folder in it a link to that place.
- **A script can't name a file anywhere else.** A name that leads out of the folder stops the script. So a script you got from somebody else can't read your accounts file.
- `\n` ends a line. Files are UTF-8.
- All scripts of the program have the same files, and only one of them uses them at a time. For values that belong to one character, `saved` is less work.
