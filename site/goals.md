---
title: Goals
nav_order: 2
---

# Goals
{: .no_toc }

What these clients are for, and what decides how they are built.

1. TOC
{:toc}

## Build on ACE

[ACEmulator (ACE)](https://github.com/ACEmulator/ACE) already has most of what a client needs, because a server and a client have much in common. The clients use its shared code rather than write their own:

| From ACE | Does |
|---|---|
| `ACE.Entity`, `ACE.Common` | The game's types and numbers |
| `ACE.DatLoader` | Reads the game's dat files |
| `ACE.Networking` | The network protocol, for both sides of it |
| `ACE.Physics` | Moves a character, and keeps it out of walls |

Both projects gain from it. The code gets a second user that tries it from the other side, and what turns out wrong is [written up](https://github.com/Mag-nus/Mag-ACClient/blob/main/docs/ACE-ISSUES.md) so that it can be fixed in ACE too.

## Be the retail client, to the server

What goes over the wire is meant to match what the retail client sends: the same messages, in the same order, as often, and in the same form. Where ACE's server code and the retail client disagree about what a client does, the retail client is right.

That is checked against [notes on how the retail client works](https://github.com/Mag-nus/acclient-AI-RE) and against recordings of it playing on the retail servers.

How a client looks and is played is free to be new.

## One core, three clients

Everything but the screen is shared, so what one client learns to do, the others can do too.

| Client | For | Where it is |
|---|---|---|
| [Headless](headless.md) | Many characters at once: scripts, tests of a server, and load tests | Works |
| [Terminal](terminal.md) | Playing one character from a terminal | Works |
| Graphical | Playing one character as the game was played | Being written |

## Run anywhere

Windows and Linux now. The shared code stays clear of what only Windows has, which leaves the way open to the web and to phones later.

## Give scripts the fundamentals

A script should be able to do whatever a player can, one thing at a time. It can move, fight, cast, loot, trade and craft now. Jobs with clear bounds, such as finding the way to a town, are built in too.

What to do with them is left to you. A clever hunting macro is something to build on top, and the [ready-made scripts](scripting/samples.md) are samples to begin from.

## Help test servers

One process can hold many sessions at once, so a server's developers can see how it behaves under load, or have a script check that something still works.

## Keep it open, and keep the game's files out

The source is on [GitHub](https://github.com/Mag-nus/Mag-ACClient) under the AGPL 3.0, the license ACE has. The game's own files aren't in it: you use [those of your copy of the game](getting-started.md#the-dat-files).
