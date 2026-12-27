# ACE.Physics: how the clients move

ACE's physics library, `Source/ACE.Physics`, is a port of the retail client's, for a server and a client alike. It was written in ACE (PR #4607) and is copied here. How to call it, and where it differs from retail, is in its own `README.md`. Its design and open items are in `../ACE/PR-physics-rewrite.md`. This doc has the retail client's behavior that a client has to follow, and what Mag-ACClient does with the library.

## What Mag-ACClient does

In `Source/Mag-ACClient.Core/Movement/`, with `Motion` (`GameClient.Motion`) as the public side:

- **`ClientPhysics`** reads `client_portal.dat` and `client_cell_1.dat`, once for the process. `--dats <folder>` names their folder, and otherwise they are looked for in the program's own folder and in `Dats` inside it, and nowhere else. Without the files a character stands where the server puts it (`StandingCharacter`).
  - It opens the two files itself and not with `DatManager.Initialize`, which would add the retired weapon skills to the table that character creation lists. Nothing the clients read goes through `DatManager`.
- **`CharacterWorld`** is one character's world: a `PhysicsWorld` in the client role, with the objects the server describes and the land around the character. It runs a frame every 34 ms.
  - Each session has its own, because each is told of other objects at other times. Sessions share only the dat files.
  - It keeps the landblocks itself: at most 49, and then it drops the ones out of view. An object out of view for 25 s is forgotten, as in retail.
  - The physics asks it for the landblocks it holds around one, without reading any (`HeldLandblockSource`), so what stands at an edge is in the cells on both sides of it: 10 of the 2,200 objects and pieces of scenery that the dat places in the 25 landblocks around Holtburg (buildings not counted). A landblock that is dropped lets go of those cells first (`Landblock.ReleaseShadowObjs`).
  - An object whose model the dat doesn't have is left out.
  - Where the library's README and retail differ, it keeps to retail: the interpreter has its turn in every frame, and control goes to the server after a movement is applied, not before ([ACE-ISSUES.md](ACE-ISSUES.md) #22).
  - A fault in the physics is logged (`SessionLog` 116 and 117), and the simulation goes on.
- **`CharacterCommands`** is the library's `CommandInterpreter`: keys in, and `MoveToState`, `AutonomousPosition` and `Jump` out.
- **`Pursuit`** takes the character to an object or a place, or keeps it near an object, for `Motion.GoToAsync`, `GoToPlaceAsync` and `Follow`. The retail client has nothing of the kind, so it presses the keys a player would: forward, and a turn key while the object is more than 8 degrees to one side. Before it sets off, and when the object is more than 60 degrees to one side, it turns on the spot with `CommandInterpreter::TurnToHeading`, which the retail client has for plugins. So the server is told what it is told of a player who runs there.
  - A turn to a heading can't be made on the run: the physics stops the character when the turn is over (`MoveToManager::CleanUpAndCallWeenie`), and the server isn't told.
  - A turn key turns 3.8 degrees in a frame on the run, and twice that in a frame of two steps, which is why the key is let go at 4 degrees and not at 0.
  - After the forward key is let go a running character goes on for 0.7 m.
  - **A way around** what is between the two is looked for when the walk straight to the object can't be made (`PathFinding`). The character stands meanwhile, and then goes by the places of the way.
    - `PathSearch` goes over the ground in squares of a meter, the nearest to the object first, and has a probe try the walk from each to the next. The way found is made straight: a place the character can walk past in a line is left out. It tries 300 m of walks in a frame, which held the world's lock for 6 ms in a debug build, and 25,000 m in all, which on open ground is some 65 m to every side.
    - The squares begin where the character stands, and a doorway is hardly wider than the body. So a search with the walk that finds nothing is made once more with the squares half a meter further north and east. From 145 places in the middle of Holtburg, with its doors and people as in retail captures, its barkeeper (three doors in) was reached from 132 with one search and from 144 with the second.
    - `WalkProbe` tries a walk as the body would make it: strides of 0.4 m, each a transition as a frame makes one (`CPhysicsObj::UpdateObjectInternal`), from the ground the last one ended on and with the face it slid along (`CPhysicsObj::get_object_info`). A stride that gains less than 0.3 of its length, or leaves the ground, ends the walk, and so does 0.3 m of being pushed aside by what the body touches. So a body that would slide along a wall to get there is not let: straight at a house in Holtburg the character slides around its corner, and a way keeps it clear.
    - `SweepProbe` is the cheap test, as Holtburger's planner has one: the body's spheres, the lowest raised by a step's height, are swept in a straight line, and the land's height and slope are looked up. Indoors the sweep goes level and a sphere is let down to find the floor, so it gets up no ramp that rises more than a step in a piece of 1.5 m: in three of six dungeons it stayed on the floor it began on.
    - `PathFinding.Walk` searches with the walk. `PathFinding.Sweep` searches with the sweep, has the walk check the way, and searches with the walk from then on once the sweep found no way or the walk couldn't follow one.
    - The two against each other, on 240 pairs of places up to 85 m apart around Holtburg, in a debug build: the walk straight there was free for 188, and both found a way for the other 52. A search took 11 ms with the walk (32 ms at most), and 7 ms with the sweep, the walk's check and the walk's own search where it was needed. The ways were as long. The walk couldn't follow 3 of the sweep's ways: one of them, followed, took the character against the corner of a house. The sweep refused 29 of the walk's. A search that finds nothing took 0.5 s with the walk and 0.12 s with the sweep.
    - **The character is at the object** when the two touch, or when it is within the distance asked for and `PathProbe.Sees` it: a sphere of 0.2 m, swept as a viewer's (`ObjectInfoState.IsViewer`) from the body's upper sphere to the object's near side, meets nothing. Creatures don't stop a viewer. The search ends on the same test, so it doesn't end beneath an object on the floor above, or behind a wall. A sweep took 9 to 15 µs over 3 to 6 m and 52 µs over 18 m, in a debug build, and is made again only when one of the two has moved.
    - Indoors, in dungeon `0x0015` of the dat, in a debug build: from its first room the walk reached 2,173 squares in 96 cells over 24 m of height. To somebody 5.8 m away behind a wall, a search tried 1,376 m of walks in 26 ms and found a way of 53 m over the floor above, which the character went in 17 s.
    - Beside that dungeon's ramp the body stuck where the walk had passed: a frame's stride put it on the ramp's side, sliding along a face, and the walk's longer stride went over the spot. Held up, it looks again from where it stands, and the walk starts with the body's slide, so the next way goes back down and around. Without the slide the same way was found 5 times.
    - Around a spot that held the body up, the walk's strides are 0.14 m from then on, as a frame's are. The slide alone isn't always enough: an edge held the body, and the long stride passed over it in every search. Of the 144 trips below, 3 more arrive with the short stride than without.
    - A character sets off on a way within 0.1 degrees of its heading. A way may run right along a steep face or the edge of deep water. There the body doesn't slide: at a heading a few degrees toward the edge it stays where it is, for the walk and for the real body alike.
    - **Doors** (`Doors`): a closed door that a player may use is made ethereal while a way is looked for, so the way goes through it. On its way the character sweeps the same sphere 1.5 m ahead in every frame that such a door is within 6 m. When the sphere meets one, the character lets go of its keys, comes to a stand, has the door used (`ItemUse`, so the server's answers stay in order) and waits until the door is ethereal. After 5 s without that, or at once when the server says that the door is locked, the door counts as shut for a minute, and a way is looked for again. When the pursuit is to unlock doors, `Locks` first tries the character's keys and lockpicks on it, once a door, and then the door is used again. In a debug build the look ahead takes 20 µs of a frame while a closed door is within 6 m, and going over 200 doors in the world another 10 µs. Not run against a server.
      - Retail, from 300 captures with 1,287 uses of doors: a door is described closed as `ReportCollisions, HasPhysicsBSP` and open with `Ethereal` as well, usable `Remote` or `No`, with a use radius of 2 or 0.5. The server opens one with the motion `On` and closes it with `Off`, and never sends its state: the motion's animation makes it ethereal (`AnimationHookType.Ethereal`), 0.1 s after it arrives here. `On` followed the use after 0.4 s at the median and 7.6 s at most. The use is answered with no error whether the door opened or not, and using an open door closes it. A locked door or chest makes the sound `OpenFailDueToLock` when it is used: that came with 304 of 309 lines saying that something is locked, in 920 captures. ACE sends it too.
      - After the use a retail server moves the character to the door (`MoveToObject`), so server control doesn't end a pursuit that waits for a door, and no key is pressed meanwhile, which would end the server's move. ACE turns the character and then also sends the door's state ([ACE-ISSUES.md](ACE-ISSUES.md), 23).
    - The character counts as held up when it holds the forward key for 1.5 s and hasn't moved 0.25 m, and then looks again: 5 searches at most for `GoToAsync`. Whether it came nearer isn't asked, since an object that runs ahead holds nothing up.
    - **A place** (`Destination`) further off than 60 m on the map, outdoors, is gone to in legs, each of which ends 40 m nearer to it. For each leg the walk straight on is tried, and then a way is looked for, with 5 searches for every leg. A place from the map's coordinates has no height, so near on the map is there. A dungeon has no legs, since a way there may lead anywhere before it comes nearer.
      - 144 trips of 1.9 km from twelve places in twelve directions, over the dat files' land with nothing else on it: 87 arrived. From two of the places none did: every way ended within 1.5 km. For 56 of the others a search found no way for a leg: twice 25,000 m of walks didn't get around what was there. One was held up in all 5 searches of a leg.
      - Of 48 such trips from six towns each took 0.03 to 0.5 s of the processor's time, and the slowest second of any 0.13 s, in a debug build.
      - The character needs the server to confirm its place as it goes: the leash (below) holds it 50 m from the last one.
    - When the object moves more than 3 m, the way is kept while the walk from its end to the object can be made. A follower that finds no way looks again after 5 s, and twice as long each time up to a minute while the object stays within 3 m.
- **`CharacterAbilities`** works out the run and jump skills as `CACQualities::InqRunRate` and `InqJumpVelocity` do: attributes, ranks, augmentations, enchantments, vitae, burden and stamina.
- **The object table** takes the character's own place from here, and everything else's from the server.
- **Parts put in place of an object's own** (`ObjDescEvent`, and those it arrives with) are taken only for an object that collides by its parts' models (`HasPhysicsBSP`). Retail takes them for every object, since it draws them. In 161 captures 34,548 objects in the world came with such parts. 167 of them collide by models, and each of those was sent the parts it had already. The 2,496 different parts would take 92 MB.
- **An item taken out of a pack** (`InventoryRemoveObject`) is kept for 25 s without a holder, as retail keeps it. In those captures the server said something more about 1 of 3,344 within that time.

**Not done:** a way planned over the whole map; ways through portals; the poses; a moving object's place in the object table, which stays what the server last said.

## How well it matches

`RetailMovementTests` plays a retail capture to the client: the server's messages at their times, and the keys that the retail client's reports say were held. Each report then says where the retail client had the character.

Over 120 captures of `02-01-2017` (2026-12-20, with the library copied that day), the distance between ours and retail's:

| | Places | Median | 9 of 10 within | 99 of 100 within |
|---|---|---|---|---|
| Standing | 69,673 | 0.000 m | 0.019 m | 0.366 m |
| Moving | 314,672 | 0.130 m | 0.400 m | 1.137 m |
| In the air | 2,518 | 0.203 m | 2.277 m | 28.181 m |

- All 776 jumps are as fast as the retail client's.
- Of 2,145 movement states sent on arriving, 1,393 are rebuilt byte for byte, 468 but for the rounding of a coordinate, and 196 with other keys held. The other 88 aren't explained.
- No fault in the physics.
- On 2026-12-16 the same captures gave 0.494 m and 1.451 m for moving, in 9 of 10 and in 99 of 100. Which change since then accounts for it wasn't traced.
- The held-landblock lookup changes none of these numbers: the run without it printed the same report.

Few steps are far off: in 40 captures, on 2026-12-15, 293 of 48,377 moving steps end more than 3 m apart. In 110 of them the retail client stood still with a key held and ours went on, and in 21 it was the other way round. Why isn't traced.

**Cost** (Release build on the VM, 2026-12-15, the world alone, without the connection or a running timer):

| | CPU for each second | Memory |
|---|---|---|
| Standing, nobody around | 0.03 ms | 0.6 MB |
| Running in a circle in Holtburg, 40 creatures standing around | 0.12 ms | 0.9 MB |
| Running across the land for 20 minutes | 0.1 to 0.5 ms | 2.9 to 4.7 MB |

In the 20-minute run, five characters averaged 2.9 MB after 200 s and 4.7 MB at the end, and it was still rising. Some had stopped against something on the way.

Not measured: many moving creatures, dungeons, and the whole client.

**Against a live server** only this was tried, on 2026-12-24: `go_to` through closed doors, across the training academy, between the vendors of Holtburg and 1 km across country and back, the walk the server asks for before a give, and turning.

## Retail client behavior: its own character

From `acclient.c`. Each function named here was read; what isn't named wasn't checked.
`CommandInterpreter` calls its own methods through its vtable. Which slot is which method comes from a dump of `ACCmdInterp`'s vtable that wasn't re-checked, though the calls read consistently with it.

### The frame

- `SmartBox::UseTime` runs `CPhysics::UseTime`, then the events that arrived from the server, then `CommandInterpreter::UseTime`.
- `CPhysics::UseTime` does nothing until 1/30 s has passed since it last ran. Then it calls `update_object` on every object.
- `CPhysicsObj::update_object`, by the time since the object's last update:
  - 0.0002 s or less, or more than 2 s: no step, and the time is dropped.
  - Up to 0.2 s: one step of the whole time.
  - More: steps of 0.2 s, then the rest if it is over 1/30 s. A smaller rest waits for the next frame.

### What it sends

The autonomy level is 2 (`CommandInterpreter`'s constructor), so `UsePositionFromServer` is false.

- **`MoveToState`,** from `CommandInterpreter::SendMovementEvent`: the raw motion state, the position, four of the object's timestamps, and whether it stands on ground.
  - `HandleKeyboardCommand` sends it after each command it applies, except Jump.
  - While the server controls the character, a key's release is swallowed, and a key's press takes control back first.
  - Each one restarts the second that `AutonomousPosition` counts.
- **`AutonomousPosition`,** decided every frame by `ShouldSendPositionEvent`:
  - more than 1 s since the last send: when the cell or the frame differs from what was last sent;
  - within that second: when the cell differs, or the plane the character stands on does.
  - `SendPositionEvent` sends only with both Contact and OnWalkable set. Nothing is sent in the air.
  - It doesn't ask who controls the character: the reports go on while the server moves it.
- **`Jump`,** from `ClientCombatSystem::DoJump` when `CMotionInterp::jump` succeeds: the extent, the velocity, the position and the timestamps.

On arriving, the first `MoveToState` depends on whether the retail client has the land there loaded. It reads land in the background, so for land it doesn't have yet it sends the place the server gave and whether the character stood on the ground *before* (no, for one that enters the world). Found in captures; see [How well it matches](#how-well-it-matches).

### When the server moves the character

- `CPhysics::SetObjectMovement` applies a movement event (`0xF74C`) to the player's own object only when it isn't autonomous: the server's echo of the client's own movement is ignored.
- When one is applied, `CommandInterpreter::LoseControlToServer` marks the character as controlled by the server, stops autorun and ends a jump being charged. It sends nothing.
- `MovementManager::unpack_movement` cancels a move in progress and unsticks the object, sets the stance, and then applies an interpreted motion state (type 0) or starts a move or turn in `MoveToManager` (types 6 to 9).
- `MoveToManager::UseTime` advances the move only while the object touches something.
- `MoveToManager::CleanUpAndCallWeenie` calls no weenie: it is `CleanUp` and `StopCompletely`. Nothing here tells the server how a move ended; it has the position reports.
- Control comes back in `CommandInterpreter::TakeControlFromServer`, on a key press, or from `CommandInterpreter::UseTime` when the move is over and a movement key is still held.

### Positions from the server

`SmartBox::HandleReceivedPosition`, for the player's own object:

- **A newer force-position stamp:** the character is put at the server's position, keeping its own heading, and `SendPositionEvent` reports at once.
- **A newer teleport stamp:** `TeleportPlayer`, then `ConstrainTo` the new position, and the velocity is set to zero.
- **Otherwise:** only `ConstrainTo`. The character isn't moved. At an autonomy level other than 2 it would be interpolated there.

For any other object it is `MoveOrTeleport`.

The leash is `ConstraintManager::adjust_offset`. It adds up the distance moved since the server's last position. Between a start and a maximum distance it scales each step down, and past the maximum it stops the character. It applies only while the object touches something.
