---
title: Other players
parent: Scripting
nav_order: 13
---

# Other players
{: .no_toc }

Talking, friends, squelching, trading, fellowships and allegiances.

1. TOC
{:toc}

## Chat

| Function | Does |
|---|---|
| `chat.say(text)` | Says it aloud |
| `chat.tell(who, text)` | Tells one player, by name or as an [object](world.md#what-an-object-holds) |
| `chat.emote(text)` | An emote |
| `chat.send(line)` | Does what typing the line in the retail client would: `/tell Bob, hi`, `/f hello`, `@acehelp`. Returns `true`, or `false` and what the retail client would say |

## Friends

| Function | Does |
|---|---|
| `friend.list()` | The character's friends list: each one's `name`, `id` and `online` |
| `friend.add(name)` | Puts a player on it, online or not |
| `friend.remove(name)` | Takes one off it |
| `friend.clear()` | Takes everybody off it |

```lua
-- Greets friends as they log in.
on("friend", function(change)
    if change.kind == "online" then chat.tell(change.name, "Hello!") end
end)
```

- They return `true`, or `false` and why: `"That character does not exist"`, `"That character is not on your friends list"`, or `"timed out"`.
- The server keeps the list with the character, so it is the one the retail client shows. It holds 50.

## Squelching

| Function | Does |
|---|---|
| `squelch.add(name, options)` | Hears no more from a player |
| `squelch.remove(name, options)` | Hears them again |
| `squelch.list()` | Who is squelched: `name`, `id`, `account` (whether it is their whole account), and `types`, a list of what isn't heard from them |
| `squelch.hide(type)`, `squelch.show(type)` | Hides one type of line, whoever it is from, and shows it again |
| `squelch.hidden()` | The types that are hidden, as a list |

```lua
squelch.add("Bob the Spammer")                      -- everything
squelch.add("Bob the Spammer", { type = "Tell" })   -- only tells
squelch.add("Bob the Spammer", { account = true })  -- all of the player's characters
squelch.hide("Craft")                               -- nobody's crafting
```

- **A squelched line makes no `chat` event,** and the terminal client doesn't show it.
- The types are `Speech`, `Tell`, `Combat`, `Magic`, `Emote`, `Appraisal`, `Spellcasting`, `Allegiance`, `Fellowship`, `CombatEnemy`, `CombatSelf`, `Recall`, `Craft` and `Salvaging`. `Spellcasting` can only be hidden for everybody.
- They return `true`, or `false` and why, such as `"You can't squelch yourself!"`.
- `add` and `remove` take `options` last, with `type`, `account` and `timeout`. An account is squelched as a whole, so `type` doesn't go with `account`.
- The server keeps the list with the character, so what was squelched with the retail client is squelched here too.

## Trading

| Function | Does |
|---|---|
| `trade.open(player)` | Opens a trade with another player nearby, and waits until it is open. The other player isn't asked |
| `trade.add(item)` | Offers something the character carries: `trade.add("Trade Note*")` |
| `trade.accept()` | Accepts what both sides offer. It doesn't wait for the other player |
| `trade.decline()` | Takes the acceptance back |
| `trade.reset()` | Clears what both sides offer. The trade stays open |
| `trade.close()` | Closes the trade |
| `trade.current()` | The open trade, or `nil`: `player`, `player_id`, `own_items` and `partner_items` (lists of items), `accepted`, `partner_accepted` |

```lua
if trade.open("Bob the Mule") and trade.add("Trade Note*") and trade.accept() then
    -- Bob has a minute between one thing and the next.
    local event
    repeat event = wait_for("trade", 60) until not event or event.kind == "completed"
    print(event and "traded" or "Bob didn't accept")
    trade.close()
end
```

- Each returns `true`, or `false` and why: the server's reason (`"TradeIgnoringRequests"`, `"You cannot trade that!"`), what the retail client says when it won't ask the server (`"You need to be in peace mode to trade."`), or `"timed out"`. All but `accept` take `options` last, with `timeout`: 30 s for `open` and 10 s for the others if not given.
- **The trade goes through when both players have accepted.** The `trade` event says so, and what the other player does.
- **Any change to what is offered takes back both acceptances.** So look at `partner_items` right before `accept`, and again after a change.
- By name, `open` takes the nearest such player, and `add` the first match that isn't offered yet, worn things too. So calling `add` again with the same name offers the next.
- A stack is offered whole. For a pack with things in it, those are offered and not the pack.
- An empty trade can't be accepted, as in the retail client.
- `use(player)` opens a trade too, as a double-click on a player does.
- **To somebody out of reach the server walks the character over,** in a straight line.
- **The trade closes** when the two are more than 5 m apart, and when either goes into a combat mode.
- What is offered can't be used or given away meanwhile. There is no taking back one item: `reset` clears all of them.

## Fellowships

| Function | Does |
|---|---|
| `fellowship.create(name)` | Begins a fellowship that the character leads. Experience is shared when the character's option `FellowshipShareXP` is on |
| `fellowship.recruit(player)` | Invites a player nearby, and waits until they join or say no |
| `fellowship.dismiss(member)` | Puts a member out. Leader only, as are the next three |
| `fellowship.set_leader(member)` | Makes another member the leader |
| `fellowship.set_open(true)` | Lets every member recruit. `false` leaves that to the leader |
| `fellowship.disband()` | Ends the fellowship |
| `fellowship.quit()` | Leaves it. A leader first makes another member the leader |
| `fellowship.watch(true)` | Asks the server to keep telling the members' health, stamina and mana. `false` stops it |
| `fellowship.current()` | The fellowship, or `nil`: `name`, `leader`, `leader_id`, `open`, `locked`, `shares_xp`, `size` |
| `fellowship.members()` | The members, the character among them: `id`, `name`, `level`, `health`, `max_health`, `stamina`, `max_stamina`, `mana`, `max_mana`, `leader`, and `distance` when they are near enough to be seen |

```lua
-- Uses a healing kit on whoever in the fellowship is near and badly hurt.
fellowship.watch(true)
every(1, function()
    for _, member in ipairs(fellowship.members()) do
        local is_near = member.distance and member.distance < 3
        if is_near and member.health < member.max_health / 2 then use("*Healing Kit", member.id) end
    end
end)
```

- The ones that ask the server return `true`, or `false` and why: the server's line (`"Bob is busy."`, `"Bob has declined your offer of fellowship."`), its error, why nothing was sent, or `"timed out"`. They take `options` last, with `timeout`: 45 s for `recruit`, because the other player has 30 s to answer, and 10 s for the others.
- **An invitation to somebody else's fellowship** is a `confirmation` event of the kind `Fellowship`. Whether the character is asked at all is up to its options: `character.option("IgnoreFellowshipRequests", false)`, and with `AutoAcceptFellowRequest` on it joins without being asked.
- **Without `watch`, the members' health is as it was** when the server last told the whole fellowship. The retail client asks for it while its fellowship window is open. It holds until the character leaves the world.
- By name, `recruit` takes the nearest such player, and `dismiss` and `set_leader` a member wherever they are.
- The name gets the form of a character's name, as in the retail client: no digits, and a capital first. A fellowship has nine members at most.

## Allegiances

| Function | Does |
|---|---|
| `allegiance.swear(player)` | Offers a player nearby the character's allegiance, and waits until they take it or say no. The server walks the character over to them |
| `allegiance.break_patron()` | Breaks with the character's patron. Its own vassals stay with it |
| `allegiance.break_vassal(vassal)` | Sends one of the character's own vassals away |
| `allegiance.refresh()` | Asks the server for the allegiance as it is now, as opening the retail client's panel does |
| `allegiance.current()` | The allegiance, or `nil`: `name`, `size` (all its members), `monarch`, `monarch_id`, and of the character `patron` and `patron_id` (`nil` for a monarch), `rank`, `vassals` (how many it has) and `followers` (those and all below them) |
| `allegiance.members()` | Those the server tells of, which are the monarch, the patron, the character and its own vassals: `id`, `name`, `level`, `rank`, `online`, `monarch`, `patron` and `vassal` (each true or false), `loyalty`, `leadership`, `passed_up` (the experience its patron has had from it), and `distance` when they are near enough to be seen |

```lua
-- Takes on whoever asks, and says who is on.
on("confirmation", function(question)
    if question.kind == "SwearAllegiance" then return true end
end)

allegiance.refresh()
for _, member in ipairs(allegiance.members()) do
    if member.vassal and member.online then print(member.name .. " is on, level " .. tostring(member.level)) end
end
```

- **They act at once.** The retail client asks its player "are you sure?" before it swears or breaks, and a script isn't asked.
- The ones that ask the server return `true`, or `false` and why: the server's line (`"Bob is busy."`, `"Bob has declined your offer of allegiance."`), its error, why nothing was sent, or `"timed out"`. They take `options` last, with `timeout`: 60 s for `swear`, because of the way there and the 30 s that the other player has to answer, and 10 s for the others.
- **Somebody who wants to swear to the character** is a `confirmation` event of the kind `SwearAllegiance`. Whether the character is asked at all is up to its option: `character.option("IgnoreAllegianceRequests", false)`.
- **By name,** `swear` takes the nearest such player. `break_vassal` takes a vassal wherever they are, in the world or not, and does nothing when the name fits more than one.
- **How fresh it is:** on ACE, `online`, `level` and `passed_up` are as they were at the last change of who is in the allegiance, or at the last `refresh`. A retail server kept them up to date.
- **Members who come and go** are `allegiance` events. The server tells of a login or a logout only with the character's option on: `character.option("DisplayAllegianceLogonNotifications", true)`. Who has joined or left is known of the character's own patron and vassals, and the monarch.

### Running an allegiance

What the retail client does with `@allegiance`. Which of them a member may use goes by their office: the monarch may use all of them.

| Function | Does |
|---|---|
| `allegiance.set_name(name)` | Names the allegiance |
| `allegiance.motd()` | The message of the day, and who set it. The text is empty when there is none |
| `allegiance.set_motd(text)` | Sets it |
| `allegiance.officers()` | The officers, each with `name` and `title`, the monarch among them |
| `allegiance.set_officer(name, level)` | Makes a member an officer of level 1, 2 or 3: a Speaker, a Seneschal or a Castellan |
| `allegiance.remove_officer(name)` | Takes the office away |
| `allegiance.officer_titles()` | What the three levels are called, as a list |
| `allegiance.set_officer_title(level, title)` | Calls a level something else |
| `allegiance.lock()`, `allegiance.unlock()` | Lets nobody join but those approved, and lets everybody again |
| `allegiance.locked()` | Whether it is locked |
| `allegiance.approve(name)`, `allegiance.approved()` | Lets a player join a locked allegiance, and the list of those. The player can't be in an allegiance yet |
| `allegiance.boot(name, options)` | Puts a member out. With `{ account = true }` all of the player's characters |
| `allegiance.ban(name)`, `allegiance.unban(name)`, `allegiance.bans()` | Puts a player out for good, lets them back, and the list of those |
| `allegiance.chat_kick(name, reason)` | Puts a member out of the allegiance's chat room |
| `allegiance.chat_gag(name)`, `allegiance.chat_ungag(name)` | Lets a member no longer talk there, and lets them again |
| `allegiance.clear(what)` | Clears `"name"`, `"motd"`, `"officers"`, `"officer_titles"` or `"approved"` |

```lua
-- The monarch's script: a message for the day, and an officer.
print(allegiance.set_motd("Olthoi hunt at eight"))
print(allegiance.set_officer("Bob the Brave", 2))

for _, officer in ipairs(allegiance.officers() or {}) do print(officer.name, officer.title) end
```

- The ones that change something return `true`, or `false` and why: the server's line (`"Bob not found"`, `"The allegiance is already locked."`) or its error (`"YouDoNotHaveAuthorityInAllegiance"`). The ones that ask return `nil` and why.
- **They go by the wording of an ACE server's answers.** On a server that says it in other words they do what they should and then return `"timed out"`.
