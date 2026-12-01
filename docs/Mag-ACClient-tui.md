# Mag-ACClient-tui plan

A terminal client for one account and one character, with a full-screen interface. Built on `Mag-ACClient.Core`.

**Status:** planned. The project is a placeholder.

## The three clients

| | `Mag-ACClient-cli` | `Mag-ACClient-tui` | `Mag-ACClient` |
|---|---|---|---|
| Interface | Log output, and one line for commands to the application | Full-screen terminal | Graphical |
| Sessions | Many accounts, characters and scripts at once | One account, one character | One account, one character |
| For | Load tests, server tests, unattended bots | Playing from a terminal | Playing |
| Plan | [Mag-ACClient-cli.md](Mag-ACClient-cli.md) | This doc | Not written |

All three share `Mag-ACClient.Core`: the session, the state of the world, chat and slash commands, prompts and scripting. What the client sends is the same in each, and follows retail.

## The model: Holtburger's terminal client

[Holtburger](https://github.com/merklejerk/holtburger) (`apps/holtburger-cli`) is the interface to follow. It is Rust, built on ratatui and crossterm, so the ideas carry over and the code doesn't. It was read at commit `bd1e0b0`.

**The screen**

- **Top bar:** vitals (health, stamina, mana, level) on the left, and status (indoors or outdoors, heading, time of day) on the right.
- **Dashboard:** numbered tabs for nearby objects, inventory, character, spells, equipment, trade and party.
  - The nearby tab lists each object with its distance, colored by kind, with the keys that act on the selected one in a row below: approach, assess, filter, open, target.
- **Context panel:** beside the dashboard. It shows the appraisal of the selected object: description, value, burden, damage and so on.
- **Target bar:** one line for the current target and its health, the combat mode, and attack power and height.
- **Chat:** scrollback with a count, and tabs for everything or chat only.
- **Input line:** at the bottom, with a small network activity indicator beside it.

**Two arrangements, chosen by the terminal's shape**

- Wider than 3 to 1: dashboard, chat and context side by side, at 25%, 50% and 25%.
- Otherwise: dashboard and context side by side on top, then the target bar, then chat.

**How it is driven**

- The keys are shown in the labels themselves: `[A]ssess`, `App[r]oach`, `[1] Near`.
- Number keys switch tabs. Enter moves to the input line, and Esc cancels. The mouse works too.
- Confirmations are overlays on top of the screen.
- Character selection and creation are a screen of their own, before the game screen.

**How it is built**

- State, update and drawing are kept apart. Input, network events and a 100 ms tick each produce actions, which update the state; a frame is drawn only when something changed.
- The game core runs separately. The interface sends it commands and receives events, and never changes its state directly.

**Where this client will differ**

- **Retail on the wire.** Holtburger departs from retail on purpose. Here the interface is new but what it sends is retail's, and the input line takes `acclient.exe`'s slash commands.
- **Movement.** Holtburger's terminal client can approach and follow, using navigation data it builds from the dats. This client stands still until Core can move a character.
- **Scripting.** Holtburger runs JavaScript. This client runs Lua, as the [CLI](Mag-ACClient-cli.md#scripting) does: one script at most, named with `-script`.

## Scope

- One account and one character at a time, as in the graphical client.
- **Every argument and config file the [CLI](Mag-ACClient-cli.md#command-line-arguments) has**, except those for many sessions (`-accounts`, `-clients`, `-launch-delay`). So the character can be named or numbered, and `-script` runs a script. Core has the parser (`ClientArguments`) and the preferences reader (`UserPreferences`).
- Creating and deleting characters wait until something needs them, as in the CLI.
- **Log output**, which is the CLI's whole screen, is a tab of the chat panel here.
- **Chat and slash commands** as the [CLI plan](Mag-ACClient-cli.md#chat-and-slash-commands) lists them, typed on the input line. The CLI's console takes none of them, so this is where a character is typed for. Each kind of chat has its color.
- **Dialog boxes** as overlays, answered with arrow or number keys and Enter. This is where the player is asked: the CLI answers the same prompts by script or by default.

  | Server sends | Shown as | Reply |
  |---|---|---|
  | `CharacterList` | The selection screen, unless a character was named or numbered | `CharacterEnterWorldRequest` |
  | `CharacterConfirmationRequest`, of every kind: swearing allegiance, altering a skill or an attribute, a fellowship, crafting, an augmentation, and a plain yes or no | The server's question, with Yes and No | `ConfirmationResponse` |
  | `CharacterConfirmationDone` | The box closes: the server no longer wants an answer | — |
  | `CharacterError`, `PopupString` | A message; Enter dismisses | — |
  | Trade, vendor, books and the other boxes with something in them | Later, each when Core reads its messages | — |

  - A script that handles a prompt answers it first, and no box is shown.
  - Core doesn't read the confirmation messages yet.

- Runs on Linux and Windows terminals.

## What Core can show today

- **Selection screen:** the character list, and `GameClient.CreateCharacterAsync` and `DeleteCharacterAsync`. `LeaveWorldAsync` comes back to it without dropping the connection. Choosing a new character's looks needs the lists in the dats.
- **Nearby tab:** `GameClient.Objects`, with distances from the character, and each object's physics state and last motion.
- **Inventory and equipment tabs:** `Objects.GetContents` and `Objects.GetWielded`, which follow items as they are moved, with stack sizes. `GameClient.Inventory` moves them: into a pack, onto the character, onto the ground. The order of a pack's slots isn't kept.
- **Vitals bar and character tab:** `GameClient.Character` has health, stamina and mana as they are now, attributes, skills and properties such as level. `Version` says when to redraw. The most a vital can be isn't there yet: it needs a formula from the dats.
- **Chat and input line:** `ChatMessage.TryRead` gives every kind of text in one shape, with its type for coloring. `GameClient.Chat.Submit` takes the typed line, commands and all, and says what the retail client would tell the player when it won't send one.
- **Context panel:** `GameClient.AppraiseAsync` returns what the server tells about an object: its properties, spells, and armor, creature and weapon numbers.
- **Spells tab:** `Character.GetSpells` and `GetEnchantments`, kept up to date. The spells' names are in the dats.
- **Portal space:** `Session.IsTeleporting` is true from the server's teleport until the client reports that it has arrived.

Everything else needs work in Core first: movement, combat, casting, trade and party.

## Terminal library

Not chosen. It has to:

- draw panels that resize with the terminal, on Linux and Windows;
- read keys and the mouse;
- work when published with Native AOT and trimming.

Candidates, none tried yet:

- **Spectre.Console:** layout and live rendering. Its core library is listed as AOT-compatible; `Spectre.Console.Cli` isn't, and isn't needed. It has no input handling, so the line editor and key handling would be ours.
- **Terminal.Gui:** windows, views and input in one library.
- **Our own:** ANSI escape codes and `Console` key reading, with only what these panels need.

## Project

- **`Source/Mag-ACClient-tui`:** a net10.0 executable, namespace `Mag_ACClient.Tui`. Its solution is `Source/Mag-ACClient-tui.slnx`.
- It holds the screen, the panels and the keys. Anything a script or the graphical client would also need goes in Core.

## Milestones

1. Pick the library. Log in, show the selection screen and enter the world. Status bar and the nearby tab.
2. Chat panel and input line, with the first group of slash commands.
3. Dialog boxes: confirmations and popups as overlays.
4. Vitals bar and the character, inventory and equipment tabs.
5. Appraisal in the context panel, then the target bar, spells, trade and party as Core gains them.

## Open questions

- The terminal library.
- Which boxes the retail client raises by itself, without the server asking. They haven't been listed.
- How much of the layout is fixed, and whether panels can be hidden.
