# How the graphical client differs from the headless and terminal clients

The graphical client is written on the `graphical-client` branch, the other two on `main`. This doc says how it uses `Mag-ACClient.Core`, `ACE.Networking` and `ACE.Physics` differently, and what else sets it apart.

- **Compared:** `graphical-client` at `7404917` with `main` at `5c42330`, December 25, 2026, and `main`'s physics fixes of that day. They parted at `00f36ad`: the branch is 268 commits on from there, and `main` 15.
- **How:** by reading the code, and with a trial merge. The graphical client was not built or run for this.
- File names below are on the branch, unless it says `main`.

## In short

- **The connection is the same.** All three use one `GameClient` for each character, over the same `ClientSession` and `ClientConnection`. Packets, timings and message formats don't differ.
- **The frame loop is in charge.** The graphical client steps the physics and takes the server's messages on its window's thread, once a frame. The other two leave the physics to a timer in Core.
- **Its portal animation decides when the client reports that it is in the world.** The other two wait a fixed time.
- **It calls most of Core itself.** The other two call little of it: their Lua scripts do, inside Core.
- **It needs more from the physics:** every object's pose, the hooks of its animations, and a sweep for the camera.
- **It has its own dat handling, settings, command line and mod system.**

## Side by side

A blank cell means that the client has nothing of the kind.

| | `Mag-ACClient-cli` | `Mag-ACClient-tui` | `Mag-ACClient` (branch) |
|---|---|---|---|
| Characters at once | Many | One | One |
| Server's messages | A handler, on the thread that receives them | A queue, read by the program's loop | A queue, emptied once a frame on the window's thread |
| Objects tracked | Its own character; everything with a script | Everything | Everything |
| Physics step | Core's timer, every 34 ms | Core's timer, every 34 ms | `Motion.Tick()` each frame, which steps at most 30 times a second |
| What moves the character | A script, or the server | A script, or the server | Keys and mouse, or the server |
| Reads the world | When a script asks | Every 300 ms | Every frame |
| Reports login complete | 4 s after the character's description, once all it carries has arrived | The same | When its portal animation ends, once that has arrived and the land is loaded |
| Reports a teleport complete | 6.7 s after it began, once the new position is in | The same | When its portal animation ends, once the new place is loaded |
| Attacks | `Combat.AttackAsync`, from a script | The same | Retail's attack keys and power bar |
| Creates, deletes and restores characters | | | Yes |
| Server's yes-or-no questions | The script, or else no | The script, or else a dialog | The script, or else a dialog |
| Dat files | Portal and cell, or none | Portal and cell, or none | Portal, cell, language and high-resolution |
| Dat versions it reports | Always the end of retail's | The same | Those of its files |
| A dat patch from the server | Logged, not applied | The same | Applied, but for the cell file; the login waits for it |
| Server silent | Closed after 140 s | The same | Given up after 40 s |
| Player idle | | | Logged off after 20 minutes, unless it is an administrator |
| On quitting | Leaves the world first | Leaves the world first | Log off leaves the world; closing the window closes the connection at once |
| Lua scripts | `--script` and a console command, also at the character list; scripts of a team talk to each other | `--script` and `/script`, also at the character list | The same engine as of the branch's last merge. One at a time, in the world only, started through the live bridge |
| Mods | | | .NET mods, with Harmony |
| Control from outside | | | `--live-bridge` and `--ui-script`, for tests |
| Command line | `ClientArguments` in Core | `ClientArguments` in Core | A parser of its own |
| Settings | `serilog.json` | `tui.json` | `UserPreferences.ini` and a layout for each character, in `UserData/` |

## Core

### Two options change how it runs

Only the graphical client sets them (`LiveSessionController_Pregame.cs`), and only the branch has them.

- **`GameClientOptions.ManualPhysicsTick`:** Core starts no timer for the physics. The host calls `Motion.Tick()`. A frame that stalls therefore stalls the physics and the position reports with it.
- **`ClientSessionOptions.ManualLoginCompleteNotification`:** Core waits for `ClientSession.NotifyPortalAnimationComplete()` in place of its two delays, on entering the world and on each teleport. `IsReadyForLoginComplete` and `IsReadyForTeleportComplete` tell the animation when it may end. The `LoginCompleteDelay` of 1.5 s that the client also sets is not read then.

### What it calls that the others don't

