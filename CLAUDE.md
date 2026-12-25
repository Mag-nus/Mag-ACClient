# Mag-ACClient

An Asheron's Call client in C#, built on libraries copied from ACE (`Source/ACE.*`). The root `../CLAUDE.md` applies too. This file holds this repo's additions.

## Three clients

They share `Source/Mag-ACClient.Core`. What they send is the same in each.

- `Mag-ACClient-cli`: headless, for load tests and scripted characters. Many accounts, characters and scripts at once.
- `Mag-ACClient-tui`: a full-screen terminal client. One account, one character.
- `Mag-ACClient`: the graphical client. One account, one character.

## Retail defines the client's behavior

- The retail client decides which messages the client sends, in what order, how often and in what format. ACE's libraries do the work.
- Reference: `../acclient-AI-RE`. Start at `2013-09 11.4186/docs/02-networking.md`; `acclient.c` is the decompilation.
- Source of truth for the wire: `../resources/Logs Unpacked/`, thousands of retail client/server captures (`.pcap`, 43 GB). Sample a few files; don't search the whole tree. `tools/acpcap.py` summarizes a capture's transport behavior.
- Look a behavior up there before implementing any send path, timer or format. If the notes don't cover it, derive it from the decompilation and say so. Don't fill the gap from ACE's server code: its values differ from retail's (ACE throttles NAKs to 1 s, retail to 0.6 s).
- What goes over the wire must match retail. Internal code may differ.
- Cite the retail source in a short comment: `// retail: ClientNet::LogonUseTime`.

## ACE discrepancies

- Log each discrepancy from retail, or bug, found in ACE's code in `docs/ACE-ISSUES.md`, following its process. It's a findings doc: open entries only.
- Fix it in this repo's copy. The ACE fix is made from a session in `../ACE`; sessions here treat `../ACE` as read-only.

## Code from ACE

- Keep it close to ACE, so fixes move easily between the two: ACE's file and member names, four-space indentation.

## C#

- Follow `.editorconfig`, which is ACE's: block-bodied methods, `var` for locals, usings outside the namespace.
- `Nullable` and `ImplicitUsings` are disabled in every project.
- One top-level type per file. Small private helper types can stay nested in the class that uses them.
- `using` groups: `System*`, then third-party and `Microsoft*`, then every `ACE.*` namespace together, whichever library it comes from.
- Every file has `using System;`, whether or not it needs it yet.
- Comments: one sentence per line, wrapped at 150 columns.
- `Source/ACE.Networking` and `Source/ACE.Physics` are written in ACE, for both a server and a client, and copied here whole. Change them only to fix something logged in `docs/ACE-ISSUES.md`. A new copy overwrites those fixes too: put back each one that ACE doesn't have yet, and run `Mag-ACClient.Core.Tests`, which fails without them.
- The server's messages are handled on the thread that receives them, with the connection locked. Send only through `ClientSession`, and never wait in a handler: `docs/ACE.Networking.md`, under "Client code", says why.
- Client code goes in `Source/Mag-ACClient.Core/` (namespace `Mag_ACClient.Core`): the session in `Networking/`, what moves the character in `Movement/`.

## The graphical client

