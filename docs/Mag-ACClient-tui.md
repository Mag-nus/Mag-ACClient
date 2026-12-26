# Mag-ACClient-tui plan

A terminal client for one account and one character, with a full-screen interface. Built on `Mag-ACClient.Core`.

**Status:** it logs in, shows the account's characters, enters the world and shows it in eight windows, takes typed lines and the server's questions, runs a Lua script, and leaves. It has run on Linux against the network tests' scripted server, in a pseudo-terminal, and against an ACE server. It runs on Windows too.

## The three clients

| | `Mag-ACClient-cli` | `Mag-ACClient-tui` | `Mag-ACClient` |
|---|---|---|---|
| Interface | Log output, and one line for commands to the application | Full-screen terminal | Graphical |
| Sessions | Many accounts, characters and scripts at once | One account, one character | One account, one character |
| For | Load tests, server tests, unattended bots | Playing from a terminal | Playing |
| Plan | [Mag-ACClient-cli.md](Mag-ACClient-cli.md) | This doc | Not written |

All three share `Mag-ACClient.Core`: the session, the state of the world, chat and slash commands, prompts and scripting. What the client sends is the same in each, and follows retail.

## The model: Holtburger's terminal client

[Holtburger](https://github.com/merklejerk/holtburger) (`apps/holtburger-cli`) is the interface followed. It is Rust, built on ratatui and crossterm, so the look carries over and the code doesn't. Its layout, colors and keys were read from its source in December 2026.

**Its screen**

- **Top bar:** vitals on the left, and where the character is on the right.
- **Dashboard:** numbered tabs, each a list, with the keys that act on the chosen row under it.
- **Context panel:** the appraisal of an object.
- **Target bar:** a rule across the screen, with the current target under it.
- **Chat:** scrollback with a count, and views for everything or chat only.
- **Input line:** at the bottom, with a small network indicator beside it.

**Its two arrangements**

- Wider than 3 to 1: dashboard, chat and context side by side, at 25%, 50% and 25%.
- Otherwise: dashboard and context side by side on top, then the target bar, then chat.

**Where this client differs**

- **Retail on the wire.** Holtburger departs from retail on purpose. Here the interface is new but what it sends is retail's, and the input line takes `acclient.exe`'s slash commands.
- **The windows are set by a file**, [`tui.json`](#the-windows-file). Holtburger's layout is in its code.
- **Letters where Holtburger has emoji.** A nearby object's kind is a letter in brackets, and the network window's state a letter. An emoji is two cells wide on some terminals and one on others.
- **Fewer tabs and keys.** There is no trade or party tab, no combat mode, and no approach, follow, use or open. A script can change the combat mode, go to an object, follow one and use one; the dashboard has no keys for them.
- **No mouse.**
- **Movement.** Holtburger can approach and follow from its dashboard. This client's character moves when a script or the server has it move, and a script can have it go to an object or follow one; the dashboard has no keys for it yet.
- **Scripting.** Holtburger runs JavaScript. This client runs Lua, as the CLI does: one script at a time ([the scripting guide](../site/scripting/index.md)).

## What it shows

**The selection screen:** the account's characters, with the cursor on one. Enter goes into the world as it. A character named with `--character` or `--character-index` is entered as without asking, the first time. `/` opens a line for a command: `/script <file>` runs a script at the list, which can go through the characters, and `/script -stop` and `/quit` do what they do in the world. The newest lines of the log and the chat are then under the list. Creating and deleting characters wait until something needs them, as in the CLI.

**The game screen**, eight windows:

| Window | Name in `tui.json` | Shows |
|---|---|---|
| Vitals | `vitals` | Health, stamina and mana as they are now, and the level |
| Status | `status` | Map coordinates outdoors or the cell indoors, the heading, and "Portal space" during a teleport |
| Dashboard | `dashboard` | Five tabs: what is nearby, what is carried, the character, spells and enchantments, what is worn |
| Chat | `chat` | What the character hears, in three views: everything, chat only, and the client's log |
| Context | `context` | The appraisal of the object last examined, or the keys when there is none |
| Target bar | `target` | The account, character and server, and the object last examined, with a health bar if the server told its health |
| Input | `input` | The line being typed |
| Network | `network` | A letter for where the session is, and two bars for traffic in and out |

- **Nearby:** everything within 300 m that has a place of its own, nearest first, with a letter and a color for its kind: `P` player, `M` monster, `N` and `V` NPC and vendor, `O` portal, `L` lifestone, `D` door, `C` container, `I` item.
- **Carried:** the main pack by name, with what is in each side pack set in under it, and stack sizes.
- **Character:** attributes, vitals, and the skills that are trained or specialized. The numbers are the character's own, before enchantments.
- **Spells:** how many are known, and each enchantment by its spell's number.
- **Dialog boxes** sit on top of the screen and have to be answered first:

  | Server sends | Shown as | Reply |
  |---|---|---|
  | `CharacterConfirmationRequest`, of every kind | The question, with `[Enter] Accept` and `[Esc] Decline` | `ConfirmationResponse` |
  | `CharacterConfirmationDone` | The box closes: the server no longer wants an answer | — |
  | `PopupString` | A message; Enter dismisses | — |
  | A lost connection | Why, with `[Enter] Log in again` and `[Esc] Quit` | A new login |

  - For an invitation to a fellowship or an oath of allegiance the server sends only a name, and the retail client words the question from its dat files. The wording here is this client's own.
  - A box that arrives while another is up waits behind it.
- **The log**, which is the CLI's whole screen, is the chat window's third view here, each line under its logger's name. `--log-level` sets what it shows. There is no `serilog.json`: a full-screen client has no console to log to.

**What needs the dat files, and isn't there:** the most a vital can be, spells' names, the retail client's wording of chat and questions, and the time of day.

## Keys

| Key | Does |
|---|---|
| Tab, Shift+Tab | Gives the keyboard to the next window, or the one before: dashboard, chat, context, input |
| Enter | Goes to the input line. On the input line it sends what is typed, or leaves if nothing is |
| Esc | Leaves the input line. Elsewhere it forgets the object that was examined |
| Up, Down, PgUp, PgDn, Home, End | Move the dashboard's cursor, or scroll the chat or context window |
| 1 to 5 | The dashboard's tabs, when it has the keyboard. In chat, 1 to 3 are its views |
| E | Examines the row the cursor is on |
| F, D | Picks up an item nearby; drops one that is carried. E and F are the retail client's keys (keymap `0x14000000` in the portal dat), which has none for dropping |
| Up, Down on the input line | Lines sent before |
| Ctrl+Q, Ctrl+D, Ctrl+C | Asks whether to leave |

- The window with the keyboard has a double yellow border.
- A typed line goes to `GameClient.Chat.Submit`, which does what the retail client does with it. Three commands are this client's own: `/logout` goes back to the characters, `/quit` leaves, and `/script` runs a script.
- Only the keys the footer shows for a row do anything.

## Scripts

The character runs one Lua script at a time, the same scripts the CLI runs. [The scripting guide](../site/scripting/index.md) says what one can do.

- `--script <file>` starts it when the character enters the world. `/script <file>` on the input line starts another in its place, `/script -stop` stops it, and `/script` alone says how it is doing.
- What it prints is in the log view, under `<account>/script`, with how it started and ended.
- A script with a handler for the server's questions gets them first, and no box is shown for one it answers. One its handler returns nothing for is put to the player.
- A script that calls `logout()` gets what `/logout` does. Leaving the world, or losing the connection, stops the script. One that was started at the list goes on there, and after a lost connection starts again from its top.

## The windows file

`tui.json` says where the windows go and how each is framed. It is read once at the start: the one in the working directory, or else the one beside the client. One ships with the client and is also built into it, for when the file is gone or can't be used; the log then says why. It may have comments.

**Layouts.** The first layout the screen fits is used, and the last one if none does.

| Setting | Means |
|---|---|
| `widerThan` | For a screen more than this many times as wide as it is tall, in cells |
| `minWidth`, `minHeight` | For a screen at least this big |
| `root` | The arrangement: a piece, as below |

**A piece** is a window, or a row or column of pieces.

| Setting | Means |
|---|---|
| `window` | The window shown here, by name |
| `direction`, `children` | `row` for pieces side by side, `column` for one above another |
| `spacing` | Empty cells between one child and the next |
| `size`, or `width` in a row and `height` in a column | A fixed number of cells |
| `percent` | A share of the parent, 0 to 100 |
| `proportion` | A share of what the others leave, against the other proportions. 1 if nothing is given |
| `min`, `max` | Limits on any of those |

**Windows.** Each can be framed other than the usual plain border that turns double with the keyboard.

| Setting | Means |
|---|---|
| `border`, `focusedBorder` | `plain`, `rounded`, `double`, `thick` or `none` |
| `borderSides` | `all`, or `top` for a rule across the top alone |
| `margin` | Empty cells outside the border: one number, or `top`, `right`, `bottom` and `left` |
| `padding` | Empty cells inside the border, given the same way |
| `title` | Text for the top of the border, in place of the window's own |

Colors aren't in the file yet.

## How it is built

- **Our own terminal layer**, in the project's `Drawing` and `Terminal` folders, and no library.
  - A frame is a grid of cells, drawn whole from the model and compared with the last; only the cells that changed are written, as escape sequences. That is how ratatui works, which is why Holtburger's look carries over.
  - It has no dependencies, and tests read a frame as text.
  - The libraries considered didn't fit: Spectre.Console draws and has no input, and Terminal.Gui is a toolkit of its own widgets with its own look.
  - A character is one cell. There is no support for characters two cells wide.
- **One loop.** Keys, the server's messages, a 100 ms timer and the log all arrive as things to do, and one loop does them in turn. Each changes the model, and a frame is drawn when something changed. What takes time, such as a login or an appraisal, runs beside the loop and comes back as one more thing to do.
- **The world is read from Core three times a second** into a snapshot, which the windows draw from.
- **Arguments:** every one the [CLI](Mag-ACClient-cli.md#command-line-arguments) has, except those for many sessions (`--accounts`, `--clients`, `--launch-delay`), through Core's `ClientArguments`.

## Project

- **`Source/Mag-ACClient-tui`:** a net10.0 executable, namespace `Mag_ACClient.Tui`. Its solution is `Source/Mag-ACClient-tui.slnx`, and its tests are in `Source/Mag-ACClient-tui.Tests`.
  - `Drawing`: the cell buffer, borders and text wrapping. `Terminal`: the real terminal and the key reader. `Layout`: `tui.json` and the solver. `Views`: one renderer for each window.
  - `TuiApp` is the loop, `UiModel` what the screen shows, and `WorldSnapshot` what is read from Core.
- Anything a script or the graphical client would also need goes in Core. Added for this client: `WorldGeometry` (distance, heading, map coordinates), and in the network library the readers and writer for the server's questions.

## Milestones

1. **Done.** The terminal layer. Log in, show the selection screen and enter the world. Status bar and the nearby tab.
2. **Done.** Chat window and input line, with the commands Core has.
3. **Done.** Dialog boxes: confirmations and popups.
4. **Done.** Vitals bar and the character, inventory and equipment tabs.
5. **Done as far as Core goes:** appraisal in the context window, the target bar, spells. Core has the trade (`Trade`) and the party (`Fellowship`) now, for scripts; the client has no tabs for them.
6. **Done as far as Core goes.** Scripting, with the CLI.

**Checked:**

- **Over sockets, against the network tests' scripted server**, with keys typed at the client and its screen read back:
  - Picking a character, entering the world, hearing speech, typing a line that goes out as the retail client sends it, `/logout`, and leaving.
  - The server's questions: asked, answered yes and no, queued one behind another, and withdrawn.
  - An object nearby listed with its distance, examined, and its appraisal and health bar shown.
  - A lost connection, logging in again, and quitting.
  - The log's view, and the screen rearranging when the terminal changes shape.
- **The built program in a pseudo-terminal**, on Linux: it took the terminal's other screen, drew, took Ctrl+Q and Enter as keys, and gave the terminal back.
- **A script, against the scripted server:** the command line's script started in the world, answered a question with no box shown, left another that then came up in a box, and was asked about, stopped and replaced by typing; one that called `logout()` went back to the characters.
- **On Windows, 2026-12-01**, by the user: it looks right and works. The first try drew every line-drawing character as three wrong ones, because the console was reading UTF-8 in its own code page; the client now tells the console its output is UTF-8, and puts the console's encoding back when it leaves.
- **Against an ACE server, 2026-12-01**, one account: the windows filled with the character's vitals and level, its coordinates and heading, eleven creatures and objects nearby, the server's welcome, the inventory with its stacks, the character's attributes and skills, 64 enchantments, and what it wore. A Drudge Sage was examined and its health shown. `/quit` took the character out of the world.
- **The server's questions against retail captures:** all 52 requests and 34 withdrawals in 181 captures read to their last byte, and the client's 52 answers are rebuilt byte for byte.

**Not done:**

- The mouse.
- Colors in `tui.json`.
- A filter for the nearby list, and Holtburger's other verbs: approach, follow, target, use, open, talk.
- Wielding an item, and moving one between packs. Core can do both; the dashboard has no key for them.
- Shift+Tab is as .NET reports it. It worked in tests that send the key, and wasn't tried on a keyboard.
- A window that a layout leaves out isn't drawn, but Tab still stops at it.

## Open questions

- Which boxes the retail client raises by itself, without the server asking. They haven't been listed.
