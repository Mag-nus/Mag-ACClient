---
title: Casting spells
parent: Scripting
nav_order: 11
---

# Casting spells

Casting, choosing the strongest spell that will do, and knowing what is still on a target.

| Function | Does |
|---|---|
| `cast(spell)` | Casts a spell that takes no target, or one on the character itself: `cast("Strength Self I")` |
| `cast(spell, target)` | Casts a spell on something: `cast("Flame Bolt I", world.nearest("monster"))` |
| `cast(spell, target, options)` | The same, with `{ timeout = 30 }` for how long to wait for the server's answer |
| `cast_wand(target, options)` | Casts the spell that is in the wand, orb or staff in the character's hand: `cast_wand(world.nearest("monster"))` |
| `magic.best(spell, options)` | The strongest spell of a kind that the character can cast now, as in `character.spells()`, or `nil` and why there is none. `magic.best("Flame Bolt")` is Flame Bolt I for a beginner and VI for somebody better. `{ chance = 0.8 }` is how likely it has to be to come off, and `{ mana = 100 }` the most it may cost |
| `magic.chance(spell)` | How likely a spell is to come off, from 0 to 1. Otherwise it fizzles |
| `magic.range(spell)` | How far it reaches, in meters |
| `magic.time_left(spell, target)` | How many seconds what the character cast on something still lasts there, 0 when it doesn't. A name without a level is any of the kind: `magic.time_left("Imperil Other", monster)`. Without a target it is `character.time_left` |
| `magic.components(name)` | How many components of a name the character carries: `magic.components("Prismatic Taper")`, or with a pattern, `magic.components("*Scarab")`. Without a name, a list of all: `name` and `count` |
| `magic.needs(spell)` | What a spell takes, as a list: `name`, `count` and `carried` |

A character that weakens a monster, unless that is on it already, and then attacks it:

```lua
local monster = world.nearest("monster")

if magic.time_left("Imperil Other", monster) == 0 then
    local weaken = magic.best("Imperil Other")
    if weaken then print(cast(weaken, monster)) end     -- true  landed, or true  resisted
end

local bolt, why = magic.best("Flame Bolt")
if bolt then cast(bolt, monster) else print(why) end
```

- **The character has to be in magic mode,** with a wand in hand: `combat.mode("magic")`. `cast` waits by itself until the character has drawn the wand.
- `spell` is a name, a pattern with `*`, the spell's number, or a spell that `magic.best` or `character.spells()` gave. Several spells can have one name; one that the character knows comes first, and then the lowest number. So write enough of the name: `"Incantation of Will*"` is the one for others, and `"Incantation of Will*Self"` the one for oneself.
- By name, the target is the first match the character carries, or else the nearest in the world. An item such as a piece of armor is a target too.
- It waits for the server's answer, which comes when the gestures are done: 3 s for most spells, up to 14 s for some.
- **`true` means the spell came off. What it did is a second value:** `"landed"`, `"resisted"`, or `"surpassed"` when something stronger of its kind is on the target already. It is nothing when the server hasn't said, as with a bolt that is still on its way, a portal or a recall. `combat.health()` has what a bolt did.
- Otherwise it returns `false` and why: the server's reason (`"YourSpellFizzled"`, `"YouDontHaveEnoughManaToCast"`, `"YoureTooBusy"`), `"timed out"`, or what the retail client says when it won't ask the server:
  - a spell the character doesn't know, or doesn't have one of each component for. With the school's focus, or the augmentation for it, those are the scarabs and prismatic tapers;
  - no target for a spell that needs one, or one it can't be cast on.
- **`"YoureTooBusy"`** is also the answer while the character [is at something else](index.md#when-two-things-compete), and for up to about 2 s after it took something from a corpse, while it stands up. Try again, as `hunt.lua` does.
- A target given for a spell on oneself, or for one without a target, is ignored, as in the retail client.
- A character that is walking stops first, as in the retail client.
- `cast` takes the [dat files](../getting-started.md#the-dat-files), which have the spells. `cast_wand` doesn't.
- **`magic.best` takes the strongest spell** that the character knows, has all the components and the mana for, and is likely enough to cast. `"Flame Bolt"`, `"Flame Bolt I"` and `"Flame Bolt VI"` all name the same kind, whatever the higher levels are called: Incantation of Flame Bolt is one of them too. Where a kind exists for oneself and for others, say which: `"Heal Self"`, `"Imperil Other"`. It doesn't count on Mana Conversion making a spell cheaper.
- **`magic.time_left` knows only what the character itself cast** since it logged in, on a creature, a player or an item. Somebody else's spells aren't in it, and the server says nothing when one is taken off early. Augmentations that make spells last longer aren't counted either.
- The retail client shows no chance. `magic.chance` is worked out as ACE does it, and retail's servers let about as many spells fizzle.
- **`cast_wand` is the retail client's button for the wand's own spell.** The character needs neither to know the spell nor to have components for it. An object's `spell` says which one is in it.
  - Some wands work on others, and some only on the character: without a target it is cast on the character. With the wrong one it returns `false`, and `"Select your target before using the White Virindi Wand"`, `"Cannot use the White Virindi Wand on yourself"` or `"You can't use the Casting Stein on what you don't own"`.
  - The server may want a skill for it: `false, "Your_IsTooLowToUseItemMagic"`. The `chat` event with that error has the skill in its `text`.
  - The character isn't stopped first, as it isn't by the retail client.