- **Movement:** raw keys as they go down and up (`Motion.SetKey`, `HoldRunKey`), mouse look and turning (`SetMouseLook`, `SetMouseLeft`), a jump that charges while the key is held (`BeginJump`, `CompleteJump`, `CancelJump`), and `LoseKeyboardFocus`. Scripts use `Start`, `GoToAsync` and `Jump(power)`, which take a finished intention.
- **Attacks:** `PressAttack`, `ReleaseAttack` and `UpdateAttackRequest` (`Combat_AttackRequest.cs`), a port of the retail client's attack request and power bar. It is stepped once a frame.
- **Poses:** `Motion.CopySnapshots`, described under [Physics](#acephysics).
- **State for its panels:** `SocialState` (friends and squelches), slot order in packs, shortcuts, spell bars, titles, house and barber data, and counters that tell a panel when to draw again.
- **Events for its notices:** `AutoRunChanged`, `MovementRefused`, `HouseBarrierHit`, `Inventory.Moving` and `Merging`. Some are raised on the receiving thread, so the client queues them for its own.

### What it does itself that Core has

- **Casting:** it checks the components and the target in its own code and sends through `ItemUse.CastTargetedSpellAsync` and `CastUntargetedSpellAsync`, which only the branch has. It doesn't use `Spellcasting`.
- **Character creation:** `CharGenModel` in `Mag-ACClient.UI` has the rules. `Creation/CharacterCreator` in Core is used by nothing but its tests, on `main` too.
- **Settings:** `ClientPreferencesStore` in `Mag-ACClient.UI`, not Core's `UserPreferences`.
- **Reading some messages:** sounds, effects and property updates are read by their place in the bytes, not with the library's definitions (`LiveSessionController_Messages.cs`).
- **Sending actions:** it sends 29 kinds of game action itself, with `ClientSession.SendAction`: squelches, permissions, channels, chess, the PK arenas and others. The other two send one, the answer to a yes-or-no question. The branch made `ClientSession.Send` public for the four messages that aren't game actions, such as restoring a character.

It uses neither `Locks` nor `Travel`.

### Shared behavior the branch changed

These apply to any client built on the branch's Core. They would reach the headless and terminal clients and their scripts with a merge.

- **`KnownObject.Name` has the material in front**, as retail shows it. `main` gives the bare name, which is what scripts compare with.
- **`Combat.IsAttackInProgress`** is true from the server's word that a blow began. On `main` it is true from when the attack is sent.
- **An attack is given up** when the server reports a failed motion, a cancelled action or too little stamina.
- **Typed chat** over 256 characters is refused, and so is a line to a room the character isn't listening to.
- **A character error from the server** ends the stay in the world.
- **Changed body parts** (`ObjDescEvent`, and those an object arrives with) go into the physics for every object, and whether it collides by its parts' models is then worked out again. `main` takes them only for an object that collides by its models, and leaves that to the server's state, as retail does (`CPhysicsObj::InitPartArrayObject` works it out once).
- **More property updates** change what is known of an object: its icon, its flags, its value and others.

## ACE.Networking

The library is used in the same way, and the protocol code is the same. What differs is around it.

- **Connection options:** the graphical client also sets the local address and port, from `UserPreferences.ini`, and the client version, to the value that is the library's default.
- **Statistics:** it reads `GetStatistics()` for retail's link indicator and to notice a silent server. The terminal client reads it for its traffic bars, and the headless client doesn't.
- **Changes to the library's copy:** a count of the packets asked for again (`PacketsRequested`), and the opcode `DDD_PatchtimePending`.
- **Observers in Core:** `ClientSession.OutboundActionObserver`, for mods, and `TrafficObserver`, for the live bridge's log of messages.

## ACE.Physics

Each client has a `CharacterWorld` in Core for its character, in the library's client role, whatever draws it. In the graphical client that world also feeds the renderer.

- **Snapshots:** each frame `CopySnapshots` copies every object's place, motion, animation frame, hooks and cells. It draws 50 ms behind, between the steps on either side. What is sent to the server isn't delayed.
- **Poses and hooks:** it sets `UpdateAllParts` and `AnimationHookSink`. The other clients set neither: only objects with a collision tree then keep their parts in place, and effect scripts aren't played.
- **Effect scripts:** `PhysicsWorld.HostPlaysScripts`, which the branch added to the library, keeps the world from playing them. The renderer's own `PhysicsScriptRunner` does.
- **Camera:** `Motion.SweepViewerLocal` sweeps a 0.3 m sphere through the character's world, so that the camera stays out of walls.
- **`Landblock.AnimateStaticObjects`** is never called, though the library's README has a client that draws call it each frame.

**`Mag-ACClient.Physics` is not what moves the character on a server.** It has a second set of movement and collision code (`PhysicsBody.Step`, `PlayerMovementController`, `DatWorldCollision`), which runs only without a server, with `--play on`. In a live session the project gives the camera (`FollowCamera`), some formulas (`MovementRules`), and a `PhysicsBody` that is only a copy of the character's snapshot.

**The copies of the library differ:**

| | `main` | Branch |
|---|---|---|
| A move that may charge runs | Yes, from ACE | Yes, its own fix |
| Default walk/run threshold | 15 m, as retail | 1 m |
| Run speed at a skill over 800 | The top speed, as in ACE ([ACE-ISSUES.md](ACE-ISSUES.md), 38) | By the formula, as retail (`MovementSystem::GetRunRate`) |
| `HostPlaysScripts` | | Yes |

The last two are not in the branch's `ACE-ISSUES.md`, so a new copy from ACE would lose them without notice.

## Dat files

- **Opening:** the graphical client opens all four files with `DatManager.Initialize`, and gives Core the same readers (`ClientPhysics.FromDatabases`). The others open two with `ClientPhysics.Load`. `Initialize` also adds the retired weapon skills to the skill table, which `Load` avoids.
- **Where:** `--dats`, or else `Dats` in the current folder. The others look in the program's own folder and in `Dats` inside it.
- **Patches:** `DatPatchManager` writes the server's records into the files, and `ClientPhysics.Reload` takes them up. What is missing for the cell file is in the branch's `OPEN-DIVERGENCES.md`, row 24.
- **Changes to `ACE.DatLoader`:** reading without caching, emptying the cache, closing the files, and freeing the directory once it is read.

## Only in the graphical client

- **Mods:** a folder for each in `Mods/`, with `Meta.json`. They run inside the client and reach the game, the screen and the sound.
  - They are a second way to automate a character, beside the scripts. A mod uses, moves, casts and attacks through calls of its own to Core (`Mods/Api/ModGameFacades.cs`), so what the script engine refuses or waits for doesn't hold for it.
- **Live bridge:** `--live-bridge <port>` takes JSON commands on this computer only: read the state, press keys, take a screenshot, run a script. `--ui-script` plays a file of steps, in a format of its own.
- **Without a server:** it shows a place from the dat files, for checking the drawing.
- **Command line:** it has no `--script`, `--log-level`, `--version` or `--dats none`. It alone has `--password-file`, `--data-dir` and the options for mods and pictures.
- **Projects:** `Assets`, `Audio`, `Physics`, `Render`, `UI` and `Mods.Abstractions`, each `Mag-ACClient.` and most with tests.
- **Docs, on the branch:** `INTENDED-DEVIATIONS.md`, `OPEN-DIVERGENCES.md` and `RETAIL-BUGS.md` list where it departs from retail. The branch's `CLAUDE.md` still names classes that are gone, such as `GlRenderer` and `ClientWindow`.

## Not merged yet

These differ only because the branch doesn't have `main`'s last 27 commits.

- **Only on `main`:** corpses, crafting, quests, resting, routes through portals, loot profiles, attacks that hold their ground, friends, squelches and titles, running an allegiance, and the scripts' events, files, limits and character list.
- **Written on both sides**, and to be made one:

  | Job | `main` | Branch |
  |---|---|---|
  | Books | `Books` | Methods of `GameClient` |
  | Contracts | `Contracts` | `CharacterState`, `GameClient.AbandonContract` |
  | Houses | `Housing` | `CharacterState`, methods of `GameClient` |
  | Character options | `CharacterSettings`, which sends every change at once | `GameClient.SetCharacterOption`, which holds some changes for up to 8 minutes or until the character leaves |

- **A trial merge has 14 files in conflict:** `CLAUDE.md`, `README.md`, `docs/ACE-ISSUES.md`, `MovementParameters.cs` in `ACE.Physics`, two test files, and in Core `CharacterState`, `ClientSession`, `Combat`, `GameClient`, `KnownObject`, `Motion`, `ObjectTable` and `PackRules`. `CharacterWorld` merges without a conflict and then doesn't build: both sides handle `ObjDescEvent`, so the case and `OnAppearance` are there twice.
- **`ACE-ISSUES.md` uses the numbers 32 to 35 for different issues** on the two sides.
