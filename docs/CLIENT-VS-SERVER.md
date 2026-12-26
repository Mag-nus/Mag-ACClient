# Client and server code: what differs and what could be shared

ACE's rewritten libraries have one type for each packet, message and physics object, for a server and a client alike. What is left here are the types in `Source/Mag-ACClient.Core/` that do the same job as something of ACE's. This doc tracks each such pair, so the two can be unified later.

- **Keep it current.** Add a row when a new client type mirrors one of ACE's. Delete a row once the pair is unified.
- **Where ACE's code is:**
  - `Source/ACE.Networking`, `Source/ACE.Physics`, `ACE.Common`, `ACE.Entity` and `ACE.DatLoader`, copied here;
  - `../ACE/Source/ACE.Server`, which isn't in this repo. It still runs on its own network and physics code, and was read at `origin/master` `055a66c6a` and `fee6afb2d`.

## Same job, two implementations

### Beside the libraries

| Job | Client (Core) | ACE | How they differ |
|---|---|---|---|
| Property updates | `Networking/PropertyUpdate`, one reader for all of them | A definition for each in `ACE.Networking` | The client looks up the kind and reads the value in one place. It also reads the 16 removals, which ACE.Server never sends. The library has a definition for one of them. |
| Character creation | `Creation/CharacterCreator`, `Creation/CharacterName` | `PlayerFactory.Create` in `ACE.Server`, on a `CharacterCreateInfo` | The client holds the player's choices to the retail client's rules as they are made, and builds the request. The server checks the request that arrives and makes the character. Each reads the same table in the dat file. |
| Item moves | `Networking/ItemMove`, one shape for three events | `GameEventItemServerSaysContainId`, `GameEventWieldItem`, `GameEventItemServerSaysMoveItem` | The client reads each with the library and keeps one shape. |
| The client's own place without the dat files | `Movement/StandingCharacter`, `OwnPositionRules` | `ACE.Physics` in the client role, which `Movement/CharacterWorld` uses | Only for a client without the dat files: its character stands where the server puts it. |
| Going to an object | `Movement/Pursuit` | `MoveToManager` in `ACE.Physics`, which carries out the moves the server asks for | The manager moves the object and says nothing, because the server already knows. `Pursuit` goes where the client itself wants to: it presses the keys a player would, so the server is told as it is of a player who runs there. |
| Values with enchantments on them | `EnchantmentRules`, which `MaximumVitals` and `SkillRules` use | `CreatureVital`, `CreatureSkill`, `EnchantmentManager` in ACE.Server | The client works out what the retail client does, from what it was told. ACE works from the stored character. |
| Log output | `Logging` in `Mag-ACClient-cli` | `SerilogSetup` in ACE.Server | Both put Serilog behind `LogManager` and read `serilog.json`. ACE insists on the file and makes one from its example; the client ships one, and falls back to the console without it. The client's lines have each logger's name, and `-log-level` comes before the file's level. |

### State

