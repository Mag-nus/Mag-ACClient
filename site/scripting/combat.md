---
title: Fighting
parent: Scripting
nav_order: 10
---

# Fighting

Attacks in melee and with missiles. Spells are on [a page of their own](magic.md).

| Function | Does |
|---|---|
| `combat.mode()` | The character's combat mode: `peace`, `melee`, `missile` or `magic` |
| `combat.mode(name)` | Changes it, once the character has finished a change, a cast or a shot it is still busy with. Returns `true`, or `false` and what the retail client says, such as "You can't enter missile mode while wielding the Mace" |
| `combat.attack(creature, options)` | Attacks from where the character stands, in melee or missile mode, and waits until the attack is over. Returns whether a blow was struck, the server's last word, how many blows the server reported on, landed or evaded, and how many missiles hit something else, such as a wall |
| `combat.health()` | How much of its health the creature last attacked has left, from 0 to 1, or `nil` if the server hasn't said |
| `combat.kills()` | How many times the server has told the character it killed something, since it entered the world. The `kill` event says when |
| `combat.cancel()` | Tells the server to stop the attack |
| `combat.peace_when_idle(seconds)` | Goes into peace mode whenever the character has neither fought nor been attacked for that long. The next `combat.attack`, `cast` or `cast_wand` draws the weapon again first. `false` ends it |

- `options` may have `height` (`"high"`, `"medium"`, `"low"`; medium if not given), `power` (0 to 1; 0.5 if not given; `accuracy` is the same thing by its name in missile mode) and `timeout` (20 if not given): the seconds an attack may go on with no blow reported. A fight in which blows keep coming is left to go on. `chase = true` has the character go after the creature (below).
- **One attack is usually one creature.** A character set to repeat its attacks (`character.option("AutoRepeatAttack")`), as a new one is, is kept attacking by the server until the creature is dead or out of reach. ACE ends every attack with the error `ActionCancelled`, so that word alone doesn't mean it failed.
- **A dead creature** has `combat.health()` at 0 when the attack ends. Its body stays a while and still looks like a creature, and an attack on it ends at once with no blow.
- **`combat.kills()` can be more than the attacks made:** a weapon that sweeps kills creatures beside its target.
- **The character stays where it is.** It turns to the creature and strikes at what is within reach, which is 4 m on an ACE server (its `StickyDistance`). It doesn't go after one that is further off, or out of sight: that is `false, "The target is out of reach"`. When a creature walks out of reach during a fight, the attack is over. Against one that shoots from further off, a character with a melee weapon has to chase or leave.
  - The retail client's character is drawn up to its target with each blow, and runs to one out of reach. With this it does neither, which is the client's own doing. The server isn't told of it: it only hears that the character stands where it stood.
  - Drawing a weapon or putting it away can still move it a little, as in the retail client: 40 cm with a sword, there and back.
- **With `chase = true`** it goes to the creature, around walls and through doors as `movement.go_to` does, and again each time the creature moves off, until one of the two is dead, `combat.cancel()`, or three attacks in a row that strike nothing. Its blows draw it up to the creature. It takes the [dat files](../getting-started.md#the-dat-files).

```lua
combat.mode("melee")
combat.peace_when_idle(5)       -- put the weapon away 5 seconds after a fight

while true do
    local monster = world.nearest("monster")
    if monster and monster.distance < 4 then combat.attack(monster) end
    sleep(0.5)
end
```

- **Peace mode is for recovering.** On an ACE server health and stamina come back twice as fast in it as in any combat mode, as long as the character doesn't run. Mana comes back at the same rate in both.
  - Idle is: no attack or spell going on, and for that many seconds none that ended, no blow or spell that hit, missed or was resisted, and no change of mode.
  - It is for the character and not for one script, and lasts until it leaves the world. `combat.mode("peace")` is left as it is: only a weapon that was put away for idling is drawn again by itself. That takes 2 s.
- **An attack doesn't break off what the character is doing.** While it picks something up, uses something or casts, the answer is `false, "YoureTooBusy"`. See [When two things compete](index.md#when-two-things-compete).
- A character not set to repeat strikes one blow, and the attack is over when the server says so.
- **In melee the character stops and the attack goes out `power` seconds later,** the time the retail client's power bar takes to get there. With a weapon in each hand the bar takes 0.8 of that. A `power` of 0 goes out at once. `combat.cancel()` or another combat mode before then means that nothing is sent.
- Attack only once the character has had time to draw its weapon after `combat.mode("melee")`: the server refuses an attack made at once. 2 s is enough. In missile mode there is no need to wait.
- **With a bow, a crossbow, an atlatl or thrown weapons,** `combat.mode("missile")` and then `combat.attack` do what the retail client does when its player holds the attack key:
  - The character stops. The attack is sent once it stands with its weapon drawn and loaded, and then for `accuracy` seconds more, the time the retail client's bar takes. If it isn't ready within 10 s, the answer is `false, "The character didn't get ready to shoot."`.
  - The distance is the server's to judge. Too far is `false, "MissileOutOfRange"`.
  - With nothing to shoot nothing is sent, and the answer is `false, "You are out of ammunition!"`. When the last arrow goes during an attack, the last word is `"YouAreOutOfAmmunition"`, and the server has taken the character out of combat: put on more with `inventory.equip`, and go into missile mode again.
  - Shots that all hit a wall don't keep an attack going: at the timeout it is `false, "timed out"`, and the fourth value says how many did. An attack that times out, in melee too, first waits up to 3 s for the server to end it.
- A spell is cast with [`cast`](magic.md).
