# TODO

Pending work for Mag-ACClient, roughly in the order it needs to happen. Check items off as they land, and add new ones under the section they belong to.

## Housekeeping

- [x] Decide the project license: AGPL-3.0, matching the ACE code under `Source/ACE.*`.
- [ ] Add a `.gitattributes` to normalize line endings. The working tree on the Windows host is CRLF, the repo stores LF, and git on Linux shows every file as modified.
- [ ] Decide whether to also ignore `*.dat` everywhere, not just in `Dats/`.
- [ ] Remove server-only code from `ACE.Common` that the client doesn't need (MySQL and database config, server config).
- [ ] Load the `.dat` files from `Dats/` (or a configured path) at startup using `DatManager`.

## Next

1. `ACE.Networking` library, derived from ACE.Server's `Network/` code. Plan: [ACE.Networking.md](ACE.Networking.md).
2. Headless client `Mag-ACClient-cli`, taking the same command-line arguments as `acclient.exe`.

## ACE.Networking: connect and log in

ACE.Server's network code is written from the server's side: `PacketHeaderOptional` only parses client-sent fields, and `NetworkSession` mixes acks and resends with server session logic.

- [ ] Packet and flag definitions: `PacketHeaderFlags`, `GameMessageOpcode`, `GameEventType` and friends. These aren't in `ACE.Entity`.
- [ ] Packet header read/write and checksum (Hash32, with the ISAAC-encrypted checksum when the flag is set).
- [ ] Fragment splitting and reassembly for messages larger than one packet.
- [ ] Login handshake: LoginRequest → ConnectRequest (server sends cookie and ISAAC seeds) → ConnectResponse.
- [ ] Sequence numbers, acks, resending lost packets, time sync and echo.
- [ ] Clean disconnect and timeout handling.
- [ ] Milestone: log in to a local ACE server and print the character list.

## Headless client: Mag-ACClient-cli

- [ ] Document `acclient.exe`'s command-line arguments.
- [ ] New console project producing `Mag-ACClient-cli`, parsing those arguments.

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
- [ ] Texture decoding that works without `System.Drawing` on Linux and macOS.
- [ ] Terrain and buildings from `client_cell_1.dat`.
- [ ] Models and animations from `client_portal.dat`.
- [ ] UI: chat, character info, inventory.
