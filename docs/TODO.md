# TODO

Pending work for Mag-ACClient, roughly in the order it needs to happen. Check items off as they land, and add new ones under the section they belong to.

## Housekeeping

- [x] Decide the project license: AGPL-3.0, matching the ACE code under `Source/ACE.*`.
- [ ] Add a `.gitattributes` to normalize line endings. The working tree on the Windows host is CRLF, the repo stores LF, and git on Linux shows every file as modified.
- [ ] Decide whether to also ignore `*.dat` everywhere, not just in `Dats/`.
- [ ] Work through [ACE-ISSUES.md](ACE-ISSUES.md).
- [ ] Load the `.dat` files from `Dats/` (or a configured path) at startup using `DatManager`. Register `CodePagesEncodingProvider` first; the portal dat needs code page 1252.
- [ ] ACE.DatLoader: read one file without loading the dat's whole directory, so the CLI can get iterations cheaply. The cell dat's directory costs about 85 MB. Make the change in ACE.
- [ ] ACE.Networking `Common/`: two Native AOT warnings, to fix in ACE. `MessageFragment` gets its logger through `MethodBase.GetCurrentMethod()`, and `PacketHeaderFlagsUtil` calls `Enum.GetValues(Type)`. ACE.Common, ACE.DatLoader and ACE.Entity build without any.

## Next

1. `ACE.Networking` library, built in ACE in three PRs. Plan: [ACE.Networking.md](ACE.Networking.md); PR sequence: [ACE.Networking-migration.md](ACE.Networking-migration.md).
2. Headless client `Mag-ACClient-cli`, for load tests and scripted characters. Plan: [Mag-ACClient-cli.md](Mag-ACClient-cli.md).
3. Terminal client `Mag-ACClient-tui`, for one character. Plan: [Mag-ACClient-tui.md](Mag-ACClient-tui.md).

## ACE.Networking: connect and log in

ACE.Server's network code is written from the server's side: `PacketHeaderOptional` only parses client-sent fields, and `NetworkSession` mixes acks and resends with server session logic.

