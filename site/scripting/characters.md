---
title: Several characters
parent: Scripting
nav_order: 17
---

# Several characters

One script that goes through the characters of an account, or many scripts that work together.

## One after another

| Function | Does |
|---|---|
| `account.characters()` | The account's characters, in the order the retail client lists them: `id`, `name`, `place` (from 0), and `deleted_in`, in seconds, for one that is waiting to be deleted |
| `account.log_in(character, options)` | Logs a character in, by name or by its table, and returns when it is in the world. One that is in it is logged out first. Returns `true`, or `false` and why |
| `account.log_out()` | Takes the character back to the list. The script goes on |
| `account.character()` | The character that is in the world, or `nil` |
| `account.name()` | The account's name |

```lua
-- Has every character of the account say hello.
for _, who in ipairs(account.characters()) do
    if account.log_in(who) then
        chat.say("Hello from " .. who.name)
        sleep(2)
        account.log_out()
    end
end
```

- **For this a script has to start at the character list:** see [Running a script](index.md#running-a-script). In a script that started for a character, `account.log_in` and `account.log_out` return `false` and say so.
- **`account.log_in` tries again** every 5 s while the server is busy or still has the character from before. `{ timeout = 120 }` is how long, and 120 s if not given.
- **While no character is in the world,** the functions about the character and the world return `nil` and `"no character is in the world"`. The script goes on.
- **When the character leaves,** a function that was waiting for something in the world returns that too. Handlers, timers and what `team` has stay.
- **When the script ends** with no character in the world, or with `logout()`, the CLI's session is over. If one is still in the world, it stays there. In the TUI you are back at the list, or go on with the character.
- **After a lost connection** the script starts from the top. Keep how far it got with `saved.set`.
- In the TUI you can pick a character by hand while such a script runs. It hears of that with `login`.
- The characters can't be created or deleted by a script.

## Together

| Function | Does |
|---|---|
| `team.members()` | The characters whose scripts run in the same CLI, on the same server: `name`, `id`, `script` (its file's name), `level`, `health`, `max_health` and the same for `stamina` and `mana`, `position`, and `me`, which is `true` for the character itself |
| `team.say(message)` | Sends a message to every other script. Returns how many there are |
| `team.tell(name, message)` | Sends one to the script of one character. Returns `true`, or `false` and why |
| `team.claim(what)` | Claims something: a name you make up, such as `"north spot"`, or an object. Returns `true` if it is this script's now, or `false` and the name of the character that has it |
| `team.release(what)` | Gives it up. Returns whether the script had it |
| `team.set(name, value)` | Sets a value that every script sees. `nil` takes it away |
| `team.get(name, default)` | Reads one, or `default` when there is none |
| `team.add(name, number)` | Adds to one, 1 if no number is given, and returns the sum |

```lua
-- Calls the others to what this character fights, and helps when they call.
on("team", function(note)
    if note.message.target then combat.attack(note.message.target) end
end)

local monster = world.nearest("monster")
if monster and team.claim(monster) then
    team.say({ target = monster.id })
    combat.attack(monster)
end
```

- **Messages arrive as `team` events,** with `on("team", ...)` or `wait_for("team")`. A message can be anything that can be saved. One that comes before the script listens waits for it, up to the last 100.
- **A claim is for what only one should do:** when two ask at the same moment, one gets it. It is free again when its script ends.
- **Use `team.add` for a sum,** not `team.get` and then `team.set`: another script could change the value in between.
- **It is all in memory:** the values last as long as the program, whichever script set them. The server hears nothing of any of it.
- **A team is the scripts of one program.** Those of a second CLI, or of the TUI, aren't in it. In the TUI the character is alone in its team.
