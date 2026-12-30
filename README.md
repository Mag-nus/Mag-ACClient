# Mag-ACClient

A client for Asheron's Call, written in C#, for connecting to [ACEmulator (ACE)](https://github.com/ACEmulator/ACE) servers.

**The site: <https://mag-nus.github.io/Mag-ACClient/>** has how to get started, a page for each client, and the scripting guide.

It reuses ACE's shared libraries for the parts a client and server have in common: reading the game's `.dat` files, the game's data types and enums, the network protocol, and the physics that moves a character.

> **Status:** early. The headless and terminal clients log in, enter the world, chat, fight, move and run scripts. Of movement, going to an object has been tried against a live server, and little else. The graphical client plays one character with the retail client's screens, world and sound, drawn from the game's `.dat` files. It has been compared with the retail client side by side on an ACE server; what differs on purpose is in [docs/INTENDED-DEVIATIONS.md](docs/INTENDED-DEVIATIONS.md). Pending work is tracked in [docs/TODO.md](docs/TODO.md).

## Design principle

The retail client defines what Mag-ACClient does: which messages it sends, in what order, how often, and how they're formatted. The reference is [acclient-AI-RE](https://github.com/Mag-nus/acclient-AI-RE), reverse-engineering notes on the retail `acclient.exe`. ACE's libraries do the work. Where ACE's server code and retail disagree about client behavior, retail wins.

What goes over the wire must match retail. Internal code may differ.

When the work turns up a discrepancy or bug in ACE's code, we fix it in ACE too. See [docs/ACE-ISSUES.md](docs/ACE-ISSUES.md).

## Platforms

There are three clients, all cross-platform:

- **Mag-ACClient-cli**, built first: headless, for load tests and scripted characters, with many accounts, characters and scripts at once. Linux and Windows.
- **Mag-ACClient-tui**: a full-screen terminal client for one account and one character. Linux and Windows.
- **Mag-ACClient**, the graphical client: one account and one character. Written for Linux and Windows, tried on Windows so far, and possibly web and mobile later.

So shared code can't use Windows-only APIs such as `System.Drawing` (see [Platform notes](#platform-notes)). Web and mobile also need trim-safe code. Browsers can't send raw UDP, so a web client would need a relay to reach a server.

## Repository layout