- [x] Document how often an idle retail client sends EchoRequest, TimeSync and Flow (in the ACE.Networking plan).
- [x] Packet and flag definitions: `PacketHeaderFlags`, `GameMessageOpcode`, `GameEventType` and friends (in `ACE.Networking/Common`).
- [x] Packet header read/write and checksum (Hash32, with the ISAAC-encrypted checksum when the flag is set).
- [x] Fragment splitting and reassembly for messages larger than one packet.
- [x] Login handshake: LoginRequest → ConnectRequest (server sends cookie and ISAAC seeds) → ConnectResponse.
- [x] Sequence numbers, acks, resending lost packets, time sync and echo.
- [x] Clean disconnect and timeout handling.
- [x] Milestone: log in to an ACE server and read the character list. A throwaway runner did it; the app itself doesn't yet.
- [ ] The gaps listed under "Not done yet" in the [ACE.Networking plan](ACE.Networking.md#client-code).
- [ ] Carry `Source/ACE.Networking/Client/` and `Source/ACE.Networking.Tests/` into ACE as phase 3.

## Headless client: Mag-ACClient-cli

- [x] Document `acclient.exe`'s command-line arguments (in the plan).
- [x] Milestone 1: arguments and config, named loggers, one session into the world, the command input.
- [x] Milestone 2: many idle sessions from an accounts file, started a set time apart, logging in again when dropped.
- [x] Run it against an ACE server: a hundred sessions, with memory and CPU measured, and logging in again after a drop (2026-12-01).
- [ ] A run long enough to show whether memory settles, and more than a hundred sessions once characters can move apart.
- [ ] `Net.ComputeUniquePort`, and a published Native AOT build: `serilog.json` is read by reflection, which trimming may break.
- [x] Milestone 3: Lua scripts, with `/script` and `/scripts`. What a script can do is in [Scripting.md](Scripting.md).
- [x] Scripts: a command delay, timers, name patterns, equip and dequip, melee attacks; `loadtest.lua` in the repo root.
- [ ] Movement, starting with what the server asks of a client when it moves an attacker to its target. Until then a character attacks only what is within 4 m, and the load test teleports to find more. It needs ACE's physics as a library: [ACE.Physics-migration.md](ACE.Physics-migration.md).
- [x] Scripts: `use`, alone or on a target.
- [x] Scripts: `death` and `trade` events, `trade.accept()`, a `confirmation` handler that can leave a question, and four of Mag-Tools' macros in `scripts/macros/`. `loadtest.lua` loads `AutoRecharge.lua` for its mana.
- [ ] Run the macros against an ACE server: two characters trading, a tinker, a death, an item low on mana.
- [ ] Scripts: `give`, then casting, missile attacks, fellowship, the rest of trading (opening a trade, offering, declining) and vendors, each from the retail client.
- [ ] Show the lines for a death and a kill as chat, as the retail client does (`VictimNotification`, `KillerNotification`).
- [x] Read the character's options from its description, for the repeat-attacks option among others.
- [ ] Scripts: events for objects appearing and leaving; values that scripts share.
- [ ] Publish with Native AOT and run a script in it. The VM has no `clang`, which the publish needs.
- [ ] Milestones 4–5 in the plan: movement, the remaining commands.

## Terminal client: Mag-ACClient-tui

- [x] The terminal layer: our own, with the windows set by `tui.json`.
- [x] Milestones 1–5 in the plan, as far as Core goes: selection, the eight windows, chat and typed lines, dialog boxes, appraisal.
- [x] Run it on Windows.
- [ ] The mouse, colors in `tui.json`, a filter for the nearby list, and keys to wield an item or move it between packs.
- [x] Scripting, with the CLI: `-script`, and `/script` on the input line.
- [ ] `/mt` lines on the input line, over the script functions.

## Entering the world

- [x] Answer the server's DDD interrogation (dat version check).
- [x] Character list, select a character, enter the world (`ClientSession`). Tested against a scripted server, the captures and a live ACE server.
- [x] Send what retail sends around world entry: `AllegianceUpdateRequest`, the movement state and action `0x21E` (see the CLI plan).
- [x] Hold login complete until every object the character carries has arrived, as retail does.
- [x] Parse the messages the server sends right after entering: player create, object create and delete, position update, player description.
- [x] Send the first position report after the movement state.
- [ ] Run chat rooms, channels, item requests and appraisal against ACE. Say, emote, tell, the character's state and the position report ran on 2026-11-30.
- [x] Answer a teleport as retail does: movement state, position report, and login complete when the portal animation would end.
- [x] Leave the world for character selection and enter again; create and delete characters.
- [ ] Run a teleport, and a character create and delete, against ACE. Leaving the world and entering again ran on 2026-11-30.
- [ ] Milestone: enter the world and print the objects around the player. `GameClient.Objects` has them; the app doesn't print them yet.

## World state

- [x] Object model: track objects by GUID from create, delete and position update messages (`ObjectTable`).
- [x] Object model: follow pickups, who holds each item, and stack sizes.
- [x] Object model: follow parenting, state, motion and appearance, and take a re-description part by part as retail does.
- [x] Object model: forget objects that leave view, 25 s after, as retail does.
- [ ] Object model: velocity and other property changes.
- [x] Player state: properties, attributes, skills and vitals, kept up to date (`CharacterState`).
- [x] Player state: spells and enchantments, kept up to date.
- [ ] Player state: the most each vital can be, and values with enchantments applied (both need the dats).
- [ ] Position and movement updates.
- [x] Chat: read and write every chat message (`ChatMessage`, `Chat`).
- [x] Chat: the retail client's command words, and the commands that send something (`Chat.Submit`).
- [ ] Chat: the other 52 command words, and the poses the retail client takes out of speech (they need the dats).

## Client actions

- [ ] Movement: send position and motion updates.
- [x] Items: put in a pack, pick up, wield and drop, one request at a time (`GameClient.Inventory`).
- [x] Appraise an object (`GameClient.AppraiseAsync`).
- [x] Items: use, alone or on a target (`GameClient.ItemUse`).
- [ ] Use: taking from a container on the ground once it is open, the retail client's use that skips the double-click's rules (for a wielded caster), and its checks for trading and vendors.
- [ ] Items: refuse a move while an attack is beginning, as the retail client does and as `ItemUse` does ("You cannot move or use an item while attacking").
- [ ] Items: give, split and merge stacks.
- [x] Combat: melee attacks (`GameClient.Combat`).
- [ ] Missile attacks and spellcasting.

## Rendering and UI

- [ ] Choose a rendering stack.
- [ ] Texture decoding to raw pixels, without `System.Drawing`, so the graphical client runs on Linux, and possibly web and mobile. Keep the `Bitmap` export for ACE's tools; make the change in ACE.
- [ ] Terrain and buildings from `client_cell_1.dat`.
- [ ] Models and animations from `client_portal.dat`.
- [ ] UI: chat, character info, inventory.
