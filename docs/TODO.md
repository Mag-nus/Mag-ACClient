# TODO

Pending work for Mag-ACClient, roughly in the order it needs to happen. Check items off as they land, and add new ones under the section they belong to.

## Housekeeping

- [x] Decide the project license: AGPL-3.0, matching the ACE code under `Source/ACE.*`.
- [ ] Add a `.gitattributes` to normalize line endings. The working tree on the Windows host is CRLF, the repo stores LF, and git on Linux shows every file as modified.
- [ ] Decide whether to also ignore `*.dat` everywhere, not just in `Dats/`.
- [ ] Work through [ACE-ISSUES.md](ACE-ISSUES.md).
- [ ] Remove server-only code from `ACE.Common` that the client doesn't need (MySQL and database config, server config).
- [ ] Load the `.dat` files from `Dats/` (or a configured path) at startup using `DatManager`. Register `CodePagesEncodingProvider` first; the portal dat needs code page 1252.
- [ ] ACE.DatLoader: read one file without loading the dat's whole directory, so the CLI can get iterations cheaply. The cell dat's directory costs about 85 MB. Make the change in ACE.
- [ ] ACE.DatLoader: replace the three `MethodBase.GetCurrentMethod()` logger lookups with `typeof(...)`. They're its only Native AOT warnings. ACE.Common and ACE.Entity have more; an AOT publish of the CLI will show which ones it reaches.

## Next

1. `ACE.Networking` library, built in ACE in three PRs. Plan: [ACE.Networking.md](ACE.Networking.md); PR sequence: [ACE.Networking-migration.md](ACE.Networking-migration.md).
2. Headless client `Mag-ACClient-cli`. Plan: [Mag-ACClient-cli.md](Mag-ACClient-cli.md).

## ACE.Networking: connect and log in

ACE.Server's network code is written from the server's side: `PacketHeaderOptional` only parses client-sent fields, and `NetworkSession` mixes acks and resends with server session logic.

- [x] Document how often an idle retail client sends EchoRequest, TimeSync and Flow (in the ACE.Networking plan).
- [ ] Packet and flag definitions: `PacketHeaderFlags`, `GameMessageOpcode`, `GameEventType` and friends. These aren't in `ACE.Entity`.
- [ ] Packet header read/write and checksum (Hash32, with the ISAAC-encrypted checksum when the flag is set).
- [ ] Fragment splitting and reassembly for messages larger than one packet.
- [ ] Login handshake: LoginRequest → ConnectRequest (server sends cookie and ISAAC seeds) → ConnectResponse.
- [ ] Sequence numbers, acks, resending lost packets, time sync and echo.
- [ ] Clean disconnect and timeout handling.
- [ ] Milestone: log in to a local ACE server and print the character list.

## Headless client: Mag-ACClient-cli

- [x] Document `acclient.exe`'s command-line arguments (in the plan).
- [ ] Milestones 1–6 in the plan.

## Entering the world

- [ ] Answer the server's DDD interrogation (dat version check).
- [ ] Character list, select a character, enter the world.
- [ ] Parse the messages the server sends right after entering: player create, object create and delete, player description.
- [ ] Milestone: enter the world and print the objects around the player.

## World state

- [ ] Object model: track objects by GUID and update them from create, update and delete messages.
- [ ] Player state: attributes, skills, vitals, inventory, spells.
- [ ] Position and movement updates.
- [ ] Chat: send and receive.

## Client actions

- [ ] Movement: send position and motion updates.
- [ ] Use items, pick up, drop, give.
- [ ] Combat and spellcasting.

## Rendering and UI

- [ ] Choose a rendering stack.
- [ ] Texture decoding to raw pixels, without `System.Drawing`, so the UI client runs on Linux, and possibly web and mobile. Keep the `Bitmap` export for ACE's tools; make the change in ACE.
- [ ] Terrain and buildings from `client_cell_1.dat`.
- [ ] Models and animations from `client_portal.dat`.
- [ ] UI: chat, character info, inventory.
