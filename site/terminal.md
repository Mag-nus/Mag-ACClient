---
title: Terminal client
nav_order: 4
---

# The terminal client
{: .no_toc }

`Mag-ACClient-tui` plays one character on a full screen of windows, in a terminal on Windows or Linux.

<p><a href="{{ '/assets/images/terminal-client.svg' | relative_url }}"><img src="{{ '/assets/images/terminal-client.svg' | relative_url }}" alt="The terminal client: what is nearby on the left, chat in the middle, and an examined Drudge Skulker on the right"></a></p>

1. TOC
{:toc}

## Start it

```sh
Mag-ACClient-tui --host play.example.com:9000 --account myaccount --password mypassword --dats "C:\AC"
```

It shows the account's characters. Up and Down pick one, and Enter goes into the world with it. `--character "My Character"` skips the list.

It takes the [headless client's arguments](headless.md#all-arguments), without the three for many accounts: `--accounts`, `--clients` and `--launch-delay`.

## The windows

| Window | Shows |
|---|---|
| Vitals | Health, stamina, mana and level |
| Status | Where the character is: map coordinates outdoors, the cell indoors, and the heading |
| Dashboard | Five tabs: what is nearby, what is carried, the character, spells, what is worn |
| Chat | Three views: everything, chat only, and the client's log. What the character has squelched isn't shown |
| Context | What the server tells of the object last examined |
| Target bar | The account, the character and the server, and the object last examined with its health |
| Input | The line you type |
| Network | Whether the connection is up, and the traffic each way |

Nearby things have a letter for their kind: `P` player, `M` monster, `N` NPC, `V` vendor, `O` portal, `L` lifestone, `D` door, `C` container, `I` item.

## Keys

| Key | Does |
|---|---|
| Enter | Goes to the input line, and sends what is typed there |
| Esc | Leaves the input line. Elsewhere it forgets the object last examined |
| Tab, Shift+Tab | The next window, or the one before |
| Up, Down, PgUp, PgDn, Home, End | Move the cursor, or scroll |
| 1 to 5 | The dashboard's tabs. In the chat window, 1 to 3 are its views |
| E | Examines what the cursor is on |
| F, D | Picks up an item nearby. Drops one that is carried |
| Up, Down on the input line | What you typed before |
| Ctrl+Q | Asks whether to leave |

The window with the keyboard has a double yellow border.

## What you can type

A line goes where the retail client would send it: said aloud, or a command such as `/tell Bob, hi`, `/f hello`, `/lifestone`, or `@acehelp` for the server. Of the retail client's commands, chat and the recalls work, and some others don't yet.

These are the client's own:

| Command | Does |
|---|---|
| `/script <file>` | Runs a [script](scripting/index.md), in place of the one that is running |
| `/script -stop` | Stops it |
| `/script` | Says how it is doing |
| `/logout` | Goes back to the character list |
| `/quit` | Leaves |

On the character list, `/` opens a line for them. A script started there can [go through your characters](scripting/multiboxing.md).

The server's questions come up in a box: Enter accepts, Esc declines. A running script can answer them first.

## Arrange the windows

`tui.json`, beside the program, says where the windows go. A copy in the folder you start from comes first. It is read when the client starts.

It lists layouts, and the first one that the screen fits is used. A layout is a window, or a row or column of them:

```json
{
  "layouts": [
    {
      "minWidth": 100,
      "root": {
        "direction": "column",
        "children": [
          { "window": "vitals", "height": 3 },
          {
            "direction": "row",
            "children": [
              { "window": "dashboard", "percent": 40 },
              { "window": "chat" }
            ]
          },
          { "window": "input", "height": 3 }
        ]
      }
    }
  ]
}
```

**A layout** has a `root`, and when to use it: `minWidth`, `minHeight`, or `widerThan`, for a screen more than so many times as wide as it is tall. The last one is used when none fits.

**A row or column** has a `direction`, `row` or `column`, its `children`, and `spacing`, the empty cells between them.

**How big a piece is:**

| Setting | Is |
|---|---|
| `size`, or `width` in a row and `height` in a column | So many cells |
| `percent` | A share of the whole, from 0 to 100 |
| `proportion` | A share of what the others leave. 1 if nothing is given |
| `min`, `max` | Limits on any of those |

**How a window is framed** goes in a `windows` part of the file, by the window's name:

| Setting | Is |
|---|---|
| `border`, `focusedBorder` | `plain`, `rounded`, `double`, `thick` or `none`. The second is for when it has the keyboard |
| `borderSides` | `all`, or `top` for a line above it alone |
| `margin`, `padding` | Empty cells outside and inside the border: one number, or `top`, `right`, `bottom` and `left` |
| `title` | A title of your own |

The names are `vitals`, `status`, `dashboard`, `chat`, `context`, `target`, `input` and `network`.
