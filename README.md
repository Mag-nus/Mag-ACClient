# Mag-ACClient

A client for Asheron's Call, written in C#, for connecting to [ACEmulator (ACE)](https://github.com/ACEmulator/ACE) servers.

It reuses ACE's shared libraries for the parts a client and server have in common: reading the game's `.dat` files, the game's data types and enums, and the ISAAC cipher used for packet checksums.

> **Status:** early. The solution builds, but the client doesn't do anything yet. Pending work is tracked in [docs/TODO.md](docs/TODO.md).

## Design principle

The retail client defines what Mag-ACClient does: which messages it sends, in what order, how often, and how they're formatted. The reference is [acclient-AI-RE](https://github.com/Mag-nus/acclient-AI-RE), reverse-engineering notes on the retail `acclient.exe`. ACE's libraries do the work. Where ACE's server code and retail disagree about client behavior, retail wins.

What goes over the wire must match retail. Internal code may differ.

When the work turns up a discrepancy or bug in ACE's code, we fix it in ACE too. See [docs/ACE-ISSUES.md](docs/ACE-ISSUES.md).

## Platforms

There are three clients, all cross-platform:

- **Mag-ACClient-cli**, built first: headless, for load tests and scripted characters, with many accounts, characters and scripts at once. Linux and Windows.
- **Mag-ACClient-tui**: a full-screen terminal client for one account and one character. Linux and Windows.
- **Mag-ACClient**, the graphical client, later: one account and one character. Linux and Windows, and possibly web and mobile.

So shared code can't use Windows-only APIs such as `System.Drawing` (see [Platform notes](#platform-notes)). Web and mobile also need trim-safe code. Browsers can't send raw UDP, so a web client would need a relay to reach a server.

## Repository layout

| Path | Contents |
|---|---|
| `Source/` | The projects, and a solution file for each client: `Mag-ACClient-cli.slnx`, `Mag-ACClient-tui.slnx` and `Mag-ACClient.slnx` |
| `Source/Mag-ACClient-cli/` | The headless client: one session or many, logged in and kept in the world, each running a Lua script if given one. Its log is set up in `serilog.json`. |
| `Source/Mag-ACClient-cli.Tests/` | Tests for it, which use the network tests' helpers |
| `Source/Mag-ACClient-tui/` | The terminal client: character selection, and the world in eight windows that `tui.json` arranges. It runs a Lua script too. |
| `Source/Mag-ACClient-tui.Tests/` | Tests for it, which use the network tests' helpers |
| `Source/Mag-ACClient/` | The graphical client, to come. A placeholder so far. |
| `scripts/` | Lua scripts: four of Mag-Tools' macros in `macros/`, and scripts for trying a server or a build in `testing/`. `docs/Scripting.md` lists what a script can do. |
| `loadtest.lua` | The load test's script: sets a character up, sends it to the hunting ground and fights what comes near. It loads `scripts/macros/AutoRecharge.lua`. |
| `Source/ACE.Common/` | From ACE: ISAAC and Hash32 for packet checksums, logging, shared helpers |
| `Source/ACE.DatLoader/` | From ACE: reads `client_portal.dat`, `client_cell_1.dat` and `client_local_English.dat` |
| `Source/ACE.Entity/` | From ACE: game enums, positions, object appearance (`ObjDesc`) and other shared types |
| `Source/ACE.Networking/` | The network protocol. `Common/` is from ACE; `Client/` is the client side, written here. |
| `Source/ACE.Networking.Tests/` | Tests for the client side, including runs over retail packet captures |
| `Source/Mag-ACClient.Core/` | Client logic that isn't the protocol: `GameClient`, the objects it knows, its character's state, chat, item requests, and the Lua script engine. Shared by the three clients. |
| `Source/Mag-ACClient.Core.Tests/` | Tests for it, which use the network tests' helpers |
| `Dats/` | Your copy of the game's `.dat` files. Not included, and ignored by git. |
| `docs/` | [TODO list](docs/TODO.md), [ACE.Networking plan](docs/ACE.Networking.md) and [migration plan](docs/ACE.Networking-migration.md), [CLI client plan](docs/Mag-ACClient-cli.md), [script reference](docs/Scripting.md), [TUI client plan](docs/Mag-ACClient-tui.md), [ACE issues](docs/ACE-ISSUES.md), [client and server differences](docs/CLIENT-VS-SERVER.md), [references](docs/REFERENCES.md) to other AC clients |
| `tools/` | `acpcap.py`: summarizes AC transport behavior (flags, checksums, cadence, header values) in packet captures. Python 3, standard library only. |

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- The Asheron's Call `.dat` files from your own copy of the game, placed in `Dats/`. They're large and copyrighted, so they are never committed.
- An ACE server to connect to, once networking is in place.

## Building and running

From the repository root:

```sh
dotnet build Source/Mag-ACClient-cli.slnx
dotnet run --project Source/Mag-ACClient-cli
```

Or open `Source/Mag-ACClient-cli.slnx` in Visual Studio. The terminal and graphical clients have their own solutions, `Source/Mag-ACClient-tui.slnx` and `Source/Mag-ACClient.slnx`.

## Platform notes

The solution builds on both Windows and Linux. Texture decoding in `ACE.DatLoader` (`FileTypes/Texture.cs`) uses `System.Drawing`, which modern .NET supports only on Windows, so texture export will fail at runtime on other platforms.

## Credits and license

The libraries under `Source/ACE.*` come from [ACEmulator](https://github.com/ACEmulator/ACE), by the ACEmulator team and contributors.

Mag-ACClient is licensed under the GNU Affero General Public License v3.0, the same license as ACE. See [LICENSE](LICENSE).
