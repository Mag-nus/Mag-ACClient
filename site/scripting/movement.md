---
title: Moving and traveling
parent: Scripting
nav_order: 12
---

# Moving and traveling
{: .no_toc }

From turning on the spot to crossing the world. Most of it takes the [dat files](../getting-started.md#the-dat-files).

1. TOC
{:toc}

```lua
movement.go_to(world.nearest("npc"))            -- to somebody in sight, around walls and through doors
movement.go_to("42.1N, 33.6E")                  -- to a place on the map
travel.to("Shoushi")                            -- anywhere, on foot, by portals and recalls
```

## Moving

| Function | Does |
|---|---|
| `movement.available()` | Whether the character can be moved. It takes the [dat files](../getting-started.md#the-dat-files) |
| `movement.start(direction)` | Sets the character off, until `movement.stop`: `"forward"`, `"backward"`, `"turn_left"`, `"turn_right"`, `"step_left"` or `"step_right"` |
| `movement.stop(direction)` | Ends that movement, or with no direction all of them |
| `movement.run(true)` | Has the character run; `false` has it walk. A new character runs |
| `movement.turn_to(degrees)` | Turns the character to a heading, in degrees from north. It returns at once: `while movement.moving() do sleep(0.05) end` waits for the turn to end |
| `movement.jump(power)` | Jumps, with a power from 0 to 1; 1 if not given. It leaves the ground after up to a second, as with the key held that long |
| `movement.face(object)` | Turns the character to an object. It returns at once, as `turn_to` does |
| `movement.go_to(object, options)` | Goes to an object, or to a place, and waits until the character is there. Returns `true`, or `false` and why |
| `movement.follow(object, options)` | Sets the character off after an object, until `movement.stop`. It returns at once |
| `movement.following()` | Whether the character still follows something |
| `movement.moving()` | Whether it walks, runs, turns or steps aside. Sitting down isn't moving |
| `movement.on_ground()` | `false` in the air |

- Those that move the character return `true`, or `false` and why.
- A forward run and a turn or step to the side go together. `"forward"` and `"backward"` don't.
- **A movement goes on after its script has ended,** a follow as much as a `movement.start`.
- **A character that ran straight into something** stays where it is until it steps aside or turns, even when that thing is gone. The retail client's physics does the same.

## Going to something, and following it

- **`go_to` and `follow` take the character to the object** with the keys a player would hold: forward, and left or right to keep the object ahead. While nothing is in between, it goes straight. Otherwise it stands, looks for a way around, and goes by the places of that way.
  - The object is a table that a function returned, or an ID: something with a place of its own in the world, not something carried.
  - `options` may have `within`: how near to come, in meters, measured as an object's `distance` is. 2 for `go_to` and 3 for `follow` if not given. Two that touch are as near as they get, whatever it says.
  - That near, the character is there only when nothing but creatures is between the two. With a wall or a floor between, it goes on until it has the object in a free line.
  - The character lets go of the key at that distance and comes to a stand within a meter of there.
  - `go_to` may also have `timeout`: the seconds the way may take, 60 if not given.
  - `options` may have `path`: how a way around is looked for.
    - `"walk"`, if not given: every step of a way is tried as the character's body would take it, through the physics that moves it.
    - `"sweep"`: every step is tried by sweeping the body in a straight line over the ground. It is quicker and is not how the body moves, so the walk then checks the way found, and looks for one itself when it can't follow it or the sweep found none. Indoors the sweep gets up no ramp, so there the walk does the looking.
    - `"straight"`: no way is looked for. The character goes straight at the object, and what is in the way holds it up.
  - Whether it runs or walks is `movement.run`'s to say.
- **`follow` goes after the object whenever it is a meter further off than `within`,** and stands while it is near. Once it has been there, near is enough: what comes between the two then doesn't make it go. It ends when the character is told anything else to do with `movement.start`, `stop`, `turn_to`, `face` or `go_to`, when the object goes away, or when the server moves the character. `movement.following()` says whether it still does. Jumping and `movement.run` don't end it.

## Going to a place

- **A place for `go_to`** is one of these:
  - what `character.position()` returned, to come back to it later: `local camp = character.position()`, and then `movement.go_to(camp)`;
  - the map's coordinates, as players write them or as numbers: `movement.go_to("42.1N, 33.6E")`, `movement.go_to({ north = 42.13, east = 33.62 })`. 0.1 is 24 m. They don't say how high the place is, so near on the map is there.
- **To a place that is far off outdoors** the character goes in legs of 40 m, and looks for a way around things as it comes to them. It doesn't look at the map ahead, so it gets around a house or a pond, and not around a lake, a range of hills or a town's wall that is wider than a search covers. Then `go_to` returns `false, "something is in the way"`. Give it places to go by.
  - `timeout` is 600 s for a place if not given: over 2 km for a character that runs slowly.
  - In a trial of 144 trips of 1.9 km straight across country, 87 arrived. The others came to the sea, a range of hills or something else too wide. So for a trip that a script makes again and again, give it places to go by along a road, and try it once by hand.
  - It doesn't fight, rest or heal on the way. A timer (`every`) still runs meanwhile.

## When it finds no way

- **`go_to` returns `false` and why** when it doesn't get there:
  - `"the object isn't in the world around the character"`: the client doesn't know it, somebody holds it, or it went away.
  - `"the place can't be walked to from here"`: it isn't on the map, or one of the two is in a dungeon and the other isn't in the same one.
  - `"something is in the way"`: no way around was found, or the character was still held up after 5 searches. With `path = "straight"`: it came no nearer for 3 s, which an object that runs faster does too.
  - `"timed out"`.
  - `"the server moved the character"`: it moved the character itself, as it does to use something out of reach, or it teleported it.
  - `"stopped"`: a handler told the character to do something else.
- **A way goes around what the client has loaded:** the land, the buildings and the objects, where they stand when it looks.
  - A closed door that a player may use counts as open for a way. The character stands before it, uses it as `use` does, and goes on when it has opened. A door that is locked, or hasn't opened after 5 s, counts as a wall for a minute. With `path = "straight"` no door is opened.
  - With `unlock = true` the character unlocks a locked door in its way, as `unlock` does, and goes through: `movement.go_to(place, { unlock = true })`. Each door is tried once. It isn't done unless you ask, because it can use up a key.
  - While a door opens, the server may turn the character to it or take it there. That doesn't end the way.
  - A door is used once. When the client can't use it then, because the character attacks or an item is being moved, it counts as one that didn't open.
  - A door that the character is sent to is walked up to and left as it is.
  - No way goes over a jump, or through a portal: that is `travel.portal`'s, and `travel.to`'s across the world. A portal that isn't the goal is kept clear of, because the server takes whoever touches one.
  - The ground is gone over in squares of a meter, as far as some 65 m to every side on open ground. When that finds no way it is done once more with the squares half a meter further on, because whether a walk from square to square goes through a doorway depends on where they lie. A search that finds nothing takes 6 s.
  - A character that is held up for 1.5 s on its way stands and looks again.
  - When `follow` finds no way, the character stands and looks again after 5 s, then 10 s, and so on up to a minute, for as long as the object stays where it is.
  - It works indoors too, up and down ramps and from floor to floor. It has been tried in few dungeons.

## Traveling

| Function | Does |
|---|---|
| `travel.to(place, options)` | Takes the character anywhere in the world, on foot, through portals and by recalls, and waits until it is there |
| `travel.route(place, options)` | The way `travel.to` would take from here, without going: a list of steps, and `seconds`. `nil` and why when there is none |
| `travel.places()` | The names of the towns and other places it knows |
| `travel.portal(object, options)` | Goes to a portal and through it, and waits until the character has arrived. By name, it is the nearest such portal |
| `travel.recall(place, options)` | Recalls the character, and waits until it has arrived: `"lifestone"`, `"marketplace"`, `"house"`, `"mansion"`, `"hometown"` (the allegiance's), `"pk_arena"`, `"pkl_arena"`, or the name of a recall spell or item |
| `travel.recalls()` | The recalls the character has: a list, each with `name`, `kind`, `position`, `id` and `used_up` |

```lua
-- To a town, to a dungeon by its portal's name, and to a point on the map.
print(travel.to("Shoushi"))
print(travel.to("Facility Hub"))
print(travel.to("42.1N, 33.6E", { recalls = false }))

-- How would it go?
for _, step in ipairs(travel.route("Bandit Castle")) do
    print(step.kind, step.name, step.meters, step.position.coordinates)
end
```

- **`place`** is a town's name, the name of a portal, which stands for where it leads (`"Facility Hub"` is where the `Portal to Facility Hub` goes), the map's coordinates, or a position. Case and spaces don't matter in a name, and `*` stands for anything.
- `to` returns `true`, or `false` and why: `"no place called 'Atlantis'"`, `"No way there is known"`, `"The only way there that is known has a portal that asks for a quest or another level"`, `"The character died on the way"`, or what the last portal or walk came to when no other way is left.
- `options` may have:
  - `within`: how near is near enough, in meters. 5 if not given.
  - `timeout`: an hour for `to` if not given.
  - `recalls = false`: only on foot and through portals. Otherwise it recalls the character when that is quicker: to the marketplace, its house or its lifestone, by a recall spell it knows, or by an item it carries, such as a recall orb.
  - `gems = true`: also by items that are used up, such as a portal gem.
  - `quest_portals = true`: tries portals that ask for a quest too. The client doesn't know which quests the character has done.
- **A step** has `kind` (`"walk"`, `"portal"` or `"recall"`), `name`, `position`, where the character is after it, `seconds`, about how long it takes, and `meters` for a walk.
- **It takes the quickest way, not the safest.** It doesn't fight or heal, and walks past whatever lives there. `travel.route` first, or `on("hurt", ...)`, is the script's part.
- **Where the character's lifestone is** the client only knows once it has used it, recalled to it or died. When no other way is known, `to` recalls there and looks again.
- **When something goes wrong it looks for another way:** a portal that refuses the character, isn't there or leads elsewhere is left out for the rest of the journey, as is one that can't be walked to.
- **The portals are those of ACE's world database.** A server with a world of its own may have others. Portals that only stand at times, or that a player summons, aren't known.
- It takes the dat files.

```lua
-- One portal at a time: to the Town Network, on to Cragstone, and back to the lifestone.
local ok, why = travel.portal("Portal to Town Network")
if ok then ok, why = travel.portal("Portal to Cragstone") end
if not ok then print("didn't get there: " .. why) end
travel.recall("lifestone")
```

### Recall spells and items

```lua
for _, recall in ipairs(travel.recalls()) do
    print(recall.kind, recall.name, recall.position and recall.position.coordinates)
end

travel.recall("Glenden Wood Recall")
travel.recall("Primary Portal Recall")
travel.recall("*Recall Orb")
```

- `kind` is `"command"`, `"spell"` or `"item"`. `position` is where it leads, or `nil` when the client doesn't know. `id` is the item's, and `used_up` says whether using it takes it away.
- **For a spell the character needs a wand,** in hand or in its pack, and the skill, mana and components. A weapon is put away for it and taken back afterwards. A spell that fizzles returns `false, "YourSpellFizzled"`; `travel.to` tries again.
- **What the character is tied to** the client only knows once it has cast the tie or used its recall since it logged in. Until then `travel.to` leaves out `Primary Portal Recall`, `Secondary Portal Recall` and `Lifestone Recall`. `travel.recall` takes them at any time.
- A spell or an item takes 7 to 14 s, less than the 22 s of `"lifestone"` or `"marketplace"`.
- When a call times out during the spell, the wand may stay in hand.

### One at a time

- `portal` and `recall` return `true` once the character stands on the other side and can move, or `false` and why. `options` may have `timeout`: 90 s for a portal, which the way to it takes from as well, and 45 s for a recall.
- **A recall by command takes some 22 s:** 15 for the gesture and 7 in portal space. The character stops first, and peace mode comes with it.
  - Walking doesn't move the character during the gesture, as in the retail client, but a jump breaks it off. When the character is then more than a few meters away, the recall fails with `"YouHaveMovedTooFar"`.
  - Other reasons are `"YoureTooBusy"`, `"YouMustOwnHouseToUseCommand"`, `"YouAreNotInAllegiance"`, `"YouHaveBeenInPKBattleTooRecently"`, and on ACE `"ExitTrainingAcademyToUseCommand"` for a character that hasn't left the academy.
  - A call that timed out doesn't stop the recall: the server may still teleport the character.
- **To a portal that isn't right beside it** the character goes as `movement.go_to` does, with the dat files. Without them the server walks it there in a straight line.
  - `"YouHaveBeenTeleportedTooRecently"`: ACE wants 3.5 s between two portals. Other refusals are `"YouMustCompleteQuestToUsePortal"` and `"YouAreNotPowerfulEnoughToUsePortal"`.
  - `"The portal didn't take the character anywhere"`: the server took the use, and nothing came of it for 3 s.
- One at a time: a second call meanwhile returns `false, "The character is on its way already"`.
