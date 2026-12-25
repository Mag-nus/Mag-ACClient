---
title: The script itself
parent: Scripting
nav_order: 2
---

# The script itself

Printing, waiting, listening and stopping.

| Function | Does |
|---|---|
| `print(...)` | Writes to the log, at information |
| `log.debug(text)`, `log.info`, `log.warn`, `log.error` | Writes to the log at that level |
| `sleep(seconds)` | Waits. Fractions are fine |
| `now()` | Seconds since the script started, with fractions |
| `every(seconds, function)` | Calls the function again and again, each time that long after its last call ended. Returns a function that stops it |
| `command_delay(seconds)` | Sets the least time between two things the script sends the server; without a number it returns it. It starts at 0.1 |
| `on(event, handler)` | Calls `handler` with each event of that kind, along with the handlers already there. Returns a function that takes this one away. `on(event, nil)` takes them all away |
| `wait_for(event, seconds)` | Waits for the next event of that kind and returns it, or `nil` when the time is up. Without `seconds` it waits as long as it takes |
| `logout()` | Takes the character out of the world and ends the script. In the CLI the session ends; in the TUI it goes back to the characters |
| `require(name)` | Loads `name.lua` from beside the script; `lib.common` is `lib/common.lua` |