| Data | Client (Core) | ACE.Server | How they differ |
|---|---|---|---|
| The objects a client knows | `ObjectTable`, `KnownObject` | `ObjectMaint`, over `WorldObject` | ACE keeps, for each player, which objects that player's client knows, to decide what to send, and mirrors the client's 25 s rule for forgetting them. The client's table follows what it was sent, and who holds each item. |
| The character | `CharacterState`, over the library's `AttributeState`, `VitalState`, `SkillState` and `Enchantment` | `Biota` in `ACE.Entity.Models`, behind `WorldObject`'s properties; `EnchantmentManager` | The same dictionaries by the same enums. ACE's is the stored character; the client's is what it has been told. The client keeps a spell's layers by the retail client's registry rules. |
| Options | `CharacterOptionNames`, `CharacterSettings` | `translateOptions` in `PlayerCommands`, `Player_Character.cs` | The same names. The client's are the flags' own, but for `HearPKDeaths`; ACE's map them to its `CharacterOption` names. |
| Commands | `Chat.Submit`, `ChatCommandTable` | `GameActionTalk`, `CommandManager` | Different sets. The client's are the retail client's own words. What it doesn't know reaches ACE as speech that starts with `@`. |
| Using things | `ItemUse`, `UseRules` | `Player_Use.cs` | The client makes the retail client's checks before it asks, and ACE makes some of them again. |
| The open corpse or chest | `GroundContainer`, `PackRules` | `Container`, `Corpse`, `Player_Inventory.cs` | ACE keeps who views a container and decides who may loot. The client keeps the one it has open, closes it when the character walks away, and chooses the pack or stack an item goes to. |
| The character's own corpses | `Corpses`, `Death` | `Player_Death.cs`, `Creature_Death.cs`, `Corpse` | ACE makes the corpse, chooses what goes on it and decides who may loot it. The client notes where the character died and what it wore, and finds the way back. |
| Books | `Books`, `Book` | `Player_Book.cs`, `Book` | ACE keeps the pages. The client asks for them one after the other. |
| Contracts | `Contracts`, `ContractState` | `ContractManager`, `ContractTracker` | ACE works a contract's stage out from the character's quests. The client takes it, and counts the times down. |
| Quests done | `QuestLog`, `SolvedQuest` | `QuestManager` | ACE keeps them. The client only reads the lines of its `/myquests`. |
| Houses | `Housing`, `RentPayment` | `Player_House.cs`, `HousePayment` | ACE takes the rent out of what is sent, smallest notes first. The client chooses what to send, so that no more goes than is owed. |
| Locks | `Locks` | `WorldObjects/Lock.cs`: `UnlockerHelper`, `LockHelper` | ACE decides whether a key fits and whether a lockpick does it, and uses the tool up. The client only picks what to try next, and goes by the server's word that the lock has opened. |
| Crafting | `Crafting`, `CraftAttempt` | `RecipeManager`, `ConfirmationManager` | ACE has the recipes, the chances and what is used up. The client uses one thing on another, answers the question by the chance in its text, and goes by the wording of what the server says came of it. |
| A vendor's shop | `Shop`, `ShopRules` | `Vendor`, `Player_Commerce.cs` | ACE holds the stock and has the last word on a sale. The client keeps what it was shown, works out the prices as the retail client does, and asks for nothing that the retail client wouldn't. The two round a price differently for several of one thing ([ACE-ISSUES.md](ACE-ISSUES.md), 26). |
| Raising and training | `Advancement`, `Stat` | `Player_Attributes.cs`, `Player_Vitals.cs`, `Player_Skills.cs` | The client works out what the points cost and asks for no more than the character can pay. ACE checks the sum and works the ranks out from it. |
| Stacks and salvage | `StackRules`, `Salvaging` | `Player_Inventory.cs`, `Player_Crafting.cs` | ACE decides what is moved and what is made. The client checks what the retail client checks first, and names the items the server left out, which ACE doesn't report. |
| Combat | `Combat`, `CombatRules` | `Player_Melee.cs`, `Player_Missile.cs`, `Player_Combat.cs` | ACE decides whether a blow lands and repeats the attack; the client only tracks its mode and whether an attack is out, and when the character is ready to shoot or has waited for its power bar. ACE has a wait of its own between blows. |
| Casting | `Spellcasting`, `SpellRules`, `SpellCatalog`, `SpellEffects` | `Player_Magic.cs`, `Player_Spells.cs`, `SpellFormula`, `SkillCheck`, `SpellLevelProgression` | Both work out a spell's components from the same dat table. The client checks only that it has one of each, and the kind of target, before it asks. ACE checks the rest and uses the components up. The chance to fizzle is ACE's formula. The client learns what a spell did from the chat, and finds a spell's levels in the dat table, where ACE has a list. |
| Trading | `Trade` | `Player_Trade.cs` | The client keeps the whole trade as the retail client does, because accepting sends it back, and closes it when the two are too far apart. ACE goes by its own `ItemsInTradeWindow`. |
| The fellowship | `Fellowship`, over the library's `GameEventFellowshipFullUpdate` and `Fellow` | `Entity/Fellowship.cs`, `Player_Fellowship.cs` | ACE decides who is in it and shares out the experience. The client keeps what it was told, and asks for nothing that the retail client's window has no button for at that moment. |
| The allegiance | `Allegiance`, over the library's `GameEventAllegianceUpdate` and `AllegianceData` | `WorldObjects/Allegiance.cs`, `AllegianceNode`, `Player_Allegiance.cs` | ACE holds the whole tree. The client knows the monarch, the patron, itself and its vassals, as it was told, and asks for nothing that the retail client's panel has no button for at that moment. |
| Running an allegiance | `AllegianceCommands` | `Player_Allegiance.cs` | ACE checks the office and changes the allegiance. The client asks, and reads what came of it from ACE's lines. |
| Friends, squelches, titles | `Friends`, `Squelches`, `Titles`, `TitleNames`, over the library's `FriendData`, `SquelchList` and `CharacterTitle` | `Player_Character.cs`, `SquelchManager`, `SquelchDB` | ACE keeps the lists, and leaves out the tells of the squelched. The client leaves out the rest, as the retail client does. A title's name comes from the dat files. |

## Different on purpose

These shouldn't be unified without a reason beyond tidiness.

- **The two ends of a connection.** `ClientProtocol` follows the retail client's timings, and `ServerConnection` ACE's. They share the packets, the fragments, the checksum keys and the store of sent packets.
- **Game event numbers.** The server numbers events and the client puts them back in order (`GameEventOrderer`). They are two halves of one mechanism.
- **Who moves an object.** A client's `PhysicsWorld` has the client role: it moves its own character and reports it, and everything else is where the server says. Each session has a world of its own, where a server has one.

## Candidates for unifying

1. **The other 15 property removals** as definitions in `ACE.Networking`. Only a client needs them, and only for retail captures.
2. **`Combat`, `ItemUse`, `Spellcasting` and `Inventory`'s retail rules** are read from the retail client, and ACE.Server has its own. Nothing was looked at beyond the table above.
