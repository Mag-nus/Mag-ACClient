---
title: Other players
parent: Scripting
nav_order: 13
---

# Other players
{: .no_toc }

Talking, trading, fellowships and allegiances.

1. TOC
{:toc}

## Chat

| Function | Does |
|---|---|
| `chat.say(text)` | Says it aloud |
| `chat.tell(who, text)` | Tells one player, by name or as an [object](world.md#what-an-object-holds) |
| `chat.emote(text)` | An emote |
| `chat.send(line)` | Does what typing the line in the retail client would: `/tell Bob, hi`, `/f hello`, `@acehelp`. Returns `true`, or `false` and what the retail client would say |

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
| `allegiance.current()` | The allegiance, or `nil`: `name`, `size` (all its members), `locked`, `monarch`, `monarch_id`, and of the character `patron` and `patron_id` (`nil` for a monarch), `rank`, `vassals` (how many it has) and `followers` (those and all below them) |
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
