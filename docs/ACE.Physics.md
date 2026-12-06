# ACE.Physics: a shared physics library

A plan for a session in `../ACE`. It moves ACE's physics code out of `ACE.Server` into a new library, `ACE.Physics`, that the server and a game client can both use.
Mag-ACClient will copy the library the way it copies `ACE.Common`, `ACE.Entity` and `ACE.DatLoader`.

Written 2026-12-05 against ACE master `97093ab2d`. Line numbers are that commit's and will drift: find the code by its text.

## End state of Phase 1

- `Source/ACE.Physics/ACE.Physics.csproj` holds the 163 files that are now under `Source/ACE.Server/Physics/`, in the same sub-folders.
- It references `ACE.Common`, `ACE.Entity` and `ACE.DatLoader` and nothing else. `ACE.Server` references it.
- Its namespaces are `ACE.Physics.*` where they were `ACE.Server.Physics.*`. No type is left in the `ACE.Server.Physics` namespace.
- The server behaves as it does now. Phase 1 is file moves, namespace and `using` updates, accessibility changes, and the few seams below. It fixes nothing.

## Rules

- `../CLAUDE.md` and ACE's own `CLAUDE.md` apply. In particular: branch from `origin/master` with `--no-track`; never commit, the user does; keep each file's line endings and encoding; stage by file name.
- The work has three steps, A, B and C. The build and the tests pass at the end of each. Stop after each one and tell the user what is ready to commit, so that the seams, the moves and the renames are three separate commits.
- When something in the physics code looks wrong, leave it and log it the way ACE's `CLAUDE.md` says. A fix mixed into a move can't be reviewed.
- `ace.networking-phase-1` is not in master, and it edits `using` lines in some of the same server files (`Player_Tick.cs`, `WorldObject.cs`). Base this on master, not on that branch, unless the user says otherwise.

## What was checked, and how

I extracted master's `Source/ACE.Server/Physics` with `ACE.Common`, `ACE.Entity` and `ACE.DatLoader` to a scratch folder and compiled the physics folder as a library on its own.

- **The ties to the rest of the server are in 9 of the 164 files.** They are listed under step A. To show the list is complete, I replaced the server's types with empty stand-ins that have exactly the members listed, and the folder compiled with no errors.
- **No NuGet package is needed** beyond what `ACE.Common` brings (`Microsoft.Extensions.Logging`).
- **The rename compiles inside the library.** After replacing `ACE.Server.Physics` with `ACE.Physics` in every file, the only new error was `Network.Structure.RawMotionState` in `Animation/RawMotionState.cs`, which step A removes.
- **Nothing in the physics folder is `internal`,** and every top-level type is `public`. There is no `InternalsVisibleTo` in the solution.
- **Outside the physics folder,** 50 files name the physics namespaces: 47 in `ACE.Server` and 3 in `ACE.Server.Tests/Physics`. They have 66 `using ACE.Server.Physics...` lines, 88 partly qualified names such as `Physics.Common.SetPosition`, and 16 reads of `WeenieObj.WorldObject`.

Not checked: I did not build `ACE.Server` against the split library. The server side of every seam is untested.

## Design

The library must suit the server and a traditional client, which is one game world in one process. The physics code is a port of the retail client's, and it already has both modes: `PhysicsEngine.Instance.Server` chooses, and with it false `LScape` loads landblocks from the dat files itself and `GfxObj` keeps what a renderer needs.

- **The game object behind a physics object is reached through `WeenieObject`,** as in the retail client, where `CWeenieObject` is an abstract class. The library holds the base class, and the host supplies the subclass: the server's wraps a `WorldObject`, a client's wraps what it knows of an object.
- **The host owns the clock.** It sets `PhysicsTimer.CurrentTime`: the server from its world tick, a client from its frame loop.
- **The library knows no network types.** It references neither `ACE.Server`'s network structures nor `ACE.Networking`. The host converts.
- **Process-wide state stays as it is.** `PhysicsEngine.Instance`, `LScape.Landblocks`, `ServerObjectManager.ServerObjects`, `AdjustCell.AdjustCells` and the dat caches are static, which is right for one world per process. Don't add per-instance contexts. See "What Mag-ACClient does itself".
- **The server pays nothing for the split.** That is the test of every seam below: no new allocation, no second resolve of a weak reference, and flags that are read in loops stay data.

## Step A: cut the ties, in place

Still one project. After this step nothing under `Source/ACE.Server/Physics/` names a type from the rest of `ACE.Server`.
Whatever leaves the folder goes to a namespace other than `ACE.Server.Physics`; step C depends on that.
This is the only step that can change what the server does or costs.

