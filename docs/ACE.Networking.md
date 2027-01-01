# ACE.Networking

The network protocol library for Asheron's Call, `Source/ACE.Networking`, for a server and a client alike. It was written in ACE (PR #4608), with the client role carried over from this repo, and is copied here. Its design, its open items and what differs from ACE.Server are in `../ACE/PR-networking-rewrite.md`.

This doc has the [retail client's behavior](#retail-client-behavior), which the client role follows, and [what this repo adds](#client-code): the session on top of a connection. Code comments cite the retail function a behavior comes from, e.g. `// retail: ClientNet::LogonUseTime`.

## Optional header fields

Fields follow the packet header in ascending bit order. **Client** shows what the client must do to talk to ACE: read what ACE sends (R), write what ACE reads (W). Fields marked — are parsed only so the rest of the packet stays aligned. Sizes come from aclogview's `PacketHeaders.cs`. The retail details are in acclient-AI-RE `02-networking.md` §2.

Retail never sends `0x400`. It sends an empty `0x8000` when logging off (`ClientNet::LogOffServer`), which ACE calls Disconnect. acclient-AI-RE §2 says `0x8000` is never sent; that's wrong.

| Flag | Bit | Bytes | Client |
|---|---|---|---|
| ServerSwitch | 0x100 | 8 | R/W |
| LogonServerAddr | 0x200 | 16 | — |
| (unnamed) | 0x400 | 0 | — |
| Referral | 0x800 | 32 | R |
| RequestRetransmit (NAK) | 0x1000 | 4 + 4 per sequence | R/W |
| RejectRetransmit | 0x2000 | 4 + 4 per sequence | R/W |
| AckSequence | 0x4000 | 4 | R/W |
| (unnamed; ACE: Disconnect) | 0x8000 | 0 | W |
| LoginRequest | 0x10000 | rest of packet | W |
| WorldLoginRequest | 0x20000 | 8 | W |
| ConnectRequest | 0x40000 | 32 | R |
| ConnectResponse | 0x80000 | 8 | W |
| NetError | 0x100000 | 8 | — |
| NetErrorDisconnect | 0x200000 | 8 | R/W |
| CICMDCommand | 0x400000 | 8 | W |
| TimeSync | 0x1000000 | 8 | R/W |
| EchoRequest | 0x2000000 | 4 | R/W |
| EchoResponse | 0x4000000 | 8 | R/W |
| Flow | 0x8000000 | 6 | W |

## Retail client behavior

What the client role must do on the wire. Source: `../acclient-AI-RE/2013-09 11.4186/docs/02-networking.md`; the 2015 build is the same unless that repo's doc 13 says otherwise.

**Login and connect**

1. **LoginRequest** to port P (ACE default 9000):
   - seqID 0, recID 0, iteration 0, flags `0x10000`, plain checksum.
   - Body: version `"1802"`, the length of what follows, auth type 2 (account and password), auth flags 0, the Unix time, the account, 4 zero bytes, then the password with a length before it (`CLogonHeader::CreateFromData`, `NetAuthenticator::StreamPack`).
   - Resent every 2.0 s, at most 20 times (`ClientNet::LogonUseTime`).
2. **ConnectRequest** arrives from P with seqID 0: server time, cookie, the client's net ID, OutgoingSeed, IncomingSeed. Its header carries the server's ID and `iteration_`, which every later packet in either direction repeats.
3. **ConnectResponse** (the cookie) goes to **P + 1**, with the client's net ID as recID. It's resent every 0.333 s until any other packet arrives (`SendConnectAck`, `ClientNet::ProcessConnection` state 4). Everything else is still sent to P. The server sends from P + 1 from then on.
4. **Encrypted checksums** from then on. Only the checksum is encrypted; payloads are plaintext.
   - Outgoing packets are signed with `ISAAC(IncomingSeed)`.
   - Incoming packets are verified with `CryptoSystem(OutgoingSeed)`.
   - The seed names are from the server's side.
   - Each new seqID takes the next key from the generator, starting with seqID 2 (`CryptoSystem::EncryptData`).

**Reliability**

- While any sequence is missing, a NAK goes out every 0.6 s; otherwise a PAK (AckSequence) every 2.0 s (`ClientNet::ProcessConnection`, `EnqueueNaks`, `EnqueuePak`).
  - The two share one timer, kept on the server's clock. The first TimeSync moves that clock a long way, so the first PAK follows it at once.
  - A NAK lists the lowest missing sequences, 114 at most (`ReceiverData::GetNaks`; captures).
  - A PAK carries the highest seqID received.
- A plain-checksum packet repeats the last seqID its sender used. If that is newer than the highest received, that sequence is still to come, and counts as missing (`SharedNet::ProcessNewestSeqNum`).
- A missing packet's key is kept until it arrives, so a late or resent packet still verifies (`ReceiverData::AddNakked`).
- When the server NAKs a sequence, the client resends that packet:
  - same seqID and key, flags `0x3`, or `0x7` when it carries fragments;
  - without its acks, and with fresh TimeSync and EchoRequest values (`FlowQueue::TransmitAcks`, `FlowQueue::DequeueAck`).
  - A sequence it no longer holds is answered with an EmptyAck list (`0x2000`) instead.
- The server's PAK releases the sent packets older than its value (`SentPacketStore::Flush`).
- A packet whose seqID is more than `0x7FFF` above the highest received is rejected (`SeqIDSanityCheck`).

**Fragments and queues**

- Up to 448 data bytes per fragment, 464 bytes on the wire (`NetBlob::Fragmentize`).
- Fragment `Id` (the blob ID's high word):
  - `0x23000000` for queues 4, 5 and 8, which go to the logon connection; `0x03000000` otherwise (`Proto_UI::SendBlob`).
  - The ordering stamp goes in its low 16 bits.
  - Messages are numbered from 1 by one counter and stamped from 1 by another, so the stamp is the low 16 bits of the number (captures).
- Received fragments on queue 0 or 12 and above are rejected. The client registers queues 2, 4, 5, 9 and 10 (`Client::AddNetQueue`).

**Order of game events** (`UIQueueManager::HandleOrderingForBlob`, `TSRecv::AddEntryBlocking`, `CWeenieObject::process_netblobs`)

- The transport hands a message over as soon as it is whole, so a lost and resent packet puts its messages after later ones. Game events (`0xF7B0` on queue 9) are put back in order above it.
- An event carries the ID of the object it is for and a stamp. An object's stamps run 1, 2, 3 and so on, and start again at 1 in each world session.
- A later event is held until the ones before it arrive. An earlier one is dropped.
- Events for an object that doesn't exist yet are held until its create message (`0xF745`) arrives (`CObjectMaint::QueueBlobForWeenieObject`). In captures the player's description often arrives before the player's object.
- If 20 events are held and none has been released for 300 s, the next one to arrive gives up on the missing event.
- Servers address every event to the player's own object: all 4,198 in captures A–C are, and ACE's always are.

**World-entry messages** (`ObjDesc::UnPack`, `PhysicsDesc::UnPack`, `PublicWeenieDesc::UnPack`, `PositionPack::UnPack`, `CPlayerSystem::Handle_PlayerDescription`)

The layouts are in the readers under `Client/Messages/`. What the retail client does that other parsers get wrong or leave out:

- Padding to 4 bytes is counted from the start of the message.
- In an object's physics, the autonomous flag follows the movement data only when that data isn't empty.
- The values in a weenie description, an enchantment list and a character's options come in the unpacker's order, not the order of their flag bits.
- In a position update the client skips the velocity without reading it.
- Each attribute and vital in a player description is there only if its bit in the mask is set.
- A character's gameplay options (window positions) carry no length. They are in the client's archive format: counts and string lengths take 1, 2 or 4 bytes, and each property's type comes from the dat files. Padding follows them.

**What the client sends by itself on entering the world**

Each of the 14 world entries in the three captures has all of these. In the wider run, each of 451 movement states could be rebuilt byte for byte from the character's own object create.

- **An allegiance request** (action `0x1F`, argument 1) is the first action of the world session. The allegiance panel sends it as the game's interface starts (`gmAllegianceUI::PostInit`), 0.4 to 2.4 s after enter world.
- **A movement state** (`0xF61C`) follows the character's own object create (`CommandInterpreter::SendMovementEvent`). It says the character stands still: no commands, the position and the instance, server-control, teleport and force-position sequences from the create, and not in contact with the ground.
- **A house query** (`0x21E`) and **a second allegiance request** follow the character's description, in that order (`CPlayerSystem::InitializePlayer`, `gmAllegianceUI::RecvNotice_PlayerDescReceived`). The description waits for the character's object, so these usually leave in the same packet as the movement state.
  - The panel asks again whenever the server sets or removes the character's `Patron` or `Monarch` (`gmAllegianceUI::PostInit`, `OnQualityRemoved`), even to what it was. In 3,287 captures that is once for each of 112 changes. Those that come before the character's object aren't asked about.
- **A position report** (`0xF753`) follows when the client's physics has found ground under the character: the same position and sequences as the movement state, with contact set (`CommandInterpreter::ShouldSendPositionEvent`, `SendPositionEvent`, `AutonomousPositionPack::Pack`).
  - The client reports a character that is on walkable ground and isn't where it last said: at once if its cell or the ground under it changed, and otherwise at most once a second. One that stands still sends no more.
  - In 267 world entries, 261 have one. It comes 2.0 s after the movement state at the median (0.3 to 6.2 s for the middle 80%), and before login complete in 251.

**Order of messages in a packet** (`ClientFlowQueue::Enqueue`, `PQueueArray::Insert`, `RemoveMin`, `Proto_UI::SendBlob`)

- Messages waiting to be sent are kept in a heap by priority, and every message gets priority 5. A heap doesn't keep equal entries in order.
- So of messages queued in the same frame, the first leaves first and the rest follow newest first: 1, 4, 3, 2. Two leave as queued.
- On entering the world that puts the movement state (action 2) first, then the allegiance request (4), then the house query (3).
- Checked on 27,084 client packets with several whole messages, in 68 captures. 27,062 are in exactly that order. The other 22 are newest first throughout, as the rest of a batch is when its first message went in the packet before; that wasn't checked packet by packet.

**Physics messages before the player is known** (`ACSmartBox::IsReadyToDispatchEvent`, `SmartBox::UseTime`, `SmartBox::ProcessNetBlobs`)

- Until the player-create message (`0xF746`) arrives, the client sets aside every other message on the physics queue (queue 10). Then it handles them in the order they came.

**Which object messages to act on** (`SmartBox::HandleCreateObject`, `HandleDeleteObject`, `UnpackPositionEvent`, `HandleReceivedPosition`, `CPhysicsObj::newer_event`)

- Each object has an instance number, which goes up when the server creates it anew under the same ID. Creates, deletes and position updates all say which instance they are for. The numbers are 16 bits and wrap: of two, the one less than half the range ahead is the newer.
- **Create:** a newer instance replaces the object, and an older one is ignored.
  - The same instance describes the object again. What it says of the item (its holder, stack and name) is taken as it is. Its look, its parent or place, its motion and its state are each taken as their own update would be: only under a newer number.
  - A create that names a parent the client doesn't have waits for the parent, as an update waits for its object.
- **Delete:** it removes the object if the instance is the same, and is ignored if it is older. A delete of the player's own object is always ignored.
- **Position update:** for the same instance, it applies if its position number is newer and its teleport number isn't older than the object's.
- **Too early:** a delete or position update for an object that doesn't exist yet, or for a later instance, waits for that object for 25 s (`CObjectMaint::QueueBlobForObject`, `AddObjectToBeDestroyed`) and is handled when it is created.
  - Retail servers rely on this. They send the delete of a short-lived object, such as an arrow that hits at once, just ahead of its create: 678 times in the captures. The object is deleted as it is created.
  - A position update often runs ahead of its object's create too. The player's own did on every login in the three captures.
- The client also drops an object by itself, 25 s after it is left with no cell in view. That shows in `HandleCreateObject`; the rest of the rule isn't traced.

**What changes about an object** (`SmartBox::DoSetState`, `DoParentEvent`, `UpdateVisualDesc`, `CPhysics::SetObjectMovement`, `MovementManager::unpack_movement`)

- Four messages change an object after its creation: its motion (`0xF74C`), its physics state (`0xF74B`), its parent (`0xF749`) and its look (`0xF625`). Each names the instance, waits for its object as a position update does, and has a number of its own that must be newer.
- **Parent:** the object is attached to another, as a weapon is to a hand. The message waits for the parent and then for the child, and applies if the child's position number is newer. The child then has no place of its own; a position update or a pickup detaches it.
  - A create that names a parent carries a position too (all 5,501 in 25 captures). The client doesn't put the object there.
- **Motion:** it applies if its movement number is newer. One whose server-control number is older leaves its movement number behind and nothing else.
  - For the player's own character, a motion marked as the character's own doing sets the numbers only. That is the client's movement state coming back from the server.
- **What a motion says** is either the object's whole state (stance; what it does going forward, sideways and turning, each with a speed; one-off actions such as an attack) or a move to an object or a place, or a turn to an object or a heading. The layout is in `Messages/MotionData.cs`. Commands are sent as their low 16 bits.
  - A whole state has the stance twice: ahead of the state, and in it unless it is the peaceful one. The client ends up with the state's (`CMotionInterp::move_to_interpreted_state`). Retail servers always sent the same in both: all 2,251,807 whole states in 181 captures.
- An object described again under a number that isn't newer keeps what it had. Followed through 165 captures, the description's state was the followed one in 85,966 of 87,336, a newer one in 850, and another under no newer number in 520, among them doors described open and spell projectiles. Its parent was the followed one in 85,398, a newer one in 1,769, and another in 169.


**Login complete** (`CPlayerSystem::SendLoginCompleteNotification`, `AttemptSendLoginCompleteNotification`, `ACCWeenieObject::AllContainedObjectsExist`)

- The client sends it when its portal animation ends, if the player's object exists and everything the character carries does. If not, it sends it as soon as they do.
- "Everything it carries" is every object on the main pack's list, which is in the character's description, and on the list of each side pack that has sent one (the `ViewContents` event, `0x196`). A side pack with no list yet only has to exist itself.
- What the character wears and wields isn't waited for.
- A delete of the player's own object is always ignored (`SmartBox::HandleDeleteObject`). Retail servers sent one during 69 of 438 logins in the captures.
- In those 438 logins the last carried object arrived 0.7 to 48.9 s before the client sent login complete, so the animation was what it waited for.

**Text** (`PStringBase::to_spstring`, `PStringBase::to_wpstring`)

- A string is one byte per character, in the code page of the Windows the sender ran on. The client converts both ways with code page 0, the system's.
- For nearly every retail client that was Windows-1252, and the retail servers' own text is in it: the apostrophe in "Asheron’s Call" is `0x92`. In 216 captures the only characters outside Latin-1 are that apostrophe and a dash.
- Chat room messages carry 16-bit characters instead.

**Chat** (`CM_Communication`; the chat rooms from captures)

- **Said by the client**, as game actions: `Talk` (`0x15`), `Emote` (`0x1DF`) and `SoulEmote` (`0x1E1`) carry the text; `Tell` (`0x5D`) the text and a name; `TalkDirect` (`0x32`) the text and an object ID; `ChatChannel` (`0x147`) a channel and the text.
- **Heard**: `HearSpeech` (`0x2BB`), `HearRangedSpeech` (`0x2BC`), the two emotes (`0x1E0`, `0x1E2`) and `ServerMessage` (`0xF7E0`) as messages; tells (`0x2BD`), channel broadcasts (`0x147`), transient text (`0x2EB`), popups (`0x4`) and errors (`0x28A`, `0x28B`) as game events.
- A channel broadcast with no sender's name is the client's own text coming back: 681 of the 701 nameless ones in captures.
- **Chat rooms** (General, Trade and so on) use `0xF7DE` on queue 4 in both directions. The retail client hands these to `chatclient.dll`, which isn't decompiled, so the layout is from captures; it is in `Messages/TurbineChat.cs`.
  - The client sends a request, the server answers with a response, and what anyone says reaches the room as an event.
  - The client numbers its requests from 1 and never starts over within a capture.
  - Text is a count of characters in 1 or 2 bytes, then 16-bit characters (`PStringBase<unsigned short>::Serialize`).
  - The room IDs come in the `0x295` event: ten of them (`ChatRoomTracker::UnPack`).
- Before sending typed text as `Talk`, the retail client takes out anything between `*…*` or `<…>` that names a pose, and sends the pose separately (`ClientCommunicationSystem::PublicChat`). That belongs with the slash commands.

**Property updates** (`CM_Qualities::DispatchUI_*`, `ClientObjMaintSystem::UpdateStat`, `WTimeStamper::UpdateTS`)

- 46 messages share one layout: a sequence in one byte, the object unless it is the player's own character, the property, and the value unless it is a removal. Nothing is padded but a string.
- There is a private and a public message for each of: int, int64, bool, float, string, data ID, instance ID, position, skill, skill level, skill advancement class, attribute, attribute level, vital and vital level (`0x2CD`–`0x2EA`). Removals are `0x1D1`–`0x1DE`, and `0x2B8`/`0x2B9` for int64.
- The client keeps the last sequence for each property of each object. An update that is older, counting around the wrap at 256, is ignored; an equal one is taken. A skill's three updates share one sequence, and so do an attribute's two.
- An update is applied only to an object the client has.
- A vital is named by an odd number (1, 3, 5) when the whole of it is sent, and by the even number after it when only how much there is now is sent (`CACQualities::SetAttribute2nd`).
- **Servers send a public string update's property before its object**, and every other public update's object first. The retail client reads them all object first (`UIQueueManager::HandleStringUpdateEvents`), so on it a public string update does nothing. The reader here takes it as servers send it.

**Who holds an item** (`ACCWeenieObject::ServerSaysMoveItem`, `ACCWeenieObject::OnStatUpdated`, `SmartBox::HandlePickupEvent`, `ClientObjMaintSystem::UpdateStackSize`)

- Three game events say where an item now is, and the client handles them in one function: in a container (`0x22`), on the player's character (`0x23`), or out in the world (`0x19A`).
  - The item leaves its old container's list and joins the new one's. Only the player's own wielding is followed: an item is the player's to wield or it has no wielder.
  - If the item doesn't exist yet but the container does, its ID still joins the container's list, so the login-complete check then waits for it.
- `0x24` takes an item out of the character's packs for good. The client destroys the object some seconds later.
- A pickup (`0xF74A`) takes an object out of the world without destroying it. It waits for its object as a position update does, and applies if its position sequence is newer.
- A stack's size (`0x197`) has a sequence like a property update's. A size over what the stack can hold is noted and not applied; one of 46,625 was.
- A public update of an object's container or wielder is applied only to what the player's character doesn't hold, and not to the item of the request that waits for its answer. For its own things the client goes by the three events. A container update that names the player moves the item as one of them does.
- Servers also describe an object again to say who holds it now. Followed by these rules through 165 captures, the holder matched in 87,019 of 87,336 re-descriptions; of the rest, 2 involved the player's character, both an item handed over by someone else.

**Moving items** (`ACCWeenieObject::UIAttemptPutInContainer`, `UIAttemptWield`, `UIAttemptPutIn3D`, `IsPlayerReadyToMakeInventoryRequest`, `RecordRequest`, `ServerSaysAttemptFailed`)

- Three game actions: `PutItemInContainer` (`0x19`: item, container, slot), `GetAndWieldItem` (`0x1A`: item, where on the body) and `DropItem` (`0x1B`: item). Picking an item up, and taking off one that is worn, are the first.
- **One request at a time.** The client notes the item it asked about and asks nothing else until the server answers: "You can only move or use one item at a time". It never gives up waiting.
- **What ends a request:** one of the three item-move events, a removal (`0x24`) or a stack size (`0x197`) for that item; or the server's refusal (`0xA0`: item, reason), which the client takes to be about the request in hand, whichever item it names.
- A log-off waits for it: the client says "Logging off..." and sends the request once the answer has come (`CPlayerSystem::LogOffCharacter`).
- The client also won't ask while its character is attacking.
- Using and giving an item, and splitting and merging stacks, go through the same record. They aren't written here.

**Spells and enchantments** (`CM_Magic::DispatchUI_*`, `CEnchantmentRegistry::UpdateEnchantment`, `RemoveEnchantment`, `PurgeEnchantments`, `PurgeBadEnchantments`)

- Ten game events follow the description: a spell learned (`0x2C1`) or forgotten (`0x1A8`); one enchantment or several started (`0x2C2`, `0x2C4`), removed (`0x2C3`, `0x2C5`) or dispelled (`0x2C7`, `0x2C8`); and two purges (`0x2C6`, and `0x312` for the harmful ones).
- An enchantment is named by its spell, in the low 16 bits, and its layer, in the high 16.
- **Where one goes:** vitae has a place of its own; a cooldown goes on the cooldown list; one that scales a value on one list, and one that adds to a value on another. It takes the place of one with the same name, or joins the end. One that is none of the three kinds, or two of them, is dropped.
- **A purge** ends every enchantment on the two value lists that isn't permanent (a duration of −1). The purge of harmful ones leaves the helpful ones too. Neither touches cooldowns or vitae.
- Followed through 165 captures, every one of the 4,810 enchantments a server ended was one the character had.

**Appraisal** (`CM_Item::Event_Appraise`, `AppraisalProfile::UnPack`)

- The client asks with `IdentifyObject` (`0xC8`) and the object's ID. The answer is the `0xC9` event: the object, which parts follow, whether the appraisal succeeded, and the parts.
- The parts come in the client's order, which isn't the order of their flags: the property tables (int, int64, bool, float, string, data ID), the spells, then the armor, creature, weapon and hook profiles, three words of enchantment bits (armor, weapon, resistances) and the armor levels. The layout is in `Messages/Appraisal.cs`.
- A failed appraisal still has the little anyone can see: 95,708 of the 252,964 in 181 captures.
- When the retail client asks by itself, on selecting an object and to keep the panel fresh, isn't traced.


**The server's questions** (`CM_Character::DispatchUI_ConfirmationRequest`, `DispatchUI_ConfirmationDone`, `Event_ConfirmationResponse`, `ClientUISystem::Handle_Character__ConfirmationRequest`)

- The server asks with the `0x274` event: a type, a context number of its own, and a text. The client answers with action `0x275`: the type, the context, and 1 or 0.
- There are seven types: swearing allegiance, altering a skill or an attribute, a fellowship, crafting, an augmentation, and a plain yes or no.
- The text is the question itself, except for allegiance and a fellowship, where it is the name of whoever asks and the retail client supplies the words.
- The `0x276` event, with the same type and context, withdraws a question: the retail client takes its dialog away.
- In 181 captures all 52 questions and 34 withdrawals read to their last byte, and the client's 52 answers are rebuilt byte for byte.

**Fighting** (`ClientCombatSystem`, `CM_Combat`)

- **Mode:** the client changes its own combat mode at once and sends `ChangeCombatMode` (`0x53`: the mode, 1 peace, 2 melee, 4 missile, 8 magic). It waits for no answer. It refuses a mode the wielded weapon doesn't suit, and any change in portal space (`SetCombatMode`, `CompatibleCombatMode`). The server can set the mode through the character's `CombatMode` property.
- **A melee attack** is `TargetedMeleeAttack` (`0x08`: target, height 1 to 3, power 0 to 1), sent only in melee mode (`ExecuteAttack`).
- **A missile attack** is `TargetedMissileAttack` (`0x0A`: target, height 1 to 3, accuracy 0 to 1), sent only in missile mode, and its accuracy is the same bar as a melee attack's power.
- **Before an attack** the retail client stops its character, unless the server moves it (`StartAttackRequest`, `MaybeStopCompletely`). The bar starts when the character is ready, and takes a second to fill (0.8 s with two weapons). The attack goes out when it has reached the power that is set (`UseTime`). To shoot, ready is a missile weapon's stance and no motion but `Ready`: not moving, aiming or reloading, and not the stance of a bow without arrows (`PlayerInReadyPosition`). When the character stops being ready first, the bar starts over, and with the repeat-attacks option on `CancelAttack` is sent. Our melee attacks skip all this.
- **What can be attacked** is a creature with the `Attackable` flag that is nobody's pet, or a player killer when both are of one kind (`ObjectIsAttackable`).
- **The server answers** with `AttackDone` (`0x1A7`: an error) as each blow ends, and `CombatCommenceAttack` (`0x1B8`, nothing in it) as each blow after the first begins. ACE does the same. In 120 captures there are 525 of the first and 338 of the second, against 148 melee attacks asked for, and missile attacks that weren't counted.
- **Each blow is reported** to the attacker as landed (`0x1B1`) or evaded (`0x1B3`), and a kill as `0x1AD`, which is all that is said of the blow that kills. Core counts them; it doesn't read them.
- **A missile is reported when it lands,** which can be after `AttackDone`: 115 of 4,423 were in 16 captures. 99% came within 1.9 s of the launch. One that hits a wall is a chat line, "Your missile attack hit the environment." One that hits another player may not be reported at all. The character's own motion says when it aims for a shot (`AimLevel` to `AimLow90`), and Core waits for the last one's report for up to 3 s.
- **Out of ammunition,** a retail server sends the error `0x3F8`, sets the mode to peace, and says `AttackDone` with no error about 1.3 s later. The client then sends `CancelAttack`.
- **Repeating is the server's work.** With the repeat-attacks option on, the client sends nothing between blows. An `AttackDone` with an error ends the repeating, and the client then sends `CancelAttack` (`0x1B7`, nothing in it) (`HandleAttackDoneEvent`, `AbortAutomaticAttack`).
- **Selecting a creature** sends `QueryHealth` (`0x1BF`: the creature), and the server then sends `UpdateHealth` (`0x1C0`: the creature, and its health from 0 to 1) as it changes (`gmToolbarUI::HandleSelectionChanged`).
- **Wearing and wielding by use** (`ItemHolder::DetermineUseResult`, `CPlayerSystem::AutoWear`, `AutoWield`): clothing and armor send `GetAndWieldItem` with the whole of where the item may go; a weapon sends the part of that within `0x3500000`, after the client has put what is in the way in the pack. Ammunition is wielded at `0x800000`, or added to what is worn with `StackableMerge` when that is the same and has room.
- In 120 captures the four actions are rebuilt byte for byte and the two events read to their last byte.

**The client's own position** (`SmartBox::HandleReceivedPosition`, `CPhysicsObj::newer_event`, `SmartBox::BlipPlayer`, `SmartBox::TeleportPlayer`)

- The client is the one that knows where its own character is. A position update from the server moves it in two cases only.
- **A teleport:** the update's position number and teleport number are both newer. The character is put there, and the teleport number is taken.
- **A forced position:** the update's force-position number is newer and its teleport number isn't older. The character is put there, facing as it was; the teleport number is left alone, and the position number needn't be newer.
- Any other update for the character changes nothing but its position number.

**Teleports** (`SmartBox::HandlePlayerTeleport`, `gmSmartBoxUI::UseTime`, `CPlayerSystem::SendLoginCompleteNotification`, `CommandInterpreter::PlayerTeleported`)

- The server says a teleport is coming (`0xF751`), and the client starts its portal animation. The same animation runs on entering the world.
- When the teleporting position arrives, the client at once sends a movement state and, since it is somewhere new, a position report: the new place, the new teleport number, standing on the ground.
- When the animation ends the client sends login complete, as on entering the world. The animation runs in a 3 s cycle, so that is 6.7 s after the server's message if the position came in the first 2.7 s.
  - In 455 captures, 3,028 of 3,040 teleports end with login complete. It comes 6.75 s after the server's message at the median, and between 6.5 and 7.5 s in 2,819.
  - A teleporting position with no message before it starts the animation too.
- Retail servers send a second position 0.5 to 5 s after the first, under a newer teleport number again. What the client first sends after it varies: a movement state with the new number in 856 of 1,421, one with the earlier number in 154, and a position report with the earlier number in 402. That isn't explained. ACE sends one position for a teleport.

**Leaving the world** (`CPlayerSystem::RequestLogOff`, `CPlayerSystem::ExecuteLogOff`, `Proto_UI::LogOffCharacter`)

- The client sends `0xF653` with its character's ID on queue 4. The server answers with an empty `0xF653` when the character is out, 5.2 s later on retail servers, and follows it at once with the character list and the server's name: all 379 times in the captures.
- The connection stays up. Entering the world again starts a new world session: actions are numbered from 1 in all 260 that followed a log-off.
- Along with the request the retail client saves its options if they changed (`CPlayerModule::SaveToServer`). From character selection it also sends a log-off with no character in it when the player quits.

**Creating and deleting characters** (`Proto_UI::SendCharGenResult`, `ACCharGenResult::CG_Pack`, `Proto_UI::SendDeleteCharacter`, `CPlayerSystem::Handle_CharGenVerificationResponse`)

- **Create** is `0xF656` on queue 4: the account's name, then the character. The layout is in `Messages/CharacterCreation.cs`; it ends with a sum of some of its own fields. The server answers with `0xF643`: a code, and for code 1 the new character, which the client adds to the end of its list.
- **Delete** is `0xF655`: the account's name and the character's place in the list, counting from 0. The server answers with an empty `0xF655` and then the list, in which the character is marked.
- All 12 creates and 5 deletes in the captures are rebuilt byte for byte.

**Typed lines and commands** (`ClientCommunicationSystem::OnChatCommand`, `DoCommand`, `InitializeCommands`, `StartupTurbineChatSystem`, `ChannelSystem::GetChannelID`)

- The line is trimmed. One that starts with `/` or `@` is a command; one that starts with `:` or `;` is `@emote`; anything else is said aloud.
- A command is split into words at spaces and tabs. The first word, less its first character and any commas at its end, is looked up without regard to case. Functions that want text join the other words back with one space between them, so runs of spaces are lost.
- There are 116 words. 107 run one of 61 functions, and nine are only topics of the client's help. When the server uses chat rooms, 14 more words are theirs (`general`, `cg`, `trade`, `ct` and so on), and `a` means the allegiance's room, not its channel.
- **A word the client doesn't know** is tried as a channel's name (`celhan`, `olthoi`, `admin` and others have no command of their own). Failing that the whole line goes to the server as speech, starting with `@`: a `/` has been turned into one by then. That is how a server gets commands of its own.
- A tell is the name, a comma, and the text. `retell` goes to the last name told, and `reply` to the last player who sent a tell, by ID.
- A chat room message isn't sent if it has a line break or `<tell:` in it, or within a second of the last one (`IsMessageSafe`, `IsMessageSpam`).
- The recalls and the age and birth queries are one game action each: 574 recalls in the captures carry nothing else, and all 16 queries ask about the client's own character.

**Timeouts and disconnect**

- No data for 140 s means the connection is dead (`ClientNet::ProcessConnection`).
- A dropped world connection reconnects through the referral path. Referrals retry every 0.333 s, 841 times.
- Logging off sends an empty `0x8000` to every connection: plain checksum, seqID 0 (`ClientNet::LogOffServer`).
- `0x200000` (an 8-byte NetError) goes out only in reply to the server's own, or after the 140 s timeout (`FlowQueue::Empty`).

**Idle cadence and checksums** (decompilation, matched against the captures cited in [ACE-ISSUES.md](ACE-ISSUES.md))

- The local interval counts 0.5 s steps (`FlowQueue::Empty`), starts at 1, and goes in `interval_`.
  - It is brought up to date after the send queue has run, which is at least every half second (`PacketController::CheckFlowControlTimers`). So a packet carries the count from before.
  - The first step counts at once, so interval 221 comes 109.5 s after the connect request.
- Every 6 intervals (3 s), TimeSync (the server's clock, as the client tracks it) and EchoRequest (the client's own clock) are queued together (`ClientFlowQueue::IncrementLocalInterval`).
- An EchoRequest from the server is answered with an EchoResponse: the request's time, then how long the answer waited before it went out (`SharedNet::ProcessOptionalHeader`, `CEchoResponseHeader::CreateFromData`). No retail server sends one in the captures, and ACE doesn't either.
- TimeSync, EchoRequest, EchoResponse and Flow don't start a packet. They wait for one that is going out anyway, usually the next PAK, so on the wire the TimeSync gaps are mostly 2 s and 4 s (`FlowQueue::TransmitNewPackets`).
- Every 220 intervals (110 s), CICMDCommand `{1, 0}` goes to port + 1 with a plain checksum and every header field zero.
- Flow `{bytes received, previous remote interval}` is queued whenever a packet arrives with a newer remote `interval_` (`SharedNet::ProcessNewRemoteInterval`).
- A packet gets an encrypted checksum and a new seqID if it carries fragments or a non-disposable header: TimeSync, EchoRequest, Flow, NetErrorDisconnect. Otherwise it has a plain checksum and the last seqID sent; a NAK or PAK on its own is plain (`NetPacket::AddOptionalHeader`, `FlowQueue::TransmitNewPackets`).

## Client code

**In the library:** `ClientConnection` (one UDP socket, a receive loop and a timer around `ClientProtocol`, with `ConnectAsync`, `Send`, `LogOff`, `GetStatistics`, and a handler or a channel for the server's messages), `SendQueue` (the retail client's heap, so that messages queued together leave in retail's order), and a definition for each message, read and written by the same type.

**In `Source/Mag-ACClient.Core/Networking/`:**

- **Logging:** through `ILogger`, one logger for each session: the one its host gives it, or by default one named after the account. `SessionLog` has the messages and their numbers.
- **`ClientSession`** (public): the login on top of a connection. `LogInAsync` connects, answers the dat check and returns the character list. `EnterWorldAsync` takes a character into the world and sends login complete. `SendAction` wraps and numbers an action. Every server message also goes to the handler it is given.
- **Messages are handled where they arrive:** on the thread that received the packet, read from the connection's own buffer, through `ClientConnectionOptions.MessageHandler`. From there the session acts on a message, then `GameClient` updates the client's state, then the CLI gives it to the script.
  - An `ArrivedMessage` is a view of that buffer, and the compiler won't let one be stored. What is kept is copied, with `Keep`: a message that waits for its object or its turn, and those in `GameClient.Messages`, which the TUI reads because its one loop is on another thread.
  - Each part reads the kinds it wants from the `ArrivedMessage` (`TryRead<T>`), and not through the library's `MessageDispatcher`: the read is the same, and more than one part takes the same message. So an object's creation is read twice, by the table and by the character's world. What that costs wasn't measured.
  - The connection is locked meanwhile. So a handler mustn't wait for long, and no thread may call the connection with a lock held that handling a message takes: the two would wait for each other.
  - **Everything is sent through the session**, whose `Outbox` (internal) sees to that. A thread adds what it has to send, which waits for nothing, and flushes with no lock held. One thread at a time sends, and another that flushes meanwhile leaves its messages to it. `Connection.Send` is safe only where no lock is held.
- **World-entry sends** (in the session): the allegiance request after enter world, the movement state when the character's object arrives, and the house query and second allegiance request when its description does. What one arriving message sets off is sent together, as one retail frame is.
  - The position report follows the movement state after `PositionReportDelay` (2 s), and says where the server has put the character by then.
- **In the world** (in the session): a teleport is answered with the movement state, the position report and, `TeleportCompleteDelay` (6.7 s) after it began, login complete. `IsTeleporting` says one is under way. `OwnPositionRules` (internal) has the rules above for the character's own position.
- **Out of the world** (in the session): `LeaveWorldAsync` returns to character selection and the session can enter again. `CreateCharacterAsync` and `DeleteCharacterAsync` work from there. An enter-world the server refuses can be tried again.
- **The state of the world isn't here.** It is in `Source/Mag-ACClient.Core`, which is handed the session's messages:
  - `GameClient` wraps a session and keeps the client's state from its messages. Give it a handler for the server's messages, or read them from its `Messages`.
  - `ObjectTable` (`GameClient.Objects`) holds the objects the server has told the client about, kept up to date by the retail rules above from creates, deletes, position updates, pickups, item moves, stack sizes, and motion, state, parent and appearance updates. A `KnownObject` read from it is a snapshot that never changes, so it can be read from any thread. `GetContents` and `GetWielded` list what a container or a character holds.
  - `CharacterState` (`GameClient.Character`) holds the player's own properties, attributes, vitals and skills, the spells it knows and the enchantments on it: the description's, then each update's. `Version` goes up with every change.
  - `Chat` (`GameClient.Chat`) says things: aloud, to one character, on a channel or in a chat room. `ChatMessage.TryRead` turns any message that is text for the player into one shape. The two kinds that the last retail client added, `0x0317` and `0x0318`, read as the transient string and the popup whose fields they have; the library has no definition for them.
  - `Chat.Submit` takes a typed line and does what the retail client does with it. It has the whole table of words, and the functions that send something: say, tell, reply, retell, emote, the channels, the chat rooms, afk, age, birth and the recalls. For the rest it says the command isn't supported and sends nothing.
  - `Inventory` (`GameClient.Inventory`) asks the server to put an item in a pack, pick it up, wield it or drop it, one request at a time, and its task ends with the server's move or refusal. Where the items are stays the table's to say.
  - `GameClient.AppraiseAsync` examines an object and returns the server's `Appraisal`. `LeaveWorldAsync` waits for a pending item request first, as the retail client does.
  - `GameClientOptions.ObjectTracking` sets how much is kept: everything (the default), the client's own character, or nothing.
- **`PhysicsMessageGate`** (internal, used by the session): sets the physics queue's messages aside until the player-create message, by the retail rule above.
- **`CarriedObjectTracker`** (internal, used by the session): holds login complete until everything the character carries has arrived, by the retail rule above. Its lists follow items that are moved or removed. It only runs from entering the world to login complete.
- **`GameEventOrderer`** (internal, used by the session): puts game events back in the server's order, by the retail rules above. Events wait for the object they are for, which with every known server is the player's. After an update of the player's object the server may go on counting or start from 1 again.
- **`PropertyUpdate`** and **`ItemMove`** (internal): one shape for all the property messages, and for the three item events, over the library's definitions.
- **`LocalInterface`**: picks the address to bind as the retail client's `Net.BindInterface` preference does: the first of the machine's addresses on the network it names (`ParseInterfaceString`, `ClientNet::InitAddresses`).

**Tests.** The library's are in `Source/ACE.Networking.Tests`, and the session's in `Source/Mag-ACClient.Core.Tests/Networking`, with the capture reader and the scripted server in its `Helpers`. The results below were had before the move to the rewritten library, unless a date says otherwise. The sweeps over 120 captures of `02-01-2017` were run again after it, last on 2026-12-17 with messages handled as they arrive, and passed: the object table, trades, item messages, property updates, the session, and [movement](ACE.Physics.md#how-well-it-matches).

- **Retail packets as fixed vectors:** the writer reproduces the retail client's packets byte for byte.
- **Whole retail captures**, read from `../resources/Logs Unpacked/` and inconclusive without it: every packet parses and every checksum verifies, both directions, resends included.
- **The protocol against ACE's own classes:** a test server builds packets with `ServerPacket` and reads the client's with `ClientPacket`, as ACE.Server does.
- **A lossy link:** 150 messages each way with 5%, 20% and 40% of datagrams lost, on a test clock. Every message arrives and no checksum fails. With game events, the ones that arrive out of order come out in order.
- **Event order against the captures:** all 4,198 game events in the three captures go through the orderer and come out with consecutive stamps. 280 of them had arrived early and were held; none was dropped or given up on.
- **World-entry messages against the captures:** every one in the three captures parses to its last byte: 9,227 object creates, 2,040 position updates, 33 deletes, 14 player creates and 14 player descriptions. The player's own object has the name the character list gave.
  - A wider run, once, over 471 captures in six folders: about 928,000 object creates, 5.3 million position updates, 235,000 deletes and 450 player descriptions, with none refused. `ACE_CAPTURE_SWEEP=<folder>` repeats it for a folder.
- **Login complete against the captures:** the tracker follows each world entry, and at the moment the retail client sent login complete everything the tracker waits for had arrived: 14 of 14 in the three captures, and 438 of 438 in the wider run.
- **World-entry sends against the captures:** the movement-state writer reproduces the retail client's message from the character's object create in 14 of 14 world entries in the three captures, and 451 of 451 in the wider run. Each entry also has its house query and both allegiance requests.
- **Send order against the captures:** in the three captures, 167 client packets carry several whole messages, 60 of them not in the order queued, and all are in the send queue's order.
- **Position report against the captures:** rebuilt byte for byte from the character's object create in 247 of the 250 world entries that have one before login complete, in 209 captures. In the other 3 the character had moved first.
- **Chat against the captures** (216 captures in five folders): every chat message reads to its last byte, among them 73,900 speech, 77,900 lines of server text, 169,400 chat room events (975 with text of 128 characters or more) and 735 responses. Every one the client sent is rebuilt byte for byte: 1,196 say, 415 tells by name and 5 by ID, 109 emotes, 690 to channels and 740 to chat rooms.
- **Property updates against the captures** (209 captures): all 729,510 read to their last byte. Followed by the sequence rule, 600 were older than one already applied.
- **Inventory messages against the captures** (209 captures): all read to their last byte: 7,161 item moves, 7,340 removals, 77,050 pickups and 54,304 stack sizes.
- **Login complete with the tracker following moves:** everything had arrived at retail's login complete in all 267 world entries of those captures.
- **Object updates against the captures** (181 captures in two folders): all read to their last byte: 2,422,444 motion updates, the motion of 190,491 creates, 212,331 states, 30,052 parents and 6,818 appearances.
- **Spells, appraisals and item requests against the captures** (the same 181): 16,698 spell and enchantment events, 252,964 appraisals and 758 refusals read to their last byte. The client's 3,851 put-in-container, 1,061 wield and 152 drop requests are rebuilt byte for byte, and each of its 256,720 appraisal requests is one number.
- **The object readers on ACE's messages**, from the dumps of the 2026-11-30 live runs: the motion of 45 creates, 4 motion updates and 4 states read to their last byte. Those runs had no parent or appearance update, spell event or appraisal.
- **Teleports against the captures** (455 captures): after a teleport's first position, the movement state's place and sequences are what the session would send in 2,483 of 2,571, and the position report byte for byte in 2,496 of 2,534. Most of the rest are a character that moved first.
- **Leaving, creating and deleting against the captures:** all 374 log-off requests, 12 creates and 5 deletes are rebuilt byte for byte. Each delete names the character the next list marks.
- **A create request against ACE's reader:** `CharacterCreateInfo.Unpack` in ACE.Entity reads back what `CharacterCreation.Write` wrote.
- **In and out of the world over sockets:** a teleport, with and without the server's message; leaving and entering as another character, with actions numbered from 1 again; a refused enter-world tried again; a character created, refused and deleted.
- **The local interface:** each form of the retail preference built by hand, and which of a machine's addresses it picks.
- **Typed lines over sockets** (in the Core tests): each implemented command sends what the retail client sends, an unknown one goes out as speech with its `@`, and a known one this client doesn't do sends nothing.
- **Object table** (these are in `Source/Mag-ACClient.Core.Tests`, which borrows the capture reader, message builders and scripted server from the network tests):
  - Item moves, removals, pickups, stack sizes and public holder updates, each rule above built by hand.
  - Over sockets, a `GameClient` learns its character and another object from the scripted server, follows a move and a delete, and ends its messages when the connection closes.
- **Object table against the captures:** every create, delete and position update in the wider run goes through the table. 4.6 million position updates were applied and 57,000 dropped as out of date; 205,000 deletes were applied and 149 ignored. Each applied update left the object where the update said.
- **Object table on a live login's messages**, replayed afterwards: 81 objects, the character among them, 55 in its pack, 2 worn and 23 around it, from a door 3 m away to sparring golems at 77 m.
- **Holders against the captures** (165 captures): where the table had followed each object to is compared with the server's next description of it. See "Who holds an item" above.
- **Character state:** each kind of update built by hand, and the captures replayed through it: 187 descriptions, 352,636 changes applied, none stale.
- **Object updates and re-descriptions** (Core tests): each rule above built by hand, and the captures replayed: see "What changes about an object".
- **Spells and enchantments** (Core tests): each event and each rule of the registry built by hand, and the captures replayed.
- **Item requests and appraisal over sockets** (Core tests): each request sends what the retail client sends; a second request while one is out isn't sent; a move, a removal, a stack size and a refusal each end one; a log-off waits for the answer. An appraisal goes to everyone who asked for it, and one request serves them.
- **Chat over sockets:** a `GameClient` says, tells, emotes and talks on a channel, and the scripted server gets what the retail client sends. A chat room request waits for the room list, and the requests are numbered 1 and 2.
- **World entry over sockets:** the object create waits for the player create and the description for the object. Then the movement state, allegiance request and house query arrive in one packet in retail's order, numbered 2, 4 and 3, and login complete is action 5.
- **Login complete over sockets:** the session holds it until the last object in a side pack arrives, and a timeout says how many never did.
- **World-entry messages built by hand:** every optional part, the layouts the captures don't have, messages cut at every length, and 20,000 damaged ones.
- **`ClientConnection`** and **`ClientSession`** over loopback sockets. The session test runs the whole login, from the login request to login complete, against a scripted server.
- **Login messages against the captures:** the readers take every character list and server name in the three captures (15 of each), and the writers reproduce the retail client's dat check answers, enter-world messages and game action wrappers byte for byte.
- **Live, from Linux, with throwaway runners that aren't tests in the project:**
  - 2026-11-29: `ClientConnection` logged in to an ACE server, stayed 12 s and logged off.
  - 2026-11-30: `ClientSession` logged in, entered the world and sent an allegiance request twice a second, which ACE answers one for one.
    - Clean, 25 s: 50 requests and 50 answers, nothing lost or dropped.
    - With 10% of datagrams dropped each way, 240 s: all 480 requests answered. The switch dropped 153 datagrams. The client resent 54 packets at ACE's request, and asked ACE to resend 143 times. No checksum failed, and the connection stayed up throughout.
  - 2026-11-30, after the event ordering, the world-entry readers and the login-complete rule went in: one login, 12 s in the world.
    - All 112 messages from ACE were read, each to its last byte: 81 object creates, the character's description and one pack's list among them.
    - The 19 game events came out in order, the description after the character's own object.
    - Everything the character carries (55 objects) had arrived 0.11 s after the enter-world request, and login complete went out at 4.11 s, after the set delay.
  - 2026-11-30, after the world-entry sends, the send queue's order and the physics gate went in: one login, 12 s in the world.
    - ACE took the movement state and sent a motion update back. It answered the house query and the second allegiance request, and not the first, which reached it before it had loaded the character.
    - Nothing was held at the gate or refused, the 22 game events came out in order, and the connection stayed up until logoff.
  - 2026-11-30, after the position report, chat, the character's state and the inventory messages went in: one login, 16 s in the world, through `GameClient`.
    - All 112 messages from ACE were read and none refused. Login complete went out at 4.11 s, and ACE answered it with a state change for the character.
    - The character's state had its level, three vitals and 38 skills. ACE sent its age three times: the first came before the character's object and was dropped, as retail drops it, and the next two were applied.
    - The table had the 55 objects in the main pack and the 2 worn, the same as the description lists, 19 of them stacks.
    - Said aloud, an emote and a tell to the character's own name each came back from ACE and read as the right kind. The server's welcome text, its four notices and its list of chat rooms read too.
    - `café ok`, said aloud, came back as `caf? ok`. ACE has fixed that since.
    - ACE took the position report without complaint. It sent nothing back for it, so whether ACE then has the character on the ground wasn't seen.
    - An earlier attempt the same day got no answer to the login request.
  - 2026-11-30, after teleports, leaving the world and the commands went in: one login, 33 s, in the world twice.
    - All 230 messages from ACE were read and none refused.
    - `/age` and `/birth` were each answered, and `/acehelp`, which the retail client doesn't know, reached ACE as a command and got its help text back.
    - Leaving the world: ACE started the character's log-out at once, and 6.0 s after the request sent the empty log-off, the character list and the server's name, as retail servers did. The session was back at character selection, with the world's objects forgotten.
    - Entering again as the same character, on the same connection: the description came as event 1 again, all 81 objects arrived again, and login complete went out 4.04 s after the request. The game events of both world sessions came out in order.
  - 2026-12-01, through `Mag-ACClient-cli`: ten accounts in the world at once, and then a hundred, for about three minutes each time. No session logged a warning or was dropped, and every one left the world on request. The CLI reads only what a session needs, so this says nothing new about the message readers. The numbers are in the [CLI plan](Mag-ACClient-cli.md#milestones).

**Not done yet**

- A long live session, a busy area, or more than ten connections at once. The live runs so far are minutes long, with idle characters.
- Patching dat files when the server offers to (`DDD_BeginDDD`). The session logs a warning and carries on.
- Login complete follows retail's rule for carried objects, but the wait before it is a set time after the character's description, 4 s by default, where retail's is its portal animation.
- **Teleports, and creating and deleting characters, haven't been run against ACE.** They are checked against retail captures and a scripted server. Trying them changes things on the server: a recall moves a character, and a create adds one. Of the commands, only age, birth and one of ACE's own have run.
- **Not yet run against ACE**, and checked against retail captures only: chat rooms in either direction; the channels; item requests, moves, pickups and stack sizes; appraisal; the spell and enchantment events; parent and appearance updates; and every property update but an integer of the character's own. The live character stood idle.
- Parts of the world-entry messages that the one live login didn't contain, so that ACE's writers for them are untried: position updates, deletes, enchantments, shortcuts, gameplay options, and a side pack with something in it. They are covered by retail captures only.
- Chat: the poses the retail client takes out of speech (`*wave*`), which need the dat files' pose table. 52 of its command words do nothing here yet: friends, squelch, the house and allegiance commands, consent and permit, `die`, the channel lists, and those that only touch its own interface. The chat box's choice of whom plain text goes to isn't here: plain text is said aloud. Whether the player listens to a chat room is taken as yes. The answer to a chat room request is read but nothing is done with it. Which text type the retail client gives a channel broadcast isn't traced.
- Teleports: the delay before login complete is a set time, where retail's is its animation. What retail sends after a server's second position for one teleport isn't explained, so the session answers it as it does the first.
- Leaving the world: the retail client's saving of its options with the request. Restoring a deleted character (`0xF7D9`), which no capture has.
- The character's state: the most health, stamina or mana it can have, which takes a formula from the dat files. Enchantments are kept and not applied: the values are the character's own. Settings stay as the description gave them. Property updates for other objects are read and not kept, except who holds them.
- Item requests: using and giving an item, and splitting and merging stacks. The retail client's refusal to ask while attacking isn't here, since nothing here attacks. `AppraiseAsync` asks once when called: when the retail client asks by itself isn't traced.
- Parts of the world-entry messages that are read past but not decoded: a character's gameplay options (kept as bytes; without the dat files an option with a property other than the eleven the retail client stores is refused), and the extra settings other than the timestamp format.
- Layouts the retail client still reads and these readers refuse: house restrictions older than version `0x10000002`, and the parts of a creature's description a player doesn't have. No capture has either.
- A run on Windows.
- Retail's send throttle (`ClientFlowQueue::WireRoomLeft`), and its frames. Retail sends once a frame, so everything queued in a frame shares packets. The client sends each message as it is given, except for what one arriving message sets off in the session.
- The first allegiance request goes out at once after enter world, where retail's follows 0.4 to 2.4 s later. ACE drops a game action that arrives before it has loaded the character (`InboundMessageManager.HandleGameAction`). In the live run it answered only the second.
- The object table doesn't follow an object's velocity (`0xF74E`) or the properties other clients are told of. A `KnownObject`'s motion is the last one the server sent: nothing plays it, so the table doesn't know how far along a move is. It doesn't keep the order of a container's slots, and it drops a removed item at once, where retail does some seconds later.
- The carried-object tracker doesn't use the object table, since it has to work when nothing is tracked. So the same item moves are followed in two places.
- Without the dat files, the position report goes out a set time after the movement state, where retail's waits for its physics to find the ground, and the character stands where the server put it. With them the character moves: see [ACE.Physics.md](ACE.Physics.md).
- Retail's report of its own clock running fast (`ClientNet::HandleTimeSynch`).

**Moving between servers** (`ClientServers`, retail `ClientNet`). ACE runs as one server and sends none of this.

- Every server has its own connection, found by the id in a packet's header. Queues 4, 5 and 8 go to the logon server, all others to the current one. Message numbers and the server clock are shared.
- A `Referral` queues a `WorldLoginRequest` to the server it names, every 0.333 s until its ConnectRequest arrives, 841 times at most. One for a server that already has a connection only leaves its cookie there: the next packet from that server clears it, and 140 s of silence refers to it again.
- A `ServerSwitch` of type 0 makes the sender current, of type 1 the logon server (and current, out of the world), each only if its number is newer than the last of its type.
- The end of the logon or current server, or a NetError from any server, ends the session. Any other server comes and goes silently.
- Leaving the world (before the enter world request, on the server's go-ahead and on its log-off answer) drops every server but the logon one and forgets the world switches.
- `LogonServerAddr` changes where login requests go: before the ConnectRequest, it moves the retries to another server. See [the library's README](../Source/ACE.Networking/README.md) for the two checks retail doesn't make.
