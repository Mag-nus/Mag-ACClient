# TODO

Pending work for Mag-ACClient, roughly in the order it needs to happen. Check items off as they land, and add new ones under the section they belong to.

## Housekeeping

- [x] Decide the project license: AGPL-3.0, matching the ACE code under `Source/ACE.*`.
- [x] Add a `.gitattributes` to normalize line endings. The working tree on the Windows host is CRLF, the repo stores LF, and git on Linux shows every file as modified.
- [ ] Decide whether to also ignore `*.dat` everywhere, not just in `Dats/`.
- [ ] Work through [ACE-ISSUES.md](ACE-ISSUES.md).
- [x] Load the `.dat` files from the program's own folder, `Dats/` inside it, or the folder `--dats` names (`ClientPhysics`).
- [ ] ACE.DatLoader: read one file without loading the dat's whole directory, so the CLI can get iterations cheaply. The cell dat's directory costs about 85 MB. Make the change in ACE.
- [ ] Delete the two superseded plans, [ACE.Networking-migration.md](ACE.Networking-migration.md) and [ACE.Physics-migration.md](ACE.Physics-migration.md), if nobody needs them.

## Later

- [ ] Retail's help window (F1 and the Help button): show the topic pages of the player's `helpcontent` folder, with their Contents and Index tabs, in a window of our own. Needs a small renderer for their `.ksml` format. [OPEN-DIVERGENCES.md](OPEN-DIVERGENCES.md) row 41.

## Performance

- Every step of the character's version rebuilds the whole sheet, all packs, the shortcuts and the sorted spellbook, and any creature appearing or leaving rebuilds the inventory and spellbook. Not measured. Separate versions per part, a container index in `ObjectTable` and one enchantment snapshot per sheet would cut it.

- Renderer and mod host, left from the code review: avoidable per-frame work (a `glGetError` loop per texture upload, a matrix inverse per vertex), a landscape slot map that only grows, textures and sound buffers never dropped, disposed mod handles kept until unload, `ReloadAll` restarting mods that ask for a client restart, two clients overwriting each other's mod settings, and a physics script that calls itself at once never ending (custom dats only).

## Next

1. Try movement against an ACE server: fights that the character has to walk to.
2. Headless client `Mag-ACClient-cli`, for load tests and scripted characters. Plan: [Mag-ACClient-cli.md](Mag-ACClient-cli.md).
3. Terminal client `Mag-ACClient-tui`, for one character. Plan: [Mag-ACClient-tui.md](Mag-ACClient-tui.md).

## ACE.Networking: connect and log in