**A1. `BoundingBox.cs` stays with the server.** Only `Entity/ModelMesh.cs` and `Entity/Scenery.cs` use it. Move it to `Source/ACE.Server/Entity/`, namespace `ACE.Server.Entity`. `Collision/BBox.cs` is a different class, which the physics uses.

**A2. Split `Common/WeenieObject.cs`.**

- The base class stays: not sealed, constructor `protected`, with the flags (`IsPlayer`, `IsCreature`, `IsStorage`, `IsCorpse`, `IsMonster`, `IsCombatPet`, `IsFactionMob`, `Faction1Bits`, `FoeType`, `PlayerKillerStatus`), `DummyObject` and `SameFaction`.
  - The flags must stay as cheap to read as a field: `{ get; protected init; }` properties, or a protected constructor that takes them.
- A sealed subclass in `ACE.Server` (suggested: `ServerWeenieObject`, in `WorldObjects/`) takes `WorldObjectInfo`, `WorldObject`, the constructor's body and the logger. `WorldObject.cs:171` is the only place that makes one.
- `PotentialFoe` reads only the two objects' `CreatureType`. With the member that A4 adds it can stay in the base.
- Every other method that reads `WorldObject` becomes `virtual`, and its body moves to the subclass unchanged: `InqJumpVelocity`, `InqBurden`, `InqRunRate`, `IsImpenetrable`, `IsPK`, `IsPKLite`, `InqCollisionProfile`, both `DoCollision`, `DoCollisionEnd`, `OnMotionDone`, `OnMoveComplete`, `CanBypassMoveRestrictions`, `CanMoveInto`.
  - The base's body is what the method does today when `WorldObject` is null, since that is `DummyObject`'s case.
  - `OnMotionDone`, `OnMoveComplete` and `CanBypassMoveRestrictions` throw today on a null `WorldObject`. Find out whether `DummyObject` can reach them before choosing between a no-op and a throw, and say which you chose.