| Path | Contents |
|---|---|
| `Source/` | The projects, and a solution file for each client: `Mag-ACClient-cli.slnx`, `Mag-ACClient-tui.slnx` and `Mag-ACClient.slnx` |
| `Source/Mag-ACClient-cli/` | The headless client: one session or many, logged in and kept in the world, each running a Lua script if given one. Its log is set up in `serilog.json`. |
| `Source/Mag-ACClient-cli.Tests/` | Tests for it, which use the Core tests' helpers |
| `Source/Mag-ACClient-tui/` | The terminal client: character selection, and the world in eight windows that `tui.json` arranges. It runs a Lua script too. |
| `Source/Mag-ACClient-tui.Tests/` | Tests for it, which use the Core tests' helpers |
| `Source/Mag-ACClient/` | The graphical client, on Silk.NET and OpenGL, made to look and play as the retail client does. Its parts are in `Mag-ACClient.UI`, `.Render`, `.Assets`, `.Audio` and `.Physics`, and mods in `Mods/`. |
| `Source/Mag-ACClient.UI.Tests/` and others | Tests for the graphical client's parts, `.Assets.Tests`, `.Audio.Tests`, `.Physics.Tests` and `.Mods.Tests` |
| `scripts/` | Lua scripts: four of Mag-Tools' macros in `macros/`, a sample hunting script in `hunting/`, and scripts for trying a server or a build in `testing/`. [The scripting guide](site/scripting/index.md) lists what a script can do. |
| `scripts/loadtest.lua` | The load test's script: sets a character up, sends it to the hunting ground and fights what comes near. It loads `scripts/macros/AutoRecharge.lua`. |
| `Source/ACE.Common/` | From ACE: ISAAC and Hash32 for packet checksums, logging, shared helpers |
| `Source/ACE.DatLoader/` | From ACE: reads `client_portal.dat`, `client_cell_1.dat` and `client_local_English.dat` |
| `Source/ACE.DatLoader.Tests/` | From ACE: tests for it. It is in none of the solutions. |
| `Source/ACE.Entity/` | From ACE: game enums, positions, object appearance (`ObjDesc`) and other shared types |
| `Source/ACE.Networking/` | From ACE: the network protocol, for a client and a server, with a definition for each message |
| `Source/ACE.Networking.Tests/` | From ACE: tests for it, including runs over retail packet captures |
| `Source/ACE.Physics/` | From ACE: the retail client's physics, which moves the character. `Source/ACE.Physics.Tests/` has no tests yet, in ACE either. |
| `Source/Mag-ACClient.Core/` | What the three clients share: `GameClient`, the session, the objects it knows, its character's state and movement, chat, item requests, and the Lua script engine |
| `Source/Mag-ACClient.Core.Tests/` | Tests for it, including runs over retail packet captures |
| `site/` | The source of [the site](https://mag-nus.github.io/Mag-ACClient/), the guide for users: getting started, each client, and scripting. `.github/workflows/site.yml` publishes it with GitHub Pages when a change to it reaches `main`. |
| `docs/` | For working on the code: [TODO list](docs/TODO.md), [networking](docs/ACE.Networking.md), [movement](docs/ACE.Physics.md), [CLI client plan](docs/Mag-ACClient-cli.md), [script engine](docs/Scripting.md), [TUI client plan](docs/Mag-ACClient-tui.md), [how the graphical client differs](docs/GRAPHICAL-CLIENT-DIFFERENCES.md) from the other two, and from retail ([on purpose](docs/INTENDED-DEVIATIONS.md), [not settled](docs/OPEN-DIVERGENCES.md), [looked into and dropped](docs/CHECKED-DIVERGENCES.md), [retail's own bugs](docs/RETAIL-BUGS.md)), [ACE issues](docs/ACE-ISSUES.md), [client and server differences](docs/CLIENT-VS-SERVER.md), [references](docs/REFERENCES.md) to other AC clients |
| `tools/` | `acpcap.py`: summarizes AC transport behavior (flags, checksums, cadence, header values) in packet captures. `portals.py`: makes the list of portals. `site-artwork.py` and `terminal-picture.py`: draw the site's artwork and the pictures of the clients. `ac_re.py`: looks up functions in the retail decompilation. `compare_live.py`: compares the graphical client with a running retail client, screen by screen. Python 3, standard library only, but for `compare_live.py`, which needs Pillow and NumPy. |

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- For a character that moves or casts spells: `client_portal.dat` and `client_cell_1.dat` from your own copy of the game, beside the built program, in a `Dats` folder there, or wherever `--dats` says. They're large and copyrighted, so they are never committed. Without them a character stands where the server puts it, and casts nothing.
- For the graphical client: those two, `client_local_English.dat` and `client_highres.dat`, in a `Dats` folder in the current folder, or wherever `--dats` says.
- An ACE server to connect to.

## Building and running

From the repository root:

```sh
dotnet build Source/Mag-ACClient-cli.slnx
dotnet run --project Source/Mag-ACClient-cli
```

Or open `Source/Mag-ACClient-cli.slnx` in Visual Studio. The terminal and graphical clients have their own solutions, `Source/Mag-ACClient-tui.slnx` and `Source/Mag-ACClient.slnx`.

To build the programs for use:

```sh
git clone https://github.com/Mag-nus/Mag-ACClient.git
cd Mag-ACClient
dotnet build -c Release Source/Mag-ACClient-tui
dotnet build -c Release Source/Mag-ACClient-cli
```

They are then in `Source/Mag-ACClient-tui/bin/Release/net10.0` and `Source/Mag-ACClient-cli/bin/Release/net10.0`.

## Platform notes

The solution builds on both Windows and Linux. Texture decoding in `ACE.DatLoader` (`FileTypes/Texture.cs`) uses `System.Drawing`, which modern .NET supports only on Windows, so texture export will fail at runtime on other platforms.

## Credits and license

The libraries under `Source/ACE.*` come from [ACEmulator](https://github.com/ACEmulator/ACE), by the ACEmulator team and contributors. The list of portals in `Source/Mag-ACClient.Core/Routes` is taken from their [world database](https://github.com/ACEmulator/ACE-World-16PY-Patches).

Mag-ACClient is licensed under the GNU Affero General Public License v3.0, the same license as ACE. See [LICENSE](LICENSE).
