---
title: Books, contracts and quests
parent: Scripting
nav_order: 15
---

# Books, contracts and quests

What there is to read, and what there is to do.

| Function | Returns |
|---|---|
| `book.read(object, options)` | A book, a note or a sign: `name`, `pages`, a list of `{ text, author }`, `max_pages`, and when somebody inscribed it `inscription` and `scribe`. `nil` and why when there is nothing to read |
| `contract.list()` | The contracts the character has, as the retail client's quest panel shows them |
| `contract.abandon(contract, options)` | Gives one up, by its table, its `id` or its name: `true`, or `false` and why |
| `quest.list(options)` | The quests the character has done, and when each can be done again. `nil` and why when the server doesn't tell |

```lua
for _, page in ipairs(book.read("Letter From Home").pages) do print(page.text) end

for _, one in ipairs(contract.list()) do
    print(one.name, one.status, one.progress)
end

for _, one in ipairs(quest.list() or {}) do
    if one.ready then print(one.name .. " can be done again") end
end
```

- **A contract** has `id`, `status` (`"available"`, `"in_progress"` or `"done"`), `count` and `progress` for one that is counted (`7` and `"7/20 Tuskers"`), `repeats_in` in seconds for one that is done for now, and `ends_in` for one with a time limit. With the dat files it also has `name`, `description`, who gives it (`start`) and takes it (`finish`), and where: `start_position`, `finish_position` and `area_position`, which `movement.go_to` takes.
- **A quest** has `name` (the server's own, such as `"stipendtimer_monthly"`), `message`, `solves`, `max_solves` when there is a limit, `solved_ago` in seconds, `ready`, and `ready_in` in seconds, which one that can't be done again hasn't got.
- `quest.list` is for ACE servers, and only for those that let players use `/myquests` (`quest_info_enabled`). Retail had nothing like it. It goes by the computer's clock, so a clock that is off shifts `ready`.
- `options` may have `timeout`: 60 s for a book, and 10 s for the others.