- [x] Document how often an idle retail client sends EchoRequest, TimeSync and Flow (in the ACE.Networking plan).
- [x] Packet and flag definitions: `PacketHeaderFlags`, `GameMessageOpcode`, `GameEventType` and friends (in `ACE.Networking/Common`).
- [x] Packet header read/write and checksum (Hash32, with the ISAAC-encrypted checksum when the flag is set).
- [x] Fragment splitting and reassembly for messages larger than one packet.
- [x] Login handshake: LoginRequest → ConnectRequest (server sends cookie and ISAAC seeds) → ConnectResponse.
- [x] Sequence numbers, acks, resending lost packets, time sync and echo.
- [x] Clean disconnect and timeout handling.
- [x] Milestone: log in to an ACE server and read the character list. A throwaway runner did it; the app itself doesn't yet.
- [x] Carry the client side into ACE, and move the clients onto the library written there (2026-12-15).
- [x] Handle the server's messages where they arrive, through the library's handler rather than its channel (2026-12-17).
- [x] Run the CLI on the rewritten library against an ACE server: 300 sessions in the world, each running the load test (2026-12-19).
- [ ] Run the terminal client on the rewritten library against an ACE server.
- [ ] The gaps listed under "Not done yet" in [ACE.Networking.md](ACE.Networking.md#client-code).

## Headless client: Mag-ACClient-cli

- [x] Document `acclient.exe`'s command-line arguments (in the plan).
- [x] Milestone 1: arguments and config, named loggers, one session into the world, the command input.
- [x] Milestone 2: many idle sessions from an accounts file, started a set time apart, logging in again when dropped.
- [x] Run it against an ACE server: a hundred sessions, with memory and CPU measured, and logging in again after a drop (2026-12-01).
- [ ] A run long enough to show whether memory settles, and more than 300 sessions once characters can move apart.
- [ ] Spend less on each object a session sees when the dat files are loaded: 11 KB for a character in view, against 2.3 KB without the files, and ten times the CPU ([measured](Mag-ACClient-cli.md#milestones)). Most of it is the bodies and their parts.
- [ ] `Net.ComputeUniquePort`, and a published Native AOT build: `serilog.json` is read by reflection, which trimming may break.
- [x] Milestone 3: Lua scripts, with `/script` and `/scripts`. What a script can do is in [the scripting guide](../site/scripting/index.md).
- [x] Scripts: a command delay, timers, name patterns, equip and dequip, melee attacks; `scripts/loadtest.lua`.
- [x] Movement, for scripts and when the server moves the character to its target, on ACE's physics library: [ACE.Physics.md](ACE.Physics.md).
- [ ] Let the load test attack further off than 4 m, once the server's moves have been tried.
- [x] Scripts: facing an object, going to one and following one, straight at it (`movement.face`, `go_to`, `follow`).
- [x] Scripts: a way around what is between the character and an object (`path` of `go_to` and `follow`).
- [x] Scripts: ways indoors, up ramps and over other floors; near an object with a wall between isn't there.
- [x] Scripts: a way goes through a closed door, which the character opens.
- [x] Scripts: going to a place, by a position or the map's coordinates.
- [x] Scripts: portals and recalls (`travel.portal`, `travel.recall`), a `teleport` event, and `hunt.lua` trips by them and back from a death. Run against an ACE server (2026-12-24).
- [x] Scripts: values kept from run to run (`saved`), and the scripts of one CLI working together (`team`). Run against an ACE server (2026-12-25).
- [x] Scripts: a weapon in each hand, outfits (`inventory.outfit`, `wear`), and `unlock` for doors and chests, also on the way (`unlock` of `go_to`). Run against an ACE server (2026-12-25).
- [x] Scripts: crafting and tinkering (`craft`), by the chance the server says. Run against an ACE server (2026-12-25).
- [x] Scripts: the best spell of a kind, its chance and range, components, and what a spell did (`magic`), and a mage in `hunt.lua`. Run against an ACE server (2026-12-25).
- [x] Scripts: back to the character's own corpse (`corpse.recover`), letting others loot it (`corpse.permit`), and changing the character's options. Run against an ACE server (2026-12-25).
- [x] Scripts: reading books (`book.read`), contracts (`contract.list`, `contract.abandon`), and the quests that can be done again (`quest.list`). Books and contracts run against an ACE server (2026-12-25).
- [ ] Run `quest.list` against an ACE server that has `quest_info_enabled` on.
- [x] Scripts: a way planned over the whole map, with portals and recalls (`travel.to`). Run against an ACE server (2026-12-25).
- [x] Scripts: recall spells and items on such a way (`travel.recalls`). Run against an ACE server (2026-12-25).
- [x] Scripts: attacks that hold the character's ground, with chasing as an option, and peace mode when idle.
- [x] Scripts: sitting, crouching and lying down, and resting until recovered (`rest`, `character.posture`). Run against an ACE server (2026-12-25).
- [x] Scripts: `use`, alone or on a target.
- [x] Scripts: `death` and `trade` events, `trade.accept()`, a `confirmation` handler that can leave a question, and four of Mag-Tools' macros in `scripts/macros/`. `scripts/loadtest.lua` loads `AutoRecharge.lua` for its mana.
- [x] Run the macros against an ACE server (2026-12-24, 2026-12-25).
- [x] Scripts: `give` and `cast`.
- [x] Run `give` and `cast` against an ACE server (2026-12-24).
- [x] Run against an ACE server: `give` of part of a stack and to a player, `follow`, a fellowship and an allegiance of three, a chase (2026-12-25).
- [x] Scripts: corpses and chests, the `kill` event, the most each vital can be, enchantments and their time left, and `scripts/hunting/hunt.lua`.
- [x] Run against an ACE server: looting a corpse and a chest, `character.time_left`, and `scripts/hunting/hunt.lua` (2026-12-24).
- [ ] Run against an ACE server: a corpse the character may not loot.
- [x] Scripts: vendors (`vendor.open`, `buy`, `sell`), several handlers for an event, and a trip to sell and restock in `scripts/hunting/hunt.lua`.
- [x] Run against an ACE server: a vendor, a long `go_to` to a place, and `hunt.lua`'s trip.
- [x] Scripts: missile attacks, and putting on ammunition.
- [x] Run against an ACE server: missile attacks, and `hunt.lua` with a bow (2026-12-24).
- [x] Scripts: fellowships, and the rest of trading (opening a trade, offering, declining, closing), each from the retail client.
- [ ] Show the lines for a death and a kill as chat, as the retail client does (`VictimNotification`, `KillerNotification`).
- [x] Read the character's options from its description, for the repeat-attacks option among others.
- [x] Scripts: events for what appears and leaves, hits, and the character's own changes. Run against an ACE server (2026-12-25).
- [x] Scripts: rules for loot (`loot.rules`, `loot.check`), and an item's damage, bonuses and armor from `appraise`. `hunt.lua` goes by them. Run against an ACE server (2026-12-25).
- [x] Scripts: events for hits, misses, what moves, changes, opens or is selected, and the character's properties, and what goes with them (`world.select`, `character.property`, `server.*`). Run against an ACE server (2026-12-25).
- [x] Scripts: files (`file.*`), and Virindi Tank's loot profiles (`loot.load`). Run against an ACE server (2026-12-25).
- [x] Scripts: starting at the character list, and going through the account's characters (`account.*`). Run against an ACE server (2026-12-25).
- [x] Scripts: competing actions are refused, as by the retail client and the server ("You're too busy!"). Run against an ACE server (2026-12-26).
- [ ] Scripts: a buff bot in `scripts/`, which casts the buffs that a player asks for in a tell, and says what it can cast.
- [ ] Scripts: a trade bot, which trades what it has at prices from a list, and turns down any other offer.
- [ ] Scripts: a portal bot, which summons the portal that a player asks for in a tell. It says where its ties lead.
- [ ] Scripts: check a loot profile's color rules against Virindi Tank itself.
- [ ] Publish with Native AOT and run a script in it. The VM has no `clang`, which the publish needs.
- [ ] Milestone 5 in the plan: the remaining commands.

## Terminal client: Mag-ACClient-tui

- [x] The terminal layer: our own, with the windows set by `tui.json`.
- [x] Milestones 1–5 in the plan, as far as Core goes: selection, the eight windows, chat and typed lines, dialog boxes, appraisal.
- [x] Run it on Windows.
- [ ] The mouse, colors in `tui.json`, a filter for the nearby list, and keys to wield an item or move it between packs.
- [x] Scripting, with the CLI: `--script`, and `/script` on the input line.
- [ ] `/mt` lines on the input line, over the script functions.
- [ ] RynthSuite's plugins, without their windows: see [RynthSuite](#rynthsuite).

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
- [x] Run a teleport, and a character create and delete, against ACE.
- [ ] Milestone: enter the world and print the objects around the player. `GameClient.Objects` has them; the app doesn't print them yet.

## World state

- [x] Object model: track objects by GUID from create, delete and position update messages (`ObjectTable`).
- [x] Object model: follow pickups, who holds each item, and stack sizes.
- [x] Object model: follow parenting, state, motion and appearance, and take a re-description part by part as retail does.
- [x] Object model: forget objects that leave view, 25 s after, as retail does.
- [ ] Object model: velocity and other property changes.
- [x] Player state: properties, attributes, skills and vitals, kept up to date (`CharacterState`).
- [x] Player state: spells and enchantments, kept up to date.
- [x] Player state: the most each vital can be (`MaximumVitals`, with the dats), and how long an enchantment has left.
- [x] Player state: attributes and skills with enchantments applied (`SkillRules`).
- [x] Position and movement updates, when there are dat files (`CharacterWorld`).
- [x] Chat: read and write every chat message (`ChatMessage`, `Chat`).
- [x] Chat: the retail client's command words, and the commands that send something (`Chat.Submit`).
- [ ] Chat: the other 52 command words, and the poses the retail client takes out of speech (they need the dats).

## Client actions

- [x] Movement: send position and motion updates, and jumps (`GameClient.Motion`).
- [ ] Movement: keys for it in the terminal client.
- [x] Items: put in a pack, pick up, wield and drop, one request at a time (`GameClient.Inventory`).
- [x] Appraise an object (`GameClient.AppraiseAsync`).
- [x] Items: use, alone or on a target (`GameClient.ItemUse`).
- [x] Containers: open a corpse or a chest, take from it and close it (`GameClient.Container`).
- [x] Locks: keys and lockpicks on doors and chests (`GameClient.Locks`).
- [x] Scripts: the character's house: its chests and hooks, its rent and its guests (`house.*`). Run against an ACE server (2026-12-25).
- [x] Vendors: open a shop, buy and sell (`GameClient.Shop`).
- [x] Use: the retail client's use that skips the double-click's rules (for a wielded caster).
- [x] Item moves: the retail client's refusals for something offered in a trade, in mid air, and while an attack is beginning.
- [x] Items: give, the whole stack or part of it (`Inventory.GiveAsync`).
- [x] Items: split stacks, merge two, drop and sell part of one (`Inventory.SplitAsync`, `MergeAsync`, `DropAsync`, `Shop.SellPartAsync`).
- [x] Items: put on jewelry and shields (`Inventory.EquipAsync`).
- [x] Items: salvage (`GameClient.Salvaging`).
- [x] Character: raise attributes, vitals and skills, train skills (`GameClient.Advancement`), and skills with the enchantments on them (`SkillRules`).
- [x] Allegiances: swear, break with the patron or a vassal, and list the members (`GameClient.Allegiance`).
- [x] Running an allegiance: its name, message, officers, lock, bans and chat room (`GameClient.AllegianceCommands`), and the friends list, squelches and titles (`Friends`, `Squelches`, `Titles`). Run against an ACE server (2026-12-25).
- [ ] The retail client's typed commands for these (`@allegiance`, `@friends`, `@squelch`, `@filter`) in the TUI's input line and `chat.send`.
- [x] Combat: melee and missile attacks (`GameClient.Combat`).
- [x] Combat: before a melee attack, stop the character and wait until it is ready and the power bar has filled, as the retail client does and as our missile attacks do.
- [x] Spellcasting (`GameClient.Spellcasting`).
- [x] The spells a wand casts when it is used.

## RynthSuite

[RynthSuite](https://github.com/tombohar/RynthSuite) (MIT) has plugins for fighting, buffing, looting, navigation and maps. They run in [RynthCore](https://aelrynth.com/git/rynth/RynthCore) (MIT), which has RynthHost for clients other than the retail one: a program of its own that a client connects to on the same computer, over a protocol called RynthLink. Read in its source, not tried. RynthHost is experimental, and runs on 64-bit Windows only.

- [ ] Core: speak RynthLink, once for all clients. `RynthLinkClient.cs` in RynthCore is the client's side, and needs nothing but .NET.
  - To RynthHost: every message from the server, where the character is, the server's time, the actions and the selection of the player, and the typed lines that are its plugins'.
  - From it: actions to send, movement keys, a selection, and lines for the chat. An action goes through Core's own calls, so it is refused while the character is busy (`ActionStatus.Busy`), and nothing that retail wouldn't send goes out.
- [ ] Terminal client: connect to it, with the plugins' commands on the input line (`/ra start`) and their lines in the chat. Leaving out the capability `ui` leaves out the windows.
- [ ] Graphical client: the same, and then the plugins' windows (`ui`, drawn by RynthHost and sent as triangles) and what they draw in the world (`draw3d`).

## Rendering and UI

- [x] Choose a rendering stack: Silk.NET for the window and input, and OpenGL kept to what OpenGL ES 3.0 has.
- [x] The graphical client's first screens, in its own design: logging in, the character list, character creation and deleting a character.
- [x] Enter the world from the character list, and leave it with retail's key, Shift+Escape. The world is a plain view: the ground by the dat files' heights in flat colors, a post for each object, and its name.
- [x] The console: what the character hears, and a line to type that follows retail's chat entry (its keys, its 100 lines of history) and takes no command retail doesn't have.
- [ ] Try the world in the real window and against a live server. Its keys (Enter, Tab, Shift+Escape, pasting, a held key) have only been pressed by tests.
- [ ] Move the character and the camera: the world has no controls yet.
- [ ] The server's questions (`CharacterConfirmationRequest`) have no window in the graphical client and go unanswered. A popup's text goes to the console.
- [ ] The console: selecting and copying text, and the retail commands `Chat.Submit` doesn't do yet.
- [ ] Enter the world at once as a character just made, as retail does. The client goes back to the list.
- [ ] Draw the character on the looks page, which now chooses the face and hair by number.
- [ ] A way for its player to run a script, with Core's `Script` as in the other clients: also at the character list, and in a team. Now only the live bridge starts one.
- [ ] Its mods act through the same rule for competing actions as scripts. Now they call Core directly.
- [ ] Restore a deleted character: retail's list has it (`0xF7D9`), and Core has no call for it yet.
- [ ] The first screens' text field: a caret that moves, as the console's line has.
- [ ] Try the graphical client on a scaled display (Windows at 125% or more, or two pixels to a unit). The window takes the display's scale for its fonts, its layout and its first size; that is written and has only been seen in a test's picture.
- [ ] Texture decoding to raw pixels, without `System.Drawing`, so the graphical client runs on Linux, and possibly web and mobile. Keep the `Bitmap` export for ACE's tools; make the change in ACE.
- [ ] Buildings, scenery, and the insides of buildings and dungeons from `client_cell_1.dat`. Indoors the world view shows only the objects.
- [ ] Models and animations from `client_portal.dat`.
- [ ] UI: character info, inventory.
