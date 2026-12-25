---
title: Home
nav_order: 1
---

# Mag-ACClient

A client for Asheron's Call, for [ACEmulator (ACE)](https://github.com/ACEmulator/ACE) servers. It runs on Windows and Linux, and what it sends a server is what the retail client sends.

[Get started](getting-started.md){: .btn .btn-primary }
[Write a script](scripting/index.md){: .btn }

## Two clients

| | [Terminal client](terminal.md) | [Headless client](headless.md) |
|---|---|---|
| Program | `Mag-ACClient-tui` | `Mag-ACClient-cli` |
| Shows | A full screen of windows in the terminal | A log |
| Plays | One character | As many accounts at once as you like |
| For | Playing by hand, with a script to help | Scripted characters, and load tests |

Both run the same [Lua scripts](scripting/index.md). A script can fight, loot, cast, craft, trade, travel, and go from one character of an account to the next.

A graphical client is being written.

## Where it stands

It is early. Both clients log in, enter the world, chat, fight, move and run scripts, and have been tried on an ACE server. There are no finished downloads yet, so you [build it](getting-started.md#build-it) yourself, which takes two commands.

Ask before you run unattended characters, or many at once, on somebody else's server. Many have rules about both.
