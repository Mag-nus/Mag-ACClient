# Mag-ACClient-cli plan

A headless, command-line Asheron's Call client for load tests and unattended characters: many accounts, characters and scripts in one process. Built on `Mag-ACClient.Core` and [ACE.Networking](ACE.Networking.md).

It has no interface to play through. Its screen is log output, and one line of input takes commands for the application. Playing from a terminal, with one account and one character, is [Mag-ACClient-tui](Mag-ACClient-tui.md); that plan has a table of how the three clients differ.

**Status:** milestones 1 and 2 are written, and milestone 3 as far as Core goes: one session or many log in, enter the world, run a Lua script each, and log in again when they are dropped. A hundred idle sessions and ten scripted ones have run against an ACE server. Scripts can't use things or move yet.

## Use cases

- **Client macros:** scripted characters, such as buff bots, chat relays and trade bots.
- **Load testing:** many clients in one process against one server.
- **Server dev tooling:** scripted scenarios that check server behavior, runnable in CI.

## Goals

- Behave like the retail client on the wire: the same messages, order, timing and format. [acclient-AI-RE](https://github.com/Mag-nus/acclient-AI-RE) is the reference, and ACE's libraries do the work. See [Retail behavior](#retail-behavior).
- Many accounts and characters at once, each with its own script.
- Low memory and CPU per session, so one process can run many sessions.
- Command line only: no graphics, sound or input devices. The screen is log output, and a [command input](#console) controls the application while it runs.
- Runs on Linux and Windows.
- `acclient.exe`'s arguments where they apply, and arguments of its own. acclient's config files are read as a reference and never written.
- `acclient.exe`'s chat and slash commands, for scripts to use, and the application's own commands, typed at the command input.
- Server prompts (character select, yes/no) answered by a script, or by a default. Never from the command input: asking the player is the TUI's job.
- Scripting, in Lua.
- Movement, when a script asks for it and when the server moves the character. It takes the dat files (`--dats`).

**Deferred until something needs them:** creating and deleting characters. Core can send both (`GameClient.CreateCharacterAsync`, `DeleteCharacterAsync`); the CLI offers neither.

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
- **Idle traffic:** a character that stands still sends exactly what a retail client standing still sends. The cadence is in the [ACE.Networking plan](ACE.Networking.md#retail-client-behavior).
- **Movement** sends what the retail client sends when its player moves: see [ACE.Physics.md](ACE.Physics.md). Scripts ask for it ([the scripting guide](../site/scripting/movement.md)), and the server does when an attack needs the character nearer.
- **Code comments** cite the retail source, e.g. `// retail: CPlayerSystem 110 s login watchdog`.

## Command-line arguments

`acclient.exe`'s where they apply, and the client's own. Source for acclient's: `../acclient-AI-RE/2015-10 11.6096/docs/14-command-line-arguments.md`. Short forms were read from `gmClient::` and `Client::BuildCommandLineArgs` in the 2013 decompilation.

**Syntax:**
- A long name starts with `--` and is case-insensitive. A short form is one character after one `-`, matched exactly: `-p` is the port and `-P` the password.
- A value is the next argument. Double quotes allow spaces in it.
- acclient's other prefix, `/`, isn't one here.
- An argument the client doesn't know is an error. The parser is `ClientArguments` in Core, which the three clients share: each has the arguments it carries out.

**From acclient:**

| Long | Short | Value | CLI behavior |
|---|---|---|---|
| `--account` | `-a` | yes | Account name. `name:password` is accepted for GDLE-style launchers. |
| `--host` | `-h` | yes | Server host or IP. A port can follow it after a colon, `127.0.0.1:9000`, and then comes before `--port`'s (`ClientNet::InitAddresses`). An IPv6 address with a port goes in brackets: `[::1]:9000`. |
| `--port` | `-p` | yes | Server port; parsed with `strtol` base 0, so hex works. 9000, ACE's, if not given. |
| `--rodat` | | optional | Accepted. The CLI never writes dats. |

Not taken from acclient: `outport` and `prefs` (the system picks each session's local port and address; only the graphical client has the two), `user` and `vgpassword` (`--character` and `--password` say what they are; `vgpassword`'s short form, `v`, is taken as `--password`'s), `create` (deferred with character creation), `language` (the client is English), `debug` (`--log-level` sets what is written), `glsticket`, `glsticketdirect`, `zoneticket` and `migrationurl` (GLS login), and `usemem` (it does nothing in retail either).

**The client's own:**

| Long | Short | Value | Meaning |
|---|---|---|---|
| `--password` | `-P`, `-v` | yes | Account password. `v` is acclient's short form for its `vgpassword`, which launchers written for it pass. |
| `--character` | `-c` | yes | Character to enter the world as, by name. |
| `--character-index` | `-i` | yes | Character to enter the world as, by its place in the retail client's list, from 0. That list is by name (character codes, so capitals first), with characters waiting to be deleted last, whatever order the server sends. The log lists the characters by place at each login. A load test needn't know names. |
| `--script` | | yes | The Lua script each session runs, unless its line in the accounts file names another. A file that isn't there is an error at the start (exit code 2). |
| `--dats` | | yes | The folder of `client_portal.dat` and `client_cell_1.dat`, which moving the character and casting take. If not given, the program's own folder, or `Dats` inside it. The log says which. `none` does without. One copy serves every session. |
| `--accounts` | | yes | A file of accounts, for many sessions. |
| `--clients` | | yes | How many of that file's accounts to use. |
| `--launch-delay` | | yes | Seconds between starting one session and the next. 2 by default. |
| `--log-level` | | yes | The least severe level written: `trace`, `debug`, `information`, `warning`, `error`, `critical` or `none`. It comes before the level in `serilog.json`. |
| `--help` | | no | Prints the arguments and exits. The rest of the line needn't be complete. |
| `--version` | | no | Prints the client's name, its version and the commit it was built from, and exits. |

- A character named both ways is an error. With neither, the session stays at the character list and runs its script there, and the script logs in the characters it wants. With neither a character nor a script nothing is started (exit code 2).
- A password on the command line shows in the system's process list. The accounts file avoids that.

## Configuration files

acclient's config files are a read-only reference: a client takes what applies from them and never writes them.

- **`UserPreferences.ini`** isn't read by the CLI or the TUI. The graphical client reads it from next to the executable, or from where its `--prefs` says. The reader is `UserPreferences` in Core.
  - A preference's name is its section, a dot and its key: `Net.UserSpecifiedPort` is the key `UserSpecifiedPort` under `[Net]` (`UserPreferences::Load` and `Save`, acclient.c:117610 and 117178).
  - Only the three under `[Net]` apply. The rest are render, sound, input and display settings.
    - `UserSpecifiedPort`: the local UDP port, when `--outport` gives none (`Client` start-up, acclient.c:78859).
    - `BindInterface`: a network as `address/mask`, the mask dotted or a count of bits. The socket uses the first of the machine's addresses on it, and any address if none is (`ParseInterfaceString`, `ClientNet::InitAddresses`).
    - `ComputeUniquePort`: the retail client then works a port out from its address and tries every 256th from there. **Not done.**
  - It's parsed by our own INI reader, not the Win32 profile API, so it works cross-platform.
  - **Never written.** Retail saves it on exit.
- **A file of the client's own** may be needed later, for properties the client itself has to save. A value there would override acclient's. It isn't designed.
- **What scripts save** is in `saved/` in the client's own folder, a file for each character, and the files they read and write are in `files/` beside it ([the scripting guide](../site/scripting/saved.md)). Nothing is written there unless a script asks for it.
- **Not used:** `*.keymap` files (key bindings) and `UI-*.txt` files (window layouts).
- **Server-side settings:** most per-character settings, such as chat filters and character options, live on the server. They arrive in PlayerDescription, so no file is needed.

## Dat files

- **Iteration numbers:** read from each dat's iteration file (`0xFFFF0001`, not the header). The server's DDD check compares them.
- **Language:** English only, `client_local_English.dat`.
- **Cost with ACE.DatLoader as it is:**
  - It finds a file only by loading the dat's whole directory first.
  - Opening all three dats took 1.75 s and added 100 MB of managed heap. Most of that is the cell dat's 805,348 entries; without the cell dat it was 0.33 s and 15 MB.
  - Measured once per process, on the VM, dats on the shared folder, warm file cache.
  - A single-file lookup would avoid this (see the TODO).
- **Host setup:** register `CodePagesEncodingProvider` before `DatManager.Initialize`, or opening the portal dat throws (it needs code page 1252).
- **Other data:** ACE.DatLoader loads 14 portal tables (spells, skills, XP and others) when it opens the dat. Anything else, such as string tables, is read when a feature needs it. All of it is cached for the process and shared by every session.
- **No graphics:** textures, models and terrain are never loaded.
- **Without dats:** the client reports configured iteration numbers and shows raw IDs instead of names.

## Console

**Output** is log output and nothing else, written through `ILogger`. Every logger has a name, and each line starts with the time, the level and the name of the logger that wrote it.

| Logger | Name | At `information` | Below it |
|---|---|---|---|
| The application | `cli` | Arguments, sessions starting and ending, typed commands and their results | |
| A session | Its account | Logging in, entering and leaving the world, losing the connection, prompts and how they were answered | What the character hears; the networking's detail |
| A session's script | Its account and `/script` | What the script prints, and its errors | |

- A line looks like `2026-12-01 06:26:08,945 INF [load0001] Logging in again in 5 s`.
- What a character hears is below `information`, so that a thousand sessions don't each log the same broadcast. A script that wants chat on the screen prints it.
- `ClientSession` and `ClientConnection` already take an `ILogger`, so a session's networking logs under the session's name.

**The log is set up in `serilog.json`**, as ACE.Server's is: Serilog behind ACE's `LogManager`, at ACE's package versions.

- The file used is the one in the working directory, or else the one beside the client. One ships with the client: the console, through Serilog's async sink, at `information` and above.
- It can send the log to a file as well or instead (the file sink is included), change how a line looks, and set a level for one logger by its name: `"Override": { "load0001": "Warning" }`.
- `--log-level` comes before the file's level, for a run that wants more or less without editing it.
- The file is watched, so a level changed in it takes effect while the client runs. Not tried on the VM's shared folder.
- With no file, or one that can't be read, information and above goes to the console, and a warning says why.
- Serilog's own wiki calls code its primary configuration and a settings file a supplement. A file suits a tool that is run in different setups, and it is what ACE does.

**Input** is one line of standard input at a time: a command for the application, from the [list below](#chat-and-slash-commands).

- It controls the application and its sessions. It doesn't answer a session's prompts.
- In a terminal, log lines scroll past a line that is being typed. The line is still read whole. A line that stays put at the bottom is the TUI's.
- When standard input ends, as under a test harness, the client runs on without it.
- Ctrl+C does what `/quit` does. A second one ends the process at once.

**The process ends** when its last session has ended, or on `/quit`.

- A session ends when it is logged out, by its script, a command or `/quit`, or when the server refuses its login. One that loses its connection [logs in again](#multi-client-and-efficiency).
- Exit code 0: every session ended because it was asked to.
- 1: a session failed. Its login was refused, or the account doesn't have the character.
- 2: the command line, the preferences or the accounts file couldn't be carried out, and nothing was started.

## Chat and slash commands

acclient's are in `Mag-ACClient.Core`. Here scripts use them; in the TUI they are typed.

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
- **Implementation order** for the 52 words left: friends, squelch and loc, then everything else.
- **An unknown command** is tried as a channel's name, and failing that goes to the server as speech, starting with `@` (`ClientCommunicationSystem::DoCommand`).

**The application's own commands**, typed at the [command input](#console):

| Command | Does |
|---|---|
| `/scripts` | Lists every session: its account, its character, its script, and whether the script is running, has finished or has failed |
| `/script <file>` | Every session stops its script and starts this one. A file that isn't there changes nothing |
| `/script -stop` | Every session stops its script and runs none |
| `/script -account <name> <file>` | Either of those, for one account's session |
| `/script -character <name> <file>` | Either, for the session playing that character |
| `/logout` | Logs a session out as the retail client does, waits for the server's answer and closes the connection. With `-account` or `-character`, that session; with neither, every session, as `/quit` does |
| `/quit [seconds]` | Logs every session out, one at a time in the order they started, then the process ends. The time between logouts is half the launch delay, or the seconds given. Typed again, it changes that time for the sessions left |

- None of these words is an acclient command or a channel's name, so they can't hide one.
- A name with spaces goes in double quotes, as on the command line.
- After `/quit` no session logs in again. One that isn't connected, or loses its connection while it waits its turn, ends without one.
- These are the console's. A script has `logout()`, and reaches acclient's commands through `chat.send`.
- Nothing else is taken at the console: no `/say`, and none of acclient's commands. Typing for a character is the TUI's.

## Prompts

The CLI never asks anyone, and a prompt can't be answered from the command input. A script handler answers it if the script has one, and otherwise the default applies. It applies too when the handler returns nothing. The [TUI](Mag-ACClient-tui.md#what-it-shows) shows the same prompts on screen.

| Server sends | Question | Default | Reply |
|---|---|---|---|
| `CharacterList` | Which character | The one `--character`, `--character-index` or the accounts file names; without one, the session ends with an error | `CharacterEnterWorldRequest` |
| `CharacterConfirmationRequest`: SwearAllegiance, AlterSkill, AlterAttribute, Fellowship, CraftInteraction, Augmentation, Yes_No | Yes or no | No, and the log says so | `ConfirmationResponse` |
| `CharacterError`, `PopupString` | None; it is logged | — | — |
| Trade | For scripts: [the scripting guide](../site/scripting/players.md#trading) | Left alone | — |
| Books | Later | — | — |

## Scripting

**Lua, with [Lua-CSharp](https://github.com/nuskey8/Lua-CSharp).** [The scripting guide](../site/scripting/index.md) has what a script can do, and [Scripting.md](Scripting.md) how the engine is built and what was measured. It is in Core, so the TUI runs the same scripts.

- Lua is the usual language for game macros.
- Lua-CSharp is pure C# with no code generation at run time, and a C# function called from Lua can await. So a script waits for the server without holding a thread, which matters with 1,000 sessions in one process.

| Engine | Language | Notes |
|---|---|---|
| **Lua-CSharp** | Lua 5.2 | Pure C#, async. Pre-1.0: 0.5.8. 1,000 states took about 19 KB each. |
| [Jint](https://github.com/sebastienros/jint) | JavaScript (ES2025) | Actively maintained (4.17), built-in limits on time, memory and statements. The fallback if Lua-CSharp lets us down. |
| [MoonSharp](https://www.nuget.org/packages/MoonSharp/) | Lua 5.2 | Last release 2.0.0 in 2017; allocates heavily. |
| [NLua](https://www.nuget.org/packages/NLua) | Lua 5.4 (native) | Native binaries for each platform; calls between Lua and C# are slow. |
| Roslyn C# scripting | C# | Heavy memory use and not AOT-compatible. |

**A session's script**

- A session runs one script at a time, in a Lua state of its own.
- It starts with the script `--script` or the accounts file names, once the character is in the world. Without a character it starts at the character list ([the scripting guide](../site/scripting/multiboxing.md)). `/script` changes it while the client runs.
- A script that is replaced is stopped where it is, and the new one starts in a fresh state. The file is read again each time, so `/script` with the same file reloads it.
- When a session logs in again after losing its connection, its script starts again from the top.
- A script that calls `logout()` ends its session, which doesn't log in again.
- A script at the character list ends its session too when it is over and no character is in the world.
- A script that stops on an error leaves its character idle in the world, where `/script` can start it again. A session that ends that way makes the exit code 1.
- Each script stands alone and can't reach another's. A pool of values that scripts share may come later.
- What a script prints goes to its logger, `<account>/script`.
- **A session that starts with no script tracks only its own character.** Given one later with `/script`, it says so: the script sees nothing around it until the session next logs in.

## Multi-client and efficiency

- **Many sessions per process:**
  - Every session needs an account of its own. `--accounts <file>` lists them, one session to a line: `account,password,character,script`, comma-separated, with `#` for comments.
    - The character is a name or a number, its index.
    - An empty character or script falls back to the command line's.
  - `--clients <n>` uses the first n of them, and needs `--accounts`. Without it, every line is used.
  - **Logins take turns**, `--launch-delay` seconds apart: a session's first login, and its logins after a drop, alike. A new session every 5 to 12 s is typical.
    - So sessions dropped together come back one at a time, and not all at once.
  - Each session runs its own script, so different characters can do different things in one run.
  - Each session has its own UDP socket, on a port the system picks.
- **A session that loses its connection** logs in again, enters the world as the same character and starts its script. It keeps trying, and waits before each try:
  - 5 s after the first failure, twice as long after each failure in a row after that, and no more than 60 s: 5, 10, 20, 40, 60, 60 s. Getting in starts the count over.
  - Never less than the launch delay, and then its turn, so that tries from many sessions don't come together.
  - The retail client never tries again by itself: it shows the server's refusal and waits for its player (`gmUIFlow::RecvNotice_CharacterError`). These waits are this client's own.
  - Before, a session waited only the launch delay. At 0.2 s, two sessions refused as the server was full tried 386 times in 78 s between them (2026-12-01).
  - It also tries again when the server doesn't answer, or refuses for a reason that passes: the account or the character is still in use from before, the server is full, or it is down.
  - Any other refusal ends the session: a wrong password, an account that doesn't exist or is banned.
- **Threads:** async socket I/O, and no thread per session. A message is handled on the thread that receives it ([how](ACE.Networking.md#client-code)).
- **World state is tracked at a chosen level.** A session with no script tracks only its own character. One with a script tracks everything the server tells it about.
- **What a character leaves behind is forgotten** once it has been out of view for 25 s, as the retail client forgets it (`CObjectMaint::AddObjectToBeDestroyed`). Out of view is this client's own rule, since it doesn't know which cells a retail client would have loaded: in another landblock and more than 384 m away. Without it, a character that teleports about kept every object it ever saw.
- **Shared data:** dat tables are loaded once per process and shared.
- **Publishing:** Native AOT and trimmed. Workstation GC by default; benchmark server GC (DATAS) for large load tests.
- **Proposed targets, to confirm by measurement:** at most 2 MB per in-world session, and 1,000 sessions in one process. A hundred idle sessions came to about 0.64 MB each.

## Projects

- **`Source/Mag-ACClient.Core`:** client logic shared by the three clients. It covers the login flow, message handling, world state, slash-command parsing, prompts and scripting.
  - It has `GameClient`, which wraps a session, with the object table, the character's state, chat, item requests and appraisal. Its tests are in `Source/Mag-ACClient.Core.Tests`.
  - The login flow is `ClientSession`, in `Source/ACE.Networking/Client`, next to the protocol it follows. `GameClient` uses it.
- **`Source/Mag-ACClient-cli`:** a net10.0 executable with `AssemblyName` `Mag-ACClient-cli`. It adds the arguments, config files, many sessions, the command input and the log output.
  - Its solution is `Source/Mag-ACClient-cli.slnx`, and its tests are in `Source/Mag-ACClient-cli.Tests`.
  - `SessionPlan` turns the command line, the preferences and the accounts file into sessions. `SessionRunner` is one session's life, and `SessionManager` starts them and carries out the typed commands.
- **`Source/Mag-ACClient-tui`:** the terminal client for one character. Plan: [Mag-ACClient-tui.md](Mag-ACClient-tui.md).
- **`Source/Mag-ACClient`:** the graphical client, later, with its own solution.

## Milestones

1. **Done.** Arguments and config. Named loggers. Log in and enter the world as the character named or numbered. The command input, with `/logout` and `/quit`.
2. **Done.** Many idle sessions from an accounts file, started a set time apart, each logging in again if it is disconnected. Measured with a hundred sessions against an ACE server.
3. **Done as far as Core goes.** Scripting with Lua-CSharp: events, actions and prompt handlers; `/script` and `/scripts`; exit codes. What a script can't do yet is in [Scripting.md](Scripting.md#how-it-is-built), under "Not done".
4. Movement, for scripts. **Done.** Of it `go_to` has been tried against a server, through doors and over 1 km.
5. Remaining slash commands. Vendors, trades, fellowships, allegiances, portals, recalls, stacks, salvage, raising and training are done, for scripts.

**Checked in milestones 1 and 2:**

- **Over sockets, against the network tests' scripted server:**
  - A session enters the world as the character at a place in the list, or by name, and leaves as the retail client does when asked.
  - It fails without its character, and on a login the server refuses outright.
  - Dropped by the server, it logs in again; refused because the account is still in use, it tries once more and gets in.
  - Several sessions start a launch delay apart, and each typed command does what the table says.
  - Two sessions dropped at the same moment log in again a launch delay apart.
- **The built program, against a local port nothing listens on:** the login timed out after 40 s, as the retail client's does, and it logged in again after the delay. It took `/scripts` and `/quit` from standard input and exited with 0.

- **Against an ACE server, 2026-12-01**, a Release build on the VM, ten accounts started 5 s apart, their characters all in one place:
  - Every session was in the world 4.0 to 4.3 s after asking, stayed for the three minutes of each of two runs with no warning and no drop, and left 6.0 s after `/quit`, as ACE's log-out takes.
  - **Memory:** 64.7 MB resident with one session in the world and 75.8 MB with ten: about 1.2 MB a session, against the 2 MB target. It crept up 0.8 MB over the next three minutes, which is too short a run to read anything into.
  - **CPU:** about 1% of one core for the ten, idle. 19 to 21 threads throughout.
  - That is ten sessions over four minutes, and says little about a thousand.
- **A hundred sessions, against the same server, 2026-12-01**, started 5 s apart, their characters all in one place, twice:
  - All hundred were in the world after 502 s, each 4.0 to 4.3 s after asking. None was refused, dropped or warned about, and each left 6.0 s after `/quit`.
  - **CPU:** about 5% of one core for the hundred, idle. No more than 25 threads.
  - **A leak, found by the first run and fixed:** the client kept each of the server's messages for whoever read them, and the CLI read none, so they piled up. (The CLI now takes each message as it arrives, and none is kept.) With that fixed, a hundred sessions took 128.5 MB resident where they had taken 163.2: about 0.64 MB a session over the 64.7 MB of the first.
  - **Memory still rose** 14 MB in the 150 s the second run held them. That is within what the runtime lets build up before it collects (48 MB on this machine, measured), so it may be garbage and no more. A run long enough to tell hasn't been made.
- **Logging in again, against the same server:** three sessions in the world, and the client frozen for 90 s so that the server gave up on them.
  - ACE drops a client it hasn't heard from for 60 s, by its default setting (`DefaultSessionTimeout`). Whether it sends anything as it does wasn't seen: nothing more reached the client once it ran again.
  - The client closed each connection 140 s after the last thing it had from the server, which is the retail client's limit, logged in again and was back in the world 9 s later.
  - All three logged in at the same moment, which is what the turns above were then added to prevent.
- **A thousand sessions against a replay server, 2026-12-17**, on the same VM over loopback. It is the server role of ACE's library, and plays a retail capture to each session, 100 messages a second. The sessions are `SessionRunner`'s, with no script and no dat files; Release builds.
  - **CPU:** 517 to 603 ms a second, where the same client reading the messages through channels took 798 to 885 (three runs each, by turns). With the thread pool not spinning (`DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0`), 338 against 418 (one run each).
  - **Allocated:** 43 KB a second for each session, where it was 52. What is left is the client's own state, made from the messages.
  - All thousand stayed in the world, with no warning.
  - **With the dat files,** a hundred sessions: the two can't be told apart, at 420 to 530 ms a second. The physics is most of it. A message kept its connection locked for 46 µs on average, and for 153 ms at the longest, as a hundred characters arrived at once.
- **A dat read that stalled held up every session,** with the dat library as it was until 2026-12-20: the sessions share the files, which were read behind one lock (`DatDatabase`), and the waiting threads are the thread pool's. With one read made to take 4 s, the hundred sessions stopped receiving and thousands of datagrams were dropped at their sockets and sent again, with the handler or without. All stayed in the world. One run stalled the same way by itself, with the files on the VM's shared folder; what held it up wasn't caught. Keep them on a local disk. The library now reads with no lock, any number of threads at a time. The stall wasn't tried again with it.
- **Memory against an ACE server, 2026-12-19**, Release builds on the VM. The load-test accounts ran `scripts/loadtest.lua`, and their characters all stood in one place: the server commands that would send them off aren't theirs to use on that server. Up to 300 were in the world at once, in two or three processes, with one login every 4 s in all.

  | Client | 50 sessions, 150 characters in view | 150 sessions, 300 in view |
  |---|---|---|
  | With the dat files | 418 MB, 254 ms of CPU a second | 894 MB, 860 ms |
  | Without them (`--dats none`) | 183 MB, 34 ms | 329 MB, 80 ms |
  | The build of 14 December, which had no physics | 188 MB, 40 ms | |

  - **What a session takes depends on what it sees.** Fitted to the samples of every run:
    - with the dat files, 262 MB for the process, 1 MB for each session, and 11 KB for each character that a session sees;
    - without them, 114 MB, 0.75 MB and 2.3 KB.
  - So 1,000 sessions in one place come to about 11.5 GB with the files and 3 GB without. That many weren't run. The user saw over 13 GB on Windows.
  - **Where it goes**, in the heap of the 150 sessions with the files (782 MB): the physics library's objects 402 MB, of which the parts of the bodies are 147 MB; `KnownObject` 97 MB, at 952 bytes each; the dat files' directories 84 MB; Lua 10 MB.
  - Every object the server describes gets a body, one that is carried too (`CharacterWorld.Make`): 857 bodies and 11,000 parts for each session.
  - Without the files the client takes no more than the build of 14 December did.
- **Logins faster than the server lets characters in pile up.** With `--launch-delay 0.5` and 100 sessions, world entries took over 110 s, the sessions gave up and logged in again, and the server refused them 918 times in five minutes, because their characters were still on the way in (`EnterGameCharacterInWorld`). With one login every 4 s, none of 450 was refused or timed out.

**Not done in milestones 1 and 2:**

- More than 300 sessions at once against ACE, and a run long enough to show whether memory settles: the longest was 23 minutes. Characters that stand in one place load the server with updates about each other, so a larger run waits for movement.
- `Net.ComputeUniquePort`.
- A published Native AOT build. The project builds with the AOT analyzers on and no warnings, but that says nothing about the log: Serilog's settings package finds its sinks by reflection and carries no trimming annotations. A trimmed build may need the sink assemblies kept whole.
- Each connection has a timer of its own. The one timer loop for every session is left until a measurement says it matters.