- What a screen shows of the game (heritages, skills, towns, costs) is read from the dat files at run time. None of it is kept in the repo.
- A screen draws into a `DrawList`, and `World/` builds the world's view as a `WorldFrame`. Neither calls OpenGL, so both run in a test. Only `Rendering/GlRenderer`, `Rendering/WorldRenderer` and `ClientWindow` touch the graphics card, on the thread that owns the context.
- The renderer keeps to what OpenGL ES 3.0 has.
- A screen is laid out in units, not pixels. `ClientWindow.PixelsPerUnit` is the display's scale, and the fonts are drawn at that many pixels, so nothing is stretched.
- Rules a screen enforces (credits, costs, the name's form, what the request carries) are retail's and live in `Source/Mag-ACClient.Core/Creation/`, for any client to use.
- The console takes no command retail doesn't have. A typed line goes to `Chat.Submit`, and nothing catches it first: no `/quit`, `/logout` or `/script` as the terminal client has.
- Keys are retail's: the dat's default keymap (`0x14000000`) says which action a key is, and the decompilation says what the action does.

## Docs

- `docs/TODO.md` tracks pending work. Check items off as they land.
- `docs/CLIENT-VS-SERVER.md` tracks where the client code has its own type for something ACE has too. Add a row when a new client type mirrors one of ACE's.
- How to call a library, and where it differs from retail: its own `README.md`, in `Source/ACE.DatLoader`, `Source/ACE.Networking` and `Source/ACE.Physics`. Read it before changing how the clients use that library. Where its example and retail differ, retail decides.
- Retail's behavior and what the clients do with the libraries: `docs/ACE.Networking.md`, `docs/ACE.Physics.md`. Plans: `docs/Mag-ACClient-cli.md`, `docs/Mag-ACClient-tui.md`. Other AC clients: `docs/REFERENCES.md`.
- `docs/Scripting.md` lists every function and event a Lua script has. Change it with `Source/Mag-ACClient.Core/Scripting/ScriptLibrary.cs`.
- Scripts go in a folder of `scripts/` by what they are for: `macros/` for Mag-Tools' macros, `hunting/` for fighting and looting, `testing/` for trying a server or a build. Name a script for what it does, and start it with what it does, what it is for and how to run it. `MacroScriptTests` runs the macros, and `loadtest.lua`, which loads one; `HuntingScriptTests` runs `hunting/hunt.lua`, and `ScriptTeamTests` `testing/team.lua`.
- `../aclogview/aclogview/PacketHeaders.cs` has the layout of every optional packet header.

## Build

`dotnet build Source/Mag-ACClient-cli.slnx` for the headless client. `Source/Mag-ACClient-tui.slnx` and `Source/Mag-ACClient.slnx` are the terminal and graphical clients' solutions. Solution files go in `Source/`. All projects target net10.0.

Both solutions have one platform, x64, as ACE's does. The libraries build as Any CPU, and the apps and test projects as x64. In a `.slnx` a project is Any CPU unless it says otherwise, whatever platforms the solution lists. So each x64 project needs a `<Platform Project="x64" />` line in every solution it is in; without it the project is built as Any CPU.

`dotnet test Source/ACE.DatLoader.Tests`, `Source/ACE.Networking.Tests`, `Source/Mag-ACClient.Core.Tests`, `Source/Mag-ACClient-cli.Tests`, `Source/Mag-ACClient-tui.Tests` and `Source/Mag-ACClient.Tests`. The capture tests read `../resources/Logs Unpacked/` and are inconclusive without it. The movement tests also read `../resources/Dats/`. Run `Mag-ACClient.Core.Tests` with `-c Release`: its movement replays are all computation and take a quarter of the time.

To see the terminal client against a real server, set `MAG_ACCLIENT_LIVE_SERVER=<host:port>` and `MAG_ACCLIENT_LIVE_ACCOUNTS=<accounts file>` and run `LiveTests` in `Mag-ACClient-tui.Tests` with `--logger "console;verbosity=detailed"`. It uses the file's first account and prints the screen. Run it only when the user has said to connect.

The graphical client's tests run its screens with no window and read what they write. `ScreenPictureTests` also draws each with OpenGL, off-screen, and is inconclusive without a display. Set `MAG_ACCLIENT_PICTURES=<folder>` to keep a PNG of each, and look at them after changing a screen. `LiveTests` there makes a character on a real server and deletes that same one: it takes the two variables above, and `MAG_ACCLIENT_LIVE_ACCOUNT_LINE=<n>` to pick the account. Run it only when the user has said to connect.

To run the message readers, the object table, the trades, the fellowships, the allegiances, the recalls, the items, the appraisals, the locks, the raises, the melee attacks or the character's movement over every capture in a folder of that collection, set `ACE_CAPTURE_SWEEP=<folder>` (and `ACE_CAPTURE_SWEEP_LIMIT=<files>` to cap it). Do it after changing a reader, the table, the trade, the fellowship, `Allegiance`, `Travel`, `StackRules`, `Salvaging`, `AppraisedItem`, `Locks`, `WieldRules`, `Advancement`, `SkillRules`, `CombatRules`, `UseRules` or anything in `Movement/`. All of them take about 30 minutes for 120 captures. Run it from a copy of the test project's `bin` folder, beside a link to `resources`, if you want to build meanwhile.

`Mag-ACClient-cli.Tests` and `Mag-ACClient-tui.Tests` reference `Mag-ACClient.Core.Tests` for its helpers. Keep a helper that more than one of them uses in a file of its own in its `Helpers` folder.

If `dotnet test` aborts on the VM with a `NullReferenceException` in `GetTestHostPath`, Visual Studio on the host has built the test project into the same `bin` folder. Delete the `*.runtimeconfig.dev.json` files under that project's `bin` and run it again.
