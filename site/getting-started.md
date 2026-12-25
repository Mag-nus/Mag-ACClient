---
title: Getting started
nav_order: 2
---

# Getting started
{: .no_toc }

From nothing to a character in the world, and a first script.

1. TOC
{:toc}

## What you need

- The [.NET 10 SDK](https://dotnet.microsoft.com/download).
- An account on an ACE server.
- For a character that moves by itself or casts spells: the dat files from your own copy of the game.

### The dat files

The clients read two of the game's files: `client_portal.dat` and `client_cell_1.dat`. They belong to the game, so they don't come with the client.

Say where they are with `--dats <folder>`, or put them in a folder called `Dats` beside the built program.

Without them a character stands where the server puts it and casts nothing, and spells have numbers in place of names. The [scripting pages](scripting/index.md) say which functions need them.

## Build it

```sh
git clone https://github.com/Mag-nus/Mag-ACClient.git
cd Mag-ACClient
dotnet build -c Release Source/Mag-ACClient-tui
dotnet build -c Release Source/Mag-ACClient-cli
```

The programs are then in `Source/Mag-ACClient-tui/bin/Release/net10.0` and `Source/Mag-ACClient-cli/bin/Release/net10.0`. The examples in this guide write only their names: put the folder in front, or add it to your `PATH`.

## Enter the world

With the terminal client:

```sh
Mag-ACClient-tui --host play.example.com:9000 --account myaccount --password mypassword --dats "C:\AC"
```

It shows the account's characters. Pick one with the arrow keys and press Enter. Then type to talk, as in the game: `/tell Bob, hi`. Ctrl+Q leaves.

[The terminal client](terminal.md) has the keys and the windows.

## Run a first script

`scripts/testing/look-around.lua` logs what a character sees, and logs out:

```sh
Mag-ACClient-cli --host play.example.com:9000 --account myaccount --password mypassword --character "My Character" --script scripts/testing/look-around.lua
```

A script's path is from the folder you are in.

## Write your own

Save this as `hello.lua`, and give it in place of the script above:

```lua
print(character.name() .. " is level " .. character.level())

for _, thing in ipairs(world.objects({ within = 30 })) do
    print(thing.kind, thing.name, string.format("%.0f m", thing.distance))
end

on("chat", function(message)
    if message.kind == "tell" then
        chat.tell(message.sender, "I'm a script. Back later!")
    end
end)
```

It keeps running, because it listens to chat. `/quit` ends it.

[Scripting](scripting/index.md) goes on from here. If Lua is new to you, start with [Lua in one page](scripting/lua.md).
