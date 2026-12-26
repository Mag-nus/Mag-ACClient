---
title: Getting started
nav_order: 3
---

# Getting started

You need:

- An account on an ACE server.
- The client. There is no finished download yet, so [build it](https://github.com/Mag-nus/Mag-ACClient#building-and-running) with the [.NET 10 SDK](https://dotnet.microsoft.com/download). This guide writes only the programs' names: put their folder in front, or add it to your `PATH`.
- For a character that moves by itself or casts spells: the dat files.

## The dat files

The clients read two of the game's files: `client_portal.dat` and `client_cell_1.dat`. They belong to the game, so they don't come with the client. Take them from your own copy of it. A third, `client_local_English.dat`, is only for the names of titles.

Say where they are with `--dats <folder>`, or put them in a folder called `Dats` beside the built program.

Without them a character stands where the server puts it and casts nothing, and spells have numbers in place of names. The [scripting pages](scripting/index.md) say which functions need them.

## Where to go next

- [The terminal client](terminal.md), to play a character yourself.
- [The headless client](headless.md), to run one or many by script.
- [Scripting](scripting/index.md), to write a script. If Lua is new to you, start with [Lua in one page](scripting/lua.md).
