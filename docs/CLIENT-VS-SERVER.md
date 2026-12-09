# Client and server code: what differs and what could be shared

The client code in `Source/ACE.Networking/Client/` and `Source/Mag-ACClient.Core/` often does the same job as ACE's code with a type of its own. This doc tracks each such pair, so the two can be unified later.

- **Keep it current.** Add a row when a new client type mirrors one of ACE's. Delete a row once the pair is unified.
- **Where ACE's code is:**
  - `Source/ACE.Networking/Common/`: the transport, moved out of ACE.Server in phase 1 of the [migration](ACE.Networking-migration.md) and copied here;
  - the shared libraries `ACE.Common`, `ACE.Entity` and `ACE.DatLoader`;
  - `../ACE/Source/ACE.Server`, which isn't in this repo. It was read at `origin/master` `055a66c6a`.
- **Evidence.** Every row was read on both sides. [Candidates for unifying](#candidates-for-unifying) are judgments: nothing in ACE.Server that depends on these types was checked.

Three causes account for most of the rows:

1. The client reads from and writes to spans, and refuses a bad message without throwing. ACE reads and writes through `BinaryReader` and `BinaryWriter` over a `MemoryStream`.
2. Each side has only its own direction: the client reads what ACE.Server only writes.
3. ACE.Server's wire types hold server objects (`WorldObject`, `Player`, `Spell`, `House`), so a client can't use them.

## Shared today

- **Enums:** `PacketHeaderFlags`, `GameMessageGroup`, `GameMessageOpcode`, `GameEventType`, `GameActionType` and `NetAuthType` from `Common/`, and the flag and value enums in `ACE.Entity.Enum` (`PhysicsDescriptionFlag`, `WeenieHeaderFlag`, `ItemType`, the property enums and so on).
- **Checksums and keys:** `Hash32` and `ISAAC` from ACE.Common.
- **Logging:** `LogManager` from ACE.Common.
- **`GameMessage`:** `ClientConnection.Send` takes one.
- **Tests:** the test server builds packets with `ServerPacket` and reads the client's with `ClientPacket`. Test messages use `WriteString16L` and `WritePackedDword`.

## Same job, two implementations

### Transport

Client types are in `Client/Protocol/`. ACE's are in `Common/` unless ACE.Server is named.

| Job | Client | ACE | How they differ |
|---|---|---|---|
| Packet header, optional headers, checksums | `InboundPacket`, `PacketWriter` | `PacketHeader`, `PacketHeaderOptional`, `Packet`, `ClientPacket`, `ServerPacket` | The client's are ref structs over the datagram and cover every optional header, both ways. ACE's are classes over a stream, and `PacketHeaderOptional` parses only the headers a client sends. |
| Fragment header and reassembly | `InboundFragment`, `FragmentEnumerator`, `FragmentAssembler` | `PacketFragmentHeader`, `PacketFragment`, `ClientPacketFragment`, `MessageBuffer`, `ClientMessage` | The client copies fragments into one buffer per message. ACE keeps the fragment objects, then sorts and joins them. |
| Splitting and bundling what is sent | inside `ClientProtocol` | `MessageFragment`, `NetworkBundle`, `ServerPacketFragment`; `NetworkSession` in ACE.Server | |
| Size constants | `WireFormat` | `PacketHeader.HeaderSize`, `PacketFragmentHeader.HeaderSize`, `PacketFragment.MaxFragmentDataSize` | The same numbers, declared twice. |
| Checksum keys | `InboundSequenceTracker` | `SessionConnectionData`, with `CryptoSystem` from ACE.Common | The client ties each key to its sequence number and keeps the key of a missing packet. ACE accepts any of the next 256 keys. |
| Acks, NAKs, resends, time sync, echo, timeout | `ClientProtocol`, `SentPacketStore`, `RetailTiming` | `NetworkSession` in ACE.Server | See [Different on purpose](#different-on-purpose). |
| Order of waiting messages | `SendQueue`: retail's heap, where messages queued together don't leave in order | `NetworkBundle`; `NetworkSession` in ACE.Server | Not compared: how ACE.Server orders what it bundles wasn't read. |
| Handshake packets | `LoginRequest` writes; `ClientProtocol` reads the connect request | `Packets/PacketInboundLoginRequest` reads, `PacketOutboundConnectRequest` writes, and the rest of `Packets/` | Each side has one direction of each packet. |
| Counters | `ClientConnectionStatistics` | `NetworkStatistics` | Per connection, against static and process-wide. |
| States and close reasons | `ClientConnectionState`, `ClientSessionState`, `DisconnectReason` | `SessionState`, `SessionTerminationReason` in ACE.Server | Different lists; each describes its own role. |
| Log output | `Logging` in `Mag-ACClient-cli` | `SerilogSetup` in ACE.Server | Both put Serilog behind `LogManager` and read `serilog.json`, at the same package versions. ACE insists on the file and makes one from its example; the client ships one, and falls back to the console without it. The client's lines have each logger's name, and `-log-level` comes before the file's level. |

### Reading and writing fields

| Job | Client | ACE | How they differ |
|---|---|---|---|
| Strings with a 16-bit length | `MessageReader.ReadString16`, `MessageWriter.WriteString16`, `WireText` | `ReadString16L` in ACE.Common, `WriteString16L` in `Common/Extensions` | The client uses code page 1252 both ways, as retail does ([ACE.Networking](ACE.Networking.md#retail-client-behavior), Text), and gets the encoding from `CodePagesEncodingProvider.Instance` without registering it. ACE writes 1252 and reads UTF-8 ([ACE-ISSUES](ACE-ISSUES.md) #10). The login request still uses Latin-1 for the account and password. Only the client reads the 32-bit length form, and only the client counts padding from the start of the message. |
| Packed IDs and compressed counts | `MessageReader.ReadPackedDataId`, `ReadPackedClassId`, `ReadCompressedUInt32` | Readers in ACE.DatLoader (`ReadAsDataIDOfKnownType`, `ReadCompressedUInt32`); writers in `Common/Extensions` (`WritePackedDword`, `WritePackedDwordOfKnownType`) | The same rules. ACE's readers take a `BinaryReader`, and ACE.Networking doesn't reference ACE.DatLoader. |
| Hash table and list headers | `MessageReader.ReadTableCount`, `ReadCount` | `PackableHashTable`, `PackableList`, `PHashTable` in ACE.Server `Network/Structure` | ACE's only write. The client's refuse a count the message can't hold. |
| Building a message | `MessageWriter`, `LoginMessages` | `GameMessage` | The client writes into the caller's buffer. ACE makes a stream and a writer for each message. |
| Reading a message | `MessageReader` | `ClientMessage.Payload` | The client marks a short message as refused and carries on. ACE's reader throws past the end. |
| Object IDs | `uint` | `ACE.Entity.ObjectGuid` | |

### World objects

Client types are in `Client/Messages/`.

| Data | Client | ACE | How they differ |
|---|---|---|---|
| Position | `WorldPosition` | `Position` and `Frame` in ACE.Entity; `Position` and `Frame` in `ACE.DatLoader.Entity`; `PropertiesPosition` in `ACE.Entity.Models` | ACE already has three. The client's is an immutable struct. `ACE.Entity.Position` is a mutable class that works out the landblock and cell again when it is set, and has its own reader and writer. |
| Position update | `PositionUpdate` | `PositionPack` in ACE.Server `Network/Structure` | ACE's holds a `WorldObject` and only writes. |
| Appearance | `ObjectAppearance`, `SubPaletteChange`, `TextureChange`, `AnimPartChange` | `ObjDesc`, `SubPalette`, `TextureMapChange`, `AnimationPartChange` in `ACE.DatLoader.Entity`; `ObjDesc` in ACE.Entity with `PropertiesPalette`, `PropertiesTextureMap`, `PropertiesAnimPart` | DatLoader's reads the same bytes into the same units as the client's, from a `BinaryReader`, and doesn't check the version byte. ACE.Entity's is what `WorldObject.SerializeModelData` writes from; it holds a palette's offset and length in the wire's units of 8 colors, where the other two hold colors. |
| Physics description | `PhysicsDescription` | None: `WorldObject.SerializePhysicsData` writes from the object | |
| Weenie description | `WeenieDescription` | None: `WorldObject.SerializeCreateObject` writes from the object | |
| Sequences | `ObjectSequences` | `Sequence/SequenceType`, `SequenceManager` in `Common/` | The same nine in the same order: named values in the client, enum values 0 to 8 in ACE. |
| House restrictions | `HouseRestrictions` | `RestrictionDB` in ACE.Server `Network/Structure` | ACE's is built from a `House` and only writes. |
| The objects a client knows | `ObjectTable`, `KnownObject`, in `Mag-ACClient.Core` | `ObjectMaint` in ACE.Server `Physics/Common`, over `WorldObject` | ACE keeps, for each player, which objects that player's client knows, to decide what to send, and mirrors the client's 25 s rule for forgetting them. The client's table follows what it was sent, and who holds each item. |
| Sequence numbers | `ObjectSequences.IsNewer` | `SequenceManager` in `Common/Sequence` | ACE issues the numbers; whether it also compares them wasn't read. |
| Movement data | `MotionData`, `MotionAction`, `MotionUpdate` | `MovementData`, `InterpretedMotionState`, `MotionItem`, `MoveToObject`, `MoveToPosition`, `MoveToParameters`, `TurnToObject`, `TurnToHeading` and `TurnToParameters` in ACE.Server `Network/Motion/`; `GameMessageUpdateMotion` | The client reads into one flat type; ACE has a class for each part and only writes. ACE sends no stance ahead of the state for a peaceful character ([ACE-ISSUES](ACE-ISSUES.md) #13). |
| State, parent and appearance updates | `StateUpdate`, `ParentUpdate`, `AppearanceUpdate` | `GameMessageSetState`, `GameMessageParentEvent`, `GameMessageObjDescEvent` | The client reads; ACE writes from a `WorldObject`. |
| The client's own movement state and position | `MovementMessages.WriteStandingStill`, `WritePositionReport` | `MoveToState` and `RawMotionState` in ACE.Server `Network/Motion/`; `GameActionAutonomousPosition` | The client writes the one case of standing still, and its position. ACE reads every case, into types that hold a `WorldObject`, and reads the position report inline. |

### The player's character

| Data | Client | ACE | How they differ |
|---|---|---|---|
| Attributes, vitals, skills | `AttributeState`, `VitalState`, `SkillState` | `PropertiesAttribute`, `PropertiesAttribute2nd`, `PropertiesSkill` in `ACE.Entity.Models` | The same fields under other names. ACE's are mutable classes, made for storage. A skill's last use is sent as seconds before the message, which is how the client keeps it. |
| Enchantments | `Enchantment`, `EnchantmentRegistry` | `PropertiesEnchantmentRegistry` in `ACE.Entity.Models`; `Enchantment` and `EnchantmentRegistry` in ACE.Server `Network/Structure` | The same fields. ACE.Server's hold a `WorldObject` and a `Spell`, are built from a `Player`, and only write. |
| Player description | `PlayerDescription` | `GameEventPlayerDescription` in ACE.Server | ACE writes from the `Player`. Its flags for the parts are private enums (`DescriptionPropertyFlag`, `DescriptionVectorFlag`). The client has them as private constants. |
| Options | `PlayerOptions`, `Shortcut`, `GameplayOptionsReader` | `GameActionSetCharacterOptions`, `Structure/Shortcut` and `Enum/GenericQualitiesPackHeader` in ACE.Server | ACE reads the client's copy of the same structure. It stores gameplay options as the bytes left in the message; the client has to find where they end. |
| Options' names | `CharacterOptionNames`, in `Mag-ACClient.Core` | `translateOptions` in ACE.Server `Command/Handlers/PlayerCommands` | The same names. The client's are the flags' own, but for `HearPKDeaths`; ACE's map them to its `CharacterOption` names. |
| Carried and worn lists | `InventoryEntry`, `EquippedEntry` | None: written inline | |
| A container's contents | `ContainerContents` | `GameEventViewContents` in ACE.Server | The client reads; ACE writes from a `Container`. |

### Chat

Client types are in `Client/Messages/`. ACE's are in ACE.Server `Network/`, read at `fee6afb2d`.

| Data | Client | ACE | How they differ |
|---|---|---|---|
| Speech | `HeardSpeech` | `GameMessageHearSpeech`, `GameMessageHearRangedSpeech` | The client reads both into one type; ACE writes. |
| Emotes | `HeardEmote` | `GameMessageEmoteText`, `GameMessageSoulEmote` | The same. |
| Tells | `HeardTell` | `GameEventTell` | The client reads; ACE writes. |
| Channel broadcasts | `ChannelBroadcast` | `GameEventChannelBroadcast` | The client reads; ACE writes. |
| Server text | `ServerText`, `TransientText`, `PopupText` | `GameMessageSystemChat`, `GameEventCommunicationTransientString`, `GameEventPopupString` | The client reads; ACE writes. |
| Errors | `ErrorNotice` | `GameEventWeenieError`, `GameEventWeenieErrorWithString` | The client reads both into one type. |
| What the client says | `ChatMessages` | `GameActionTalk`, `GameActionTell`, `GameActionTalkDirect`, `GameActionEmote`, `GameActionSoulEmote`, `GameActionChatChannel` | The client writes the arguments; each ACE handler reads them inline and acts. |
| Chat rooms | `TurbineChat` (reads all three kinds, writes the request), `ChatRoomList` | `GameMessageTurbineChat` (writes the event and the response), `TurbineChatHandler` (reads the request), `GameEventSetTurbineChatChannels` | Each side has half. ACE's sizes differ from retail's ([ACE-ISSUES](ACE-ISSUES.md) #11), so the client's reader doesn't check them. |
| One line of chat | `ChatMessage`, `ChatKind`, in `Mag-ACClient.Core` | None | ACE sends each kind from where it arises. |

### Properties and inventory

| Data | Client | ACE | How they differ |
|---|---|---|---|
| Property updates | `PropertyUpdate`, one reader for all 46 | 20 classes, `GameMessagePrivateUpdate*` and `GameMessagePublicUpdate*` | ACE has a class for each message it sends, and sends no removals. Each takes the sequence from the object's `SequenceManager`. |
| Sequence check | `PropertyUpdate.IsStale` | None | ACE issues the numbers and doesn't compare them. |
| The character's values now | `CharacterState`, in `Mag-ACClient.Core` | `Biota` in `ACE.Entity.Models`, behind `WorldObject`'s properties | The same dictionaries by the same enums. ACE's is the stored character; the client's is what it has been told. |
| Item moves | `ItemMove`, one reader for three events | `GameEventItemServerSaysContainId`, `GameEventWieldItem`, `GameEventItemServerSaysMoveItem` | ACE writes each from a `WorldObject`. |
| Removal, pickup, stack size | `ItemRemoved`, `ObjectPickup`, `StackSizeUpdate` | `GameMessageInventoryRemoveObject`, `GameMessagePickupEvent`, `GameMessageSetStackSize` | The client reads; ACE writes. |
| Item requests | `InventoryMessages`, `ItemMoveFailed`; `Inventory` in `Mag-ACClient.Core` | `GameActionPutItemInContainer`, `GameActionGetAndWieldItem`, `GameActionDropItem`, `GameEventInventoryServerSaveFailed` | The client writes the arguments and reads the refusal; each ACE handler reads inline and acts. The client makes one request at a time, as retail does. |
| Spell and enchantment events | `MagicUpdate`, one reader for ten events | `GameEventMagicUpdateSpell`, `GameEventMagicRemoveSpell`, `GameEventMagicUpdateEnchantment` and the other `GameEventMagic*` classes | ACE has a class for each event. The registry's rules are in `CharacterState`; ACE's are in `EnchantmentManager`, on the stored character. |
| Appraisal | `Appraisal`, `AppraisedArmor`, `AppraisedCreature`, `AppraisedWeapon`, `AppraisedHook` | `AppraiseInfo`, `ArmorProfile`, `CreatureProfile`, `WeaponProfile`, `HookProfile`, `ArmorLevel` in ACE.Server `Network/Structure`; `GameEventIdentifyObjectResponse` | The same parts in the same order. ACE's build themselves from a `WorldObject` and only write. |
| Yes-or-no questions | `ConfirmationRequest`, `ConfirmationDone`, `ConfirmationMessages` | `GameEventConfirmationRequest`, `GameEventConfirmationDone`, `GameActionConfirmationResponse`, and `ConfirmationManager` with its `Confirmation` classes | The client reads the question and writes the answer; ACE keeps what each question was about, to act on the answer. Both use ACE.Entity's `ConfirmationType`. |
| Using things | `InventoryMessages.Use` and `UseWithTarget`, `UseDone`; Core's `ItemUse` | `GameActionUseItem`, `GameActionUseWithTarget`, `GameEventUseDone`; `Player_Use.cs` | The client writes what ACE reads and reads what ACE writes. The client makes the retail client's checks before it asks, and ACE makes some of them again. ACE also ends a spell cast with `GameEventUseDone`. |
| Combat | `CombatMessages`, `AttackDone`, `HealthUpdate`; Core's `Combat` | `GameActionChangeCombatMode`, `GameActionTargetedMeleeAttack`, `GameActionCancelAttack`, `GameActionQueryHealth`, `GameEventAttackDone`, `GameEventUpdateHealth`; `Player_Melee.cs`, `Player_Combat.cs` | The client writes what ACE reads and reads what ACE writes. ACE decides whether a blow lands and repeats the attack; the client only tracks its mode and whether an attack is out. |
| Trading | `TradeUpdate`, `TradeMessages`; Core's `Trade` | `GameEventRegisterTrade`, `GameEventAddToTrade`, `GameEventAcceptTrade` and the other trade events, `GameActionAcceptTrade`; `Player_Trade.cs` | The client reads what ACE writes, and keeps the whole trade as the retail client does, because accepting sends it back. ACE reads the acceptance's first six fields and uses none: it goes by its own `ItemsInTradeWindow`. Both use ACE.Entity's `TradeSide`. |
| Word of the character's death | `VictimNotification` | `GameEventVictimNotification` | The client reads the one string ACE writes. |

### Login

| Data | Client | ACE.Server | How they differ |
|---|---|---|---|
| Character list, server name | `CharacterList`, `CharacterIdentity`, `ServerInfo` | `GameMessageCharacterList`, `GameMessageServerName` | The client reads; ACE writes. |
| Dat check | `DatIterations`, `LoginMessages.WriteInterrogationResponse` | `GameMessageDDDInterrogation`, `DDDHandler` | The client writes the answer; ACE reads it. |
| Enter world, game action wrapper | `LoginMessages` | `CharacterHandler`, `GameActionPacket` | The same. |
| Character errors | A number, in `LoginRejectedException.ErrorCode` | `CharacterError` in `Network/Enum` | The enum isn't in a shared library. |
| Creating a character | `CharacterCreation` (writes and reads), `CharacterCreateResponse` | `CharacterCreateInfo` and `Appearance` in ACE.Entity (read only), `GameMessageCharacterCreateResponse` | The same fields in the same order under other names. ACE doesn't read the sum at the end. A test has ACE's reader read the client's writer. |
| Deleting, logging off | `LoginMessages.WriteDeleteCharacter`, `WriteLogOff` | `CharacterHandler.CharacterDelete`, `CharacterLogOff` | The client writes; ACE reads inline. Both take the character to delete by its place in the list. |
| Teleports | `OwnPositionRules`, and the session's answers | `Player.Teleport`, `GameMessagePlayerTeleport` | ACE says a teleport is coming and sends one position. The client follows retail's rules for its own position, which ACE has no need of. |
| Commands | `Chat.Submit`, `ChatCommandTable`, in `Mag-ACClient.Core` | `GameActionTalk`, `CommandManager` | Different sets. The client's are the retail client's own words. What it doesn't know reaches ACE as speech that starts with `@`, which `GameActionTalk` hands to `CommandManager`. |

## Different on purpose

These shouldn't be unified without a reason beyond tidiness.

- **The connection engine.** `ClientProtocol` has no socket and no clock, so tests drive it on a clock they control, and `ClientConnection` is a thin shell around it. `NetworkSession` is tied to `Session`, `WorldManager` and the server's timers. The client was written this way by request, not to match ACE.Server's style.
- **Timings and limits.** The client's come from the retail client; ACE's are a server's.
  - Time sync: the client queues one every 3 s, ACE every 20 s.
  - NAK repeat: 0.6 s against 1 s.
  - NAK list: 114 sequences against 115.
  - Receive timeout: 140 s against the server's configured session timeout.
- **Game event numbers.** The server numbers events (`Session.GameEventSequence`) and the client puts them back in order (`GameEventOrderer`). They are two halves of one mechanism.
- **Sockets.** The client has one socket for one server. ACE listens on two ports for every client.

## Candidates for unifying

Roughly smallest first. Each says what it would take, as far as it was looked at.

1. **Size constants.** `WireFormat` could take the ones it shares from `Common/`.
2. **Enums into a shared library:** `CharacterError`, `GenericQualitiesPackHeader`, and the player description's part flags made public. The client then drops its constants and its bare error number.
3. **Strings: one encoding.** Retail's is the system code page, 1252 in practice, and the client now reads and writes it. What is left is ACE's reader (#10), and the login request's Latin-1.
4. **Packed IDs and compressed counts.** One set of rules, now in ACE.DatLoader (read), `Common/Extensions` (write) and `MessageReader` (read). Sharing the readers needs either a span-based home that ACE.DatLoader can use too, or a reference from ACE.Networking to ACE.DatLoader.
5. **Appearance.** ACE has two families already, and the client adds a third. DatLoader's is the closest match to the client's.
6. **Small value types** (attributes, vitals, skills, enchantments): the client could fill ACE.Entity's `Properties*` classes. Against it: they are mutable classes, so one allocation each, and their names are storage names.
7. **Position.** Converting between `WorldPosition` and `ACE.Entity.Position` is a few lines and may be all that is needed. Replacing one with the other isn't small: `ACE.Entity.Position` changes its own landblock when set.
8. **One field reader and writer.** `MessageReader` and `MessageWriter` could move to `Common/`, for ACE.Server's handlers to take up over time.
9. **One type per message, with both a reader and a writer.** ACE.Server would fill, say, an `ObjectCreate` from a `WorldObject` and write it, and the client would parse the same type. This is the only route that removes the world-object and character rows above, since ACE.Server has no types for most of them. It would also let the tests check each reader against ACE's own writer; today `TestMessages` builds the server's messages by hand, because ACE.Server isn't in this repo.
10. **The transport.** The migration plan's phase 3 expected the client to extend `PacketHeaderOptional` and a role-neutral `NetworkConnection`. The client code took its own route instead, so there are two packet readers and writers and two reliability engines. Unifying them means one side adopting the other's.