- The 16 reads of `WeenieObj.WorldObject` elsewhere in the server keep working through an extension property in `ACE.Server` (C# 14, the default for net10.0) that casts to the subclass. If the user prefers no extension members, edit the 16 call sites.

**A3. `PhysicsObj.cs`: replace each read of the server's objects with a call on `WeenieObj`.**

| Lines | What it reads now | On the base class |
|---|---|---|
| 103-112 | `WorldObject.Name`, or "NULL" without one | no name |
| 1307-1313 | a `SpellProjectile` entering the world, the `spell_projectile_ethereal` property, `SetProperty(Ethereal)` | not a projectile |
| 1341-1352 | no `WorldObject`: fail; else `WorldObject.ScatterPos` | no object, so fail, as `DummyObject` does now |
| 2289-2364 | `enqueue_objs`, `enqueue_obj`: `Player.TrackObject`, `LastTeleportTime`, `Teleporting`, `ActionChain` | nothing |
| 2391-2392 | `WorldObject.SyncLocation()` | nothing |
| 2410 | the known player's `WorldObject` is gone | gone |
| 2430 | `WorldObject is SpellProjectile` | false |
| 3491 | `WorldObject is Player player && player.LastContact` | false |
| 4276-4290, 4328 | no object, teleporting, or not | no object |

- Move the two `enqueue` bodies and `TeleportCreateObjectDelay` to the subclass whole; `PhysicsObj` keeps the methods and forwards.
- Where the code reads `WorldObject` once and uses it several times (4276-4290), keep it to one call, for instance one that returns a nullable. The reference is weak, and resolving it twice costs more and can give two answers.
- Line 1307 also reads `PropertyManager`. Fold that into the server's override.

**A4. `Common/ObjectMaint.cs`.**

- Four methods return server types: `GetVisibleObjectsValuesOfTypeCreature`, `GetKnownPlayersValuesAsPlayer`, `GetKnownObjectsValuesAsCreature`, `GetVisibleTargetsValuesOfTypeCreature`. Move them to `ACE.Server` as extension methods, so their callers (1, 8, 1 and 8) don't change.
  - The two with 8 callers are built on `GetKnownPlayersSnapshot()` and `GetVisibleTargetValuesSnapshot()`. Make those two public and move the bodies unchanged: no new allocation.
  - The other two hold the private lock. Rebuild them on `GetVisibleObjectsValuesWhere` and `GetKnownObjectsValuesWhere`, and check what their one caller each costs.
- Lines 1032-1033 read `WorldObject?.CreatureType` and test `WorldObject != null`: two more members on the weenie.

**A5. `Common/LScape.cs:58-64`.** In server mode `get_landblock` calls `LandblockManager.GetLandblock(...).PhysicsLandblock`. Replace the call with a static hook that the server sets where it makes the engine (`WorldManager`'s static constructor). The client branch below it stays.

**A6. `Common/Landblock.cs:649`.** `SetAdjacents(List<Server.Entity.Landblock>)` has one caller, `LandblockManager.cs:690`. Take the server type out of the signature without a new list per call, for instance with a generic overload that takes a selector.

**A7. `Common/PhysicsTimer.cs`.** `CurrentTime` reads `Timers.PortalYearTicks`. Give it its own settable static, and set it where the server advances the clock (`WorldManager.cs:392`, the only writer) and once before the first read.
- Today the first read initializes `Timers`, so the value is never 0. Find the earliest read at startup and in the tests, and make sure the first set comes before it.

**A8. `Animation/MovementParameters.cs:216`.** The constructor from the network's `MoveToParameters` has one caller, `Creature_Navigation.cs:356`. Replace it with one that takes the seven values; the caller passes the structure's fields. It must not run the parameterless constructor's defaults, which the current one doesn't.

**A9. `Animation/RawMotionState.cs:117`.** `SetState(Network.Structure.RawMotionState)` has one caller, `Player_Tick.cs:277`. Move it to `ACE.Server` as an extension method; the fields it sets are public.

**Then** drop the `using` lines for `ACE.Server.Entity`, `ACE.Server.Entity.Actions`, `ACE.Server.Managers`, `ACE.Server.WorldObjects` and `ACE.Server.Network.Structure` from the physics files.

## Step B: move

- Create `Source/ACE.Physics/ACE.Physics.csproj` on the pattern of `ACE.DatLoader.csproj`: net10.0, Any CPU, `Nullable` and `ImplicitUsings` disabled, the same package metadata. Leave out `System.Drawing.Common` and `IsAotCompatible`.
- `git mv` every file and folder from `Source/ACE.Server/Physics/` to `Source/ACE.Physics/`.
- Add the project reference to `ACE.Server.csproj`, the project to `ACE.sln` (Debug and Release, x64 mapped to Any CPU, as the other libraries are), and a `COPY` line to the `Dockerfile` beside `ACE.DatLoader`'s.
- Change no namespace yet. A library may hold the `ACE.Server.Physics` namespace, so this step builds with no other edit, and the commit is pure moves.

## Step C: rename

- In `Source/ACE.Physics/`, replace `ACE.Server.Physics` with `ACE.Physics` everywhere: namespaces, `using` lines, the alias in `PhysicsObj.cs` and doc comments.
- In the 50 other files, replace it in the `using` lines, in place. Don't re-sort them.
- Leave the 88 partly qualified names alone. `Physics.Common.X` written inside `ACE.Server.*` finds `ACE.Physics` through the `ACE` namespace, as long as no type remains in `ACE.Server.Physics`. That follows from C#'s lookup rules; I haven't compiled it.
- The tests stay in `ACE.Server.Tests/Physics`. Their namespace, `ACE.Server.Tests.Physics`, is not affected.

## Acceptance

- **After A:** the physics folder compiles alone. Extract it with the three libraries to the VM's own disk (`git archive`), add a csproj that references them, and build: no errors, no stand-ins.
- **After C:** `git grep "ACE\.Server\.Physics" -- Source` finds nothing.
- **After each step:** `dotnet build Source/ACE.sln`, and the test counts match a fresh run of master.
- **After A:** an A/B of master against the branch by the load-test process. The expectation is no measurable change. If there is one, find the seam that costs it before going on.
- The server starts, and a character logs in, moves, fights and teleports.

## What this breaks

- **Mods.** A Harmony mod compiled against `ACE.Server.Physics.*` stops loading: the types change assembly in step B and namespace in step C, and a type forwarder can't follow a namespace change. Mods need a rebuild with new `using` lines.
- **Log filters.** Three physics classes log under their type names, which change with the namespace. The repo's own log configs don't name them.

## Not in Phase 1

- A test project for the library.
- Native AOT compatibility.
- The client's side of the physics that the server port left out or changed, such as applying movement from the network.
- Server-only code that stays in the library: `ObjectMaint`'s server bookkeeping, the `*_server` methods of `PhysicsObj`, `ServerObjectManager`'s name.
- Any fix or speed-up.

## What Mag-ACClient does itself

The headless client runs many sessions in one process, and the library's static state is one world. That is Mag-ACClient's problem to solve, in its own code.
Nothing in `ACE.Physics` should change for it. The design there is not chosen yet; one candidate is a single shared world for all the sessions on one server, since they see the same objects under the same IDs.

## For the user to decide

Each has a default, so the session isn't blocked.

- **Mods break** on the namespace change. Default: go ahead, as asked.
- **`WeenieObj.WorldObject` in server code:** a C# 14 extension property, or 16 edited call sites. Default: the extension property.
- **Names** of the server's weenie class and the new members. Default: the session picks, and lists them when it stops after step A.
