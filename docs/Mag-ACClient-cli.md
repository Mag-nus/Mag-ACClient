# Mag-ACClient-cli plan

A headless, command-line Asheron's Call client for load tests and unattended characters: many accounts, characters and scripts in one process. Built on `Mag-ACClient.Core` and [ACE.Networking](ACE.Networking.md).

It has no interface to play through. Playing from a terminal, with one account and one character, is [Mag-ACClient-tui](Mag-ACClient-tui.md); that plan has a table of how the three clients differ.

**Status:** planned. The project is a placeholder.

## Use cases

- **Client macros:** scripted characters, such as buff bots, chat relays and trade bots.
- **Load testing:** many clients in one process against one server.
- **Server dev tooling:** scripted scenarios that check server behavior, runnable in CI.

## Goals

- Behave like the retail client on the wire: the same messages, order, timing and format. [acclient-AI-RE](https://github.com/Mag-nus/acclient-AI-RE) is the reference, and ACE's libraries do the work. See [Retail behavior](#retail-behavior).
- Many accounts and characters at once, each with its own script.
- Low memory and CPU per session, so one process can run many sessions.
- Command line only. No graphics, sound, input devices or movement keys, and nothing typed while it runs.
- Runs on Linux and Windows.
- Same arguments and config files as `acclient.exe`. If the config files prove too restrictive, this may change.
- `acclient.exe`'s chat and slash commands, for scripts to use.
- Server prompts (character select, yes/no) answered by a script, or by a default.
- A scripting engine.

## Retail behavior

Source: `../acclient-AI-RE/2013-09 11.4186/docs/02-networking.md` §5 and §7. Transport-level behavior is in [ACE.Networking](ACE.Networking.md#retail-client-behavior).

- **World entry** in retail order. Retail gives up if the sequence doesn't finish within 110 s (`CPlayerSystem` watchdog).
  1. Client sends `CharacterEnterWorldRequest` (`0xF7C8`).
  2. Server sends `CharacterEnterWorldServerReady` (`0xF7DF`).
  3. Client sends `CharacterEnterWorld` (`0xF657`).
  4. Server sends `ServerName` (`0xF7E1`), then PlayerDescription (event `0x13`).
  5. Client sends `LoginComplete` (action `0xA1`).
     - Retail sends it when its portal-exit animation ends, which is 4 to 7 s after the world is ready (`CPlayerSystem::UseTime`), and only once the player's object and everything it carries exist (`CPlayerSystem::SendLoginCompleteNotification`; the rule is in [ACE.Networking.md](ACE.Networking.md#retail-client-behavior)). In one capture it came 8.4 s after PlayerDescription.
     - It is sent again after every later teleport.
- **Before the character list:** the server's dat check (`0xF7E5`) is answered with `0xF7E6` on queue 5: language 1, then the portal, language and cell files, each with every iteration from 1 up to its count. The server's end-of-check (`0xF7EA`) is repeated back.
- **Right after `CharacterEnterWorld`**, before PlayerDescription arrives, retail sends `AllegianceUpdateRequest` (action `0x1F`) as action 1. After PlayerDescription it sends a movement state (`0xF61C`), action `0x21E` and a second `AllegianceUpdateRequest`. `ClientSession` sends all four; the details are in [ACE.Networking.md](ACE.Networking.md#retail-client-behavior).
- **Game actions** are wrapped as follows and sent on queue 3. The sequence number counts up per action (`Proto_UI::GetNextUICounter`) and restarts on world entry.
  1. `0xF7B1`
  2. The sequence number.
  3. The action type and its arguments.
- **Messages sent without the wrapper:**
  - Queue 4: EnterWorldRequest, LogOffCharacter, CharacterCreate, CharacterDelete, EnterWorld.
  - Queue 2: ForceObjdesc, GetServerVersion, FriendsCommand, RestoreCharacter.
- **Turbine chat:** `0xF7DE`, then the payload length, then the payload, on queue 4.
  - Room IDs come from `SetTurbineChatChannels` (event `0x295`).
  - Tells, fellowship chat and local speech don't use Turbine chat.
- **Character list:** an allowed-slots value of −1 means 20.
- **Idle traffic:** the CLI never moves, so it should send exactly what a retail client standing still sends. The cadence is in the [ACE.Networking plan](ACE.Networking.md#retail-client-behavior).
- **Code comments** cite the retail source, e.g. `// retail: CPlayerSystem 110 s login watchdog`.

## Command-line arguments

Matches `acclient.exe` exactly. Source: `../acclient-AI-RE/2015-10 11.6096/docs/14-command-line-arguments.md`. Short forms were read from `gmClient::` and `Client::BuildCommandLineArgs` in the 2013 decompilation.

**Syntax:**
- Prefix `-` or `/`; `--` also works.
- Long names are case-insensitive. Short forms are a single character.
- Double quotes allow spaces in values.

| Long | Short | Value | CLI behavior |
|---|---|---|---|
| `account` | `a` | yes | Account name. `name:password` is accepted for GDLE-style launchers. |
| `vgpassword` | `v` | yes | Password; this is how ACE launchers pass it. |
| `host` | `h` | yes | Server host or IP. |
| `port` | `p` | yes | Server port; parsed with `strtol` base 0, so hex works. |
| `outport` | `q` | yes | Local UDP port. In multi-client mode, the first of a range. |
| `user` | `u` | yes | Character to play. Skips the character select prompt. |
| `create` | `r` | yes | Character to create or play. Comes later; needs CharGen data from portal.dat. |
| `prefs` | | yes | Preferences file path. |
| `language` | | yes | Selects `client_local_<language>.dat`. |
| `rodat` | | optional | Accepted. The CLI never writes dats. |
| `debug` | | yes | Bitfield, mapped to log categories. |
| `glsticket`, `glsticketdirect`, `zoneticket`, `migrationurl` | | | Accepted and ignored. GLS login is out of scope until a server needs it. |
| `usemem` | | no | Accepted and ignored; it does nothing in retail either. |

**CLI-only additions** use long names that don't collide with any of the above:
- `-script <file>`
- `-clients <n>`, `-accounts <file>`
- `-json`

## Configuration files

- **`UserPreferences.ini`** is read from next to the executable, section `[Default]`; `-prefs` overrides the path.
  - Only `Net_BindInterface`, `Net_ComputeUniquePort` and `Net_UserSpecifiedPort` apply. The rest are render, sound, input and display settings.
  - It's parsed by our own INI reader, not the Win32 profile API, so it works cross-platform.
  - **Never written.** Retail saves it on exit, but many sessions writing one file would conflict.
- **Not used:** `*.keymap` files (key bindings) and `UI-*.txt` files (window layouts).
- **Server-side settings:** most per-character settings, such as chat filters and character options, live on the server. They arrive in PlayerDescription, so no file is needed.

## Dat files

- **Iteration numbers:** read from each dat's iteration file (`0xFFFF0001`, not the header). The server's DDD check compares them.
- **Cost with ACE.DatLoader as it is:**
  - It finds a file only by loading the dat's whole directory first.
  - Opening all three dats took 1.75 s and added 100 MB of managed heap. Most of that is the cell dat's 805,348 entries; without the cell dat it was 0.33 s and 15 MB.
  - Measured once per process, on the VM, dats on the shared folder, warm file cache.
  - A single-file lookup would avoid this (see the TODO).
- **Host setup:** register `CodePagesEncodingProvider` before `DatManager.Initialize`, or opening the portal dat throws (it needs code page 1252).
- **Other data:** ACE.DatLoader loads 14 portal tables (spells, skills, XP and others) when it opens the dat. Anything else, such as string tables, is read when a feature needs it. All of it is cached for the process and shared by every session.
- **No graphics:** textures, models and terrain are never loaded.
- **Without dats:** the client reports configured iteration numbers and shows raw IDs instead of names.

## Chat and slash commands

These are in `Mag-ACClient.Core`. Here scripts use them; in the TUI they are typed.

**Done:** the messages, and `GameClient.Chat.Submit`, which takes a typed line as the retail client does. It has all 116 command words. Say, tell, reply, retell, emote, the channels, the chat rooms, afk, age, birth and the recalls send what retail sends. The other 52 words are recognized and not yet done, and the poses in speech need the dats. Details are in the [networking plan](ACE.Networking.md#retail-client-behavior) under "Typed lines and commands".

- **Command parsing matches acclient's `ClientCommunicationSystem`:**
  - The 116 command tokens and their aliases, listed in `../acclient-AI-RE/2013-09 11.4186/docs/08-client-core.md` §5.
  - The Turbine chat rooms registered in `StartupTurbineChatSystem`: `general`/`cg`, `trade`/`ct`, `lfg`/`clfg`, `roleplay`/`crp`, `society`/`soc`, `olthoi`/`o`.
- **Text without a prefix** is sent as `Talk` (say). Text starting with `@` goes to the server as chat, which is how ACE receives its commands.
  - First the retail client takes out anything between `*…*` or `<…>` that names a pose and sends the pose by itself, then trims the rest and sends it if any is left (`ClientCommunicationSystem::PublicChat`).
- **Sending:**

  | Messages | Commands |
  |---|---|
  | `Talk`, `Tell`, `Emote` | say, tells, emotes |
  | `ChatChannel` | fellowship, allegiance and patron channels |
  | `TurbineChat` | the chat rooms |
  | `SetAfkMode`, `AddFriend`, `ModifyCharacterSquelch` | afk, friends, squelch |
  | `QueryAge`, `QueryBirth` | age, birth |

- **Receiving:** `HearSpeech`, `HearRangedSpeech`, `EmoteText`, `SoulEmote`, the `Tell` and `ChannelBroadcast` events, `TurbineChat`, `ServerMessage` and `CommunicationTransientString`. Each carries its chat type.
- **Implementation order:**
  1. say, tell, reply and the chat rooms.
  2. Fellowship and allegiance channels, emote, afk.
  3. friends, squelch, age, birth, loc.
  4. Everything else.
- **Commands of our own:** `/quit` and `/logout`. Neither name is an acclient command.
- **An unknown command** is tried as a channel's name, and failing that goes to the server as speech, starting with `@` (`ClientCommunicationSystem::DoCommand`). So `/quit` and `/logout` have to be caught before the line reaches `Chat.Submit`.

## Prompts

The CLI never asks anyone. A script handler answers a prompt if it has one, and otherwise the default applies. The [TUI](Mag-ACClient-tui.md#scope) shows the same prompts on screen.

| Server sends | Question | Default | Reply |
|---|---|---|---|
| `CharacterList` | Which character | The one `-user` or the accounts file names; without one, exit with an error | `CharacterEnterWorldRequest` |
| `CharacterConfirmationRequest`: SwearAllegiance, AlterSkill, AlterAttribute, Fellowship, CraftInteraction, Augmentation, Yes_No | Yes or no | No | `ConfirmationResponse` |
| `CharacterError`, `PopupString` | None; it is logged | — | — |
| Trade, vendor, books | Later | — | — |

## Scripting

**Recommendation: Lua, using [Lua-CSharp](https://github.com/nuskey8/Lua-CSharp).**

- Lua is the usual language for game macros.
- It's pure C# with no IL generation, so it works with Native AOT.
- It supports async/await, so a script can wait for a server event without holding a thread. That matters with 1,000 sessions in one process.
- Each session gets its own Lua state.

| Engine | Language | Notes |
|---|---|---|
| **Lua-CSharp** | Lua 5.2 | Pure C#, AOT-safe, async. Pre-1.0 (0.5.8); needs .NET Standard 2.1 or later, which is fine for a net10 executable. |
| [Jint](https://github.com/sebastienros/jint) | JavaScript (ES2025) | Actively maintained (4.17), built-in limits on time, memory and statements. The strongest fallback, and the pick if you'd rather script in JavaScript or TypeScript. |
| [MoonSharp](https://www.nuget.org/packages/MoonSharp/) | Lua 5.2 | Last release 2.0.0 in 2017; allocates heavily. |
| [NLua](https://www.nuget.org/packages/NLua) | Lua 5.4 (native) | Native binaries for each platform; calls between Lua and C# are slow. |
| Roslyn C# scripting | C# | Heavy memory use and not AOT-compatible. |

**Risk:** Lua-CSharp is pre-1.0.
- The engine sits behind a small interface so Jint can replace it.
- Before committing, measure the memory of 1,000 Lua states against 1,000 Jint engines.

**API outline:**
- Events: `on_chat`, `on_tell`, `on_confirmation`, `on_character_list`, `on_login`, `on_disconnect`.
- Actions: `say`, `tell`, `channel`, `command("/...")`, `wait(ms)`, `wait_for(event)`, `logout`. Core can also move an item and appraise an object, for scripts that want them.
- Only safe standard libraries are opened; no `io` or `os` by default.

## Multi-client and efficiency

- **Many sessions per process:**
  - `-clients <n>` with one account, or `-accounts <file>` with one account, character and script per line.
  - Each session runs its own script, so different characters can do different things in one run.
  - Each session has its own UDP socket. Ports come from `-outport` upward, or are ephemeral.
- **Threads:** async socket I/O and one timer loop that updates every session's `NetworkConnection`. No thread per session.
- **World state is tracked at a chosen level.** Load tests can track only their own character.
- **Shared data:** dat tables are loaded once per process and shared.
- **Publishing:** Native AOT and trimmed. Workstation GC by default; benchmark server GC (DATAS) for large load tests.
- **Proposed targets, to confirm by measurement:** at most 2 MB per in-world session, and 1,000 sessions in one process.

## Output and exit codes

- Plain text by default. `-json` writes one JSON object per event, for test harnesses and log processing.
- Exit codes:
  - 0 for a normal exit.
  - Non-zero for a login failure, a script error or an unexpected disconnect.

## Projects

- **`Source/Mag-ACClient.Core`:** client logic shared by the three clients. It covers the login flow, message handling, world state, slash-command parsing, prompts and scripting.
  - It has `GameClient`, which wraps a session, with the object table, the character's state, chat, item requests and appraisal. Its tests are in `Source/Mag-ACClient.Core.Tests`.
  - The login flow is `ClientSession`, in `Source/ACE.Networking/Client`, next to the protocol it follows. `GameClient` uses it.
- **`Source/Mag-ACClient-cli`:** a net10.0 executable with `AssemblyName` `Mag-ACClient-cli`. It adds the arguments, config files, multi-client mode and output.
  - The project exists, and its solution is `Source/Mag-ACClient-cli.slnx`. The program is a placeholder.
- **`Source/Mag-ACClient-tui`:** the terminal client for one character. Plan: [Mag-ACClient-tui.md](Mag-ACClient-tui.md).
- **`Source/Mag-ACClient`:** the graphical client, later, with its own solution.

## Milestones

1. Arguments and config. Log in and enter the world as the character `-user` names.
2. Chat in Core: say, tells and chat rooms, plus the first group of slash commands.
3. Scripting, prompt handlers, JSON output and exit codes.
4. Multi-client mode, with an accounts file and a script for each session; measure memory and CPU against a local ACE server.
5. Remaining slash commands, then trade and vendors.

## Open questions

- Unknown `/` commands (see above).
- `-create`: which heritage, gender and template to use by default.
- Scripting engine: final pick after the memory measurement.
- Whether the acclient config files stay the only config source.
