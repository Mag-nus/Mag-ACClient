# ACE.Physics plan

**Status:** not started. ACE's master has the empty `ACE.Physics` and `ACE.Physics.Tests` projects, and the code is still in `ACE.Server/Physics`. The steps are in [ACE.Physics-migration.md](ACE.Physics-migration.md).

ACE's physics code is a port of the retail client's, changed to suit a server. The plan moves it out of `ACE.Server` into a library that the server and a game client both use. Mag-ACClient copies it in, as it copies `ACE.Common`, `ACE.Entity`, `ACE.DatLoader` and `ACE.Networking`.

Read against ACE `origin/master` at `c5a9ad07e` and the 2013-09 decompilation, on 2026-12-06. Line numbers are that commit's and will drift: find code by its text.

## Decisions

- **One library, two roles.** `PhysicsEngine.Instance.Server` chooses, as it does now. The server's paths stay, under their names.
- **The game object behind a physics object is reached through `WeenieObject`,** as in the retail client, where `CWeenieObject` is an abstract class. The library holds the base class and the host supplies the subclass: the server's wraps a `WorldObject`, a client's wraps what it knows of an object.
- **The host owns the clock.** It sets `PhysicsTimer.CurrentTime`: the server from its world tick, a client from its own loop.
- **The library knows no network types.** It references neither `ACE.Server`'s network structures nor `ACE.Networking`. The host reads and writes the messages.
- **Process-wide state stays as it is.** `PhysicsEngine.Instance`, `LScape.Landblocks`, `ServerObjectManager.ServerObjects`, `AdjustCell.AdjustCells` and the dat caches are static, which is right for one world per process. No per-instance contexts.
- **The server pays nothing for the split:** no new allocation, no second resolve of a weak reference, and flags that are read in loops stay data.
- **Client code is written here first,** in Mag-ACClient's copy of the library and against the retail client, then carried into ACE.

## What the server flag chooses

`PhysicsEngine.Instance.Server` is read in 9 places. Nothing in the folder sets it; the server does, at `WorldManager.cs:54`.

| Where | With the flag set | Without it | It decides |
|---|---|---|---|
| `PhysicsObj.cs:155` | allocates `RequestPos` | leaves it null | the server's bookkeeping |
| `PhysicsObj.cs:2158` | `change_cell_server`, which tracks who sees what | `leave_cell`, `enter_cell` | the server's bookkeeping |
| `Common/LScape.cs:58` | takes the landblock from the server's `LandblockManager` | loads it from the dat and keeps it in `Landblocks` | who owns the landblocks |
| `Common/LScape.cs:107` | removes only the `AdjustCell` entry | also removes the landblock | who owns the landblocks |
| `Common/GfxObj.cs:45`, `54`, `65` | skips the polygon tables and the sort center | builds them | render data |
| `Common/LandblockStruct.cs:403` | skips `ConstructUVs` | builds the terrain's texture coordinates | render data |
| `PhysicsObj.cs:3661` | sets part frames only for objects with a physics BSP | sets them for every object | probably render data; unchecked |

A client without a renderer wants the second column in the first two groups and the first column in the third. Phase 2 gives the third its own flag.

## Where the port stands for a client

The server calls none of `ConstrainTo`, `InterpolateTo`, `MoveOrTeleport`, `set_state`, `unpack_movement` and `MotionInterp.jump`, so those paths have never run. This is what a client's own character needs, and what ACE has of it:

| Retail | ACE's port |
|---|---|
| `CPhysics::UseTime` | `PhysicsEngine.UseTime` walks a list that nothing fills. The server calls `update_object` on each object itself, and a client can too. |
| `CPhysicsObj::update_object` | Present, with the server's steps: nothing until 1/30 s has passed, then steps of at most 0.1 s. Retail's are below. |
| `CPhysicsObj::SetPositionInternal` | Fails for an object without a `WorldObject`. |
| `MovementManager::unpack_movement` | Empty. |
| `MoveToManager` | Present, with three changes for the server: it snaps the heading when it stops turning, it counts a move as arrived once it has passed within 1 m, and `CleanUpAndCallWeenie` calls `OnMoveComplete`. |
| `ConstraintManager` | Present. `adjust_offset` sets the distance moved where retail adds to it ([ACE-ISSUES.md](ACE-ISSUES.md) #16). |
| `CPhysicsObj::MoveOrTeleport` | Always snaps: the distance to the player that it tests is never computed. |
| `InterpolationManager` | Throws on first use (#16). |
| `CPhysicsObj::set_state` | Doesn't store the new state (#16). |
| `CWeenieObject`'s jump and run answers | `JumpStaminaCost` returns 0, which `jump_is_allowed` takes as a refusal. `InqJumpVelocity` and `InqRunRate` read the server's `Player` and `Creature`. |
| `CommandInterpreter`, `ACCmdInterp` | `Command/`: 6 files, 1,180 lines, used by nothing. `SendMovementEvent` and `SendPositionEvent` are empty, and `ShouldSendPositionEvent` returns true. |
| `SmartBox`'s handling of position and movement events | Absent. `Common/SmartBox.cs` is fields and one callback. |

Drawing, lighting, sound and physics scripts are stubs ("gfx omitted from server"). They matter only to a graphical client and are not listed.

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

Mag-ACClient already writes `MoveToState` and `AutonomousPosition` (`MovementMessages`), and sends them on entering the world and after a teleport.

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

## What Mag-ACClient does itself

- **Many sessions in one process.** The library's static state is one world, and the headless client runs many characters. Nothing in `ACE.Physics` changes for that. The design isn't chosen yet; one candidate is a single world shared by all the sessions on one server, since they see the same objects under the same IDs.
- **The client's side of the seams:** its weenie, the messages, and the loop that sets the clock.
