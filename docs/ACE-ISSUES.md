# ACE issues

Open discrepancies from retail and bugs in ACE's code, found while building the client. Most are in its networking code. We fix them in ACE too, not just in our copies.

**Process**

1. **Log** the issue here: what ACE does, what retail does (cite acclient-AI-RE or a capture), and the impact.
2. **Confirm** it against the decompilation and, where possible, a retail capture from `../resources/Logs Unpacked/` or a test.
3. **Fix** it in both places:
   - this repo's ACE-derived code;
   - ACE (the `Mag-nus/ACE` fork), from a session working in `../ACE`: one branch per fix, based on `origin/master`. Sessions in this repo treat `../ACE` as read-only.
4. **Delete** the entry once the fix is merged. Analysis that turned out clean stays under [Checked, no issue](#checked-no-issue).

The entries were last read against ACE's `origin/master` at `8c006611f`, on 2026-12-01. Their numbers are kept when others are deleted, because other docs cite them.

**Status** is Confirmed (read in both codebases, or seen in a capture), Candidate (needs a capture or a test) or Latent (wrong, but nothing retail does triggers it). **Ease** is a judgment; dependents were checked only where stated.

**Captures** cited below, in `../resources/Logs Unpacked/02-01-2017/`, summarized with `tools/acpcap.py`:

- A: `Asherons-Call-1/pkt_2017-1-29_1485716588_log.pcap`
- B: `Asherons-Call-5/pkt_2017-1-31_1485861182_log.pcap`
- C: `baron-of-colier-random-last-day/pkt_2017-1-30_1485816047_log.pcap`

## 4. ACE can't follow a sequence gap over 256

- **Status:** Confirmed by reading both. Low priority.
- **ACE:** `CryptoSystem.Search` looks at most 256 checksum keys ahead. `NetworkSession.DoRequestForRetransmission` ends the session (`AbnormalSequenceReceived`) when a packet is more than 256 past the next expected one.
- **Retail:** `SharedNet::SeqIDSanityCheck` (acclient.c:371343) accepts packets up to `0x7FFF` ahead, and drops ones beyond that without ending the connection.
- **Impact:** a client that loses more than 256 packets in a row is disconnected instead of recovering.
- **Fix:** track checksum keys by sequence number, as retail does (`m_SeqIDsWeNAKed`), instead of searching a fixed window.
- **Ease:** hard. It changes how ACE matches checksum keys. The two limits above interact, and that interaction isn't traced.

## 5. NetErrorDisconnect payload isn't parsed

- **Status:** Latent.
- **ACE:** `PacketHeaderOptional.Unpack` has no case for `0x200000`, so its payload is left out of the checksum and the packet fails `VerifyCRC`.
- **Retail:** the client sends `0x200000` only in reply to the server's own, or after 140 s with no data (`ClientNet::ProcessConnection` state 6, then `FlowQueue::Empty`, acclient.c:376050). In B the server sends one with a NetError and the client replies with zeros 0.6 s later; both payloads are 8 bytes.
- **Impact:** none found. ACE never sends `0x200000`, and by 140 s its own 60 s session timeout has ended the session.
- **Fix and ease:** easy: parse NetError (`0x100000`) and NetErrorDisconnect (`0x200000`), 8 bytes each, between ConnectResponse and CICMDCommand. That turns on `Session.Terminate(ClientSentNetworkErrorDisconnect)`, which has never run; test it.

## 6. LoginRequest read uses the wrong offset

- **Status:** Latent.
- **ACE:** `PacketHeaderOptional.Unpack` calls `reader.BaseStream.Read(loginBytes, (int)position, (int)length)`. That passes the stream position as the offset into the destination buffer.
- **Impact:** it only works when LoginRequest is the first optional field. Retail's logon packet carries only `0x10000` (acclient.c:371698–371710), so it never triggers.
- **Fix and ease:** trivial; pass offset 0.

## 7. A RejectRetransmit packet takes a sequence number but no key

- **Status:** Candidate. Both sides are read; the failure isn't reproduced.
- **ACE:** `PacketRejectRetransmit` has a plain checksum. `NetworkSession.FlushPackets` gives every packet the next sequence number unless it is a lone ack or a NAK, so this one gets a new number. `SendPacket` takes a key from the generator only for encrypted packets, so no key goes with it.
- **Retail:** each new sequence number takes the next key, in order (`CryptoSystem::EncryptData`, acclient.c:630381). A plain packet repeats the last sequence its sender used. When a plain packet's sequence is newer than the highest received, the client marks that sequence as missing and sets its key aside for it (`SharedNet::ProcessNewestSeqNum`, acclient.c:369054). The capture tests in `Source/ACE.Networking.Tests` verify every checksum in three retail sessions on that rule.
- **Expected impact:** after ACE rejects a retransmit request, the client's keys are one ahead of ACE's. Every later packet from ACE fails its checksum, and the client keeps asking for the rejected packet's sequence. It's rare: ACE rejects only a request for a packet that has left its 120 s cache.
- **Fix:** send it with the current sequence number, as a lone ack is, and don't cache it.
- **Ease:** easy, one condition in `FlushPackets`. Untested.

## 8. ReadString32L misreads strings of 128 to 254 characters

- **Status:** Latent.
- **ACE:** `BinaryReaderExtensions.ReadString32L` skips one length byte, and a second only when more than 255 bytes remain.
- **Retail:** packs the string's length into one byte below 128, and two from 128 up. In captures, a 244-character login ticket starts with the bytes `80 F4`.
- **Impact:** a password of 128 to 254 characters would be read with a stray first character, and the login would fail. No real password is that long.
- **Fix and ease:** trivial; skip the second byte when the first has its high bit set.

## 9. SetCharacterOptions misreads the extra settings tables

- **Status:** Latent. Read in both codebases.
- **ACE:** `GameActionSetCharacterOptions` (`origin/master` `8c006611f`, lines 168–184) reads each entry of the float table as a key and a string, and each entry of the string table as 8 bytes.
- **Retail:** the float table holds a key and a double, 12 bytes, and the string table a key and a string (`GenericQualitiesData::UnPack`, acclient.c:721328).
- **Impact:** none seen. Everything after the tables would be read from the wrong place, and the gameplay options are stored from whatever is left. But retail clients don't send this part: none of 122 option messages in 40 captures has its flag (`0x100`).
- **Fix and ease:** trivial; swap the two bodies and skip 12 bytes for a float.

## 10. Strings from the client are read as UTF-8

- **Status:** Confirmed, by running ACE's `ReadString16L` on the bytes of `café ok` in code page 1252, where the `é` came back as U+FFFD, and live: our client said `café ok` on an ACE server, and ACE sent it back to the speaker as `caf? ok` (2026-11-30).
- **ACE:** `ReadString16L` (ACE.Common `BinaryReaderExtensions`) calls `ReadChars(length)` on a `BinaryReader` that `ClientMessage` makes with the default encoding, UTF-8. It counts characters, where the length on the wire counts bytes. ACE writes the same field in code page 1252 (`WriteString16L`).
- **Retail:** the field is a byte count and that many bytes, one per character (`AC1Legacy::PStringBase<char>::UnPack`, acclient.c:296509). The client converts text with code page 0, the system's, at every `to_spstring` call, so the bytes are Windows-1252 from nearly every client. Retail servers' own text is in it too: `0x92` for an apostrophe.
- **Impact:** a character above `0x7F` in a name or in chat arrives damaged. In that probe the read ended in the right place. A byte from `0xC2` to `0xF4` followed by one from `0x80` to `0xBF` would be taken together as one character, so the read would run past the string; that case wasn't run.
- **Fix:** read `length` bytes and decode them as ACE writes them.
- **Ease:** easy in the method. ACE.Server calls it in 45 places; none was checked.

## 11. Chat room messages: both sizes are 8 too large, and long text gets the wrong count

- **Status:** Confirmed by reading ACE's writer against retail's messages. ACE's own output wasn't captured: the live run since sent nothing to a chat room. What the retail client's chat library does with the sizes isn't known, because `chatclient.dll` isn't decompiled.
- **ACE:** `GameMessageTurbineChat` writes each size as `Position - sizePosition + 4`: the bytes from the size's own start, plus 4.
  - For a name of 128 characters or more it writes the text's length where the name's belongs.
  - For 128 or more it writes `0x80` and then the length's low byte, which drops the high bits from 256 up.
- **Retail:** each size is the number of bytes after it, in all 169,361 events and 735 responses from retail servers in 184 captures.
  - A count of 128 or more is `0x80 | (count >> 8)` and then the low byte: 975 of those events.
- **Impact:** the client hands its chat library the first size as the length of the data (`Client::ProcessLogonEventQueue`, acclient.c:77662), so 8 bytes more than there are. Text of 256 characters or more would be read short and the rest misread; whether ACE lets text that long through wasn't checked.
- **Fix:** `Position - sizePosition - 4` for both sizes, and write each string's own count in two bytes.
- **Ease:** easy, in the one class. `TurbineChatHandler` reads the client's request in retail's layout.
- **Here:** `TurbineChat.TryParse` doesn't check the sizes, so that it reads ACE's messages; `TurbineChat.WriteRequest` writes retail's.

## 12. Age and birth queries read a string where the client sends an object ID

- **Status:** Latent. Read in both codebases.
- **ACE:** `GameActionQueryAge` and `GameActionQueryBirth` read the argument with `ReadString16L`, and don't use it.
- **Retail:** the argument is one number, the character asked about, or 0 for the client's own (`CM_Character::Event_QueryAge`, acclient.c:697985). All 16 in the captures are 0.
- **Impact:** none while the number is 0, which reads as an empty string of the same length. The retail client sends another character's ID only for a player with the `PSR` flag who has someone selected (`ClientCommunicationSystem::DoAge`). ACE would then read part of the ID as a length.
- **Fix:** read a `uint`.
- **Ease:** easy.

## 13. The motion sent back for a client's movement state has no stance

- **Status:** Confirmed, in code, live and in captures. What a retail client then shows isn't traced.
- **ACE:** `MovementData(Creature, MoveToState)` takes the stance from the client's state only if the state names one (`rawState.Flags & CurrentStyle`), and the writer sends `(ushort)motion.CurrentStyle` ahead of the state. A client leaves out a stance that is the default, the peaceful one, so ACE sends 0. Seen live on 2026-11-30: `4CF70000 63900050 0500 0100 0000 0100 0000 0000 00000000`, three times.
- **Retail servers:** always sent the stance there, `0x3D` when peaceful: 0 of 588,504 motion updates in 30 captures have a 0, and in all 2,251,807 whole states in 181 captures it is the stance of the state that follows.
- **Retail client:** looks the number up and, if the object isn't in that stance, calls `CMotionInterp::DoMotion` with it before reading the state (`MovementManager::unpack_movement`, acclient.c:339492). For 0 that is command `0x80000000`. It then applies the state, whose own stance is the peaceful one unless the state names another (`CMotionInterp::move_to_interpreted_state`, acclient.c:344372).
- **Impact:** every other client near a player who moves in the peaceful stance gets the call with `0x80000000`. What `DoMotion` does with it isn't traced; the stance the object ends in is right either way.
- **Fix:** start `CurrentStyle` at `MotionStance.NonCombat` in that constructor.
- **Ease:** looks easy. Untested, and what else reads `MovementData.CurrentStyle` wasn't checked. `InterpretedMotionState` would then write the stance in the state too, where retail servers left the peaceful one out; the client reads it the same.

## 14. `/config HearRoleplayChat` is refused

- **Status:** Confirmed by reading ACE's `origin/master` at `97093ab2d`. Not run.
- **ACE:** `PlayerCommands.translateOptions` maps `HearRoleplayChat` to `"ListentoRoleplayChat"`, with a small "to". The option is `CharacterOption.ListenToRoleplayChat`, and `HandleConfig` reads the name with `Enum.TryParse(param, out CharacterOption ...)`, which is case-sensitive.
- **Retail:** not involved. `/config` is the server's command; the retail client sets options from its panel.
- **Impact:** `/config HearRoleplayChat on` answers "Unknown character option: HearRoleplayChat", so that option can't be set with the command. The other 52 names in the table map to the option whose flag has that name, or `HearPKDeath` for `HearPKDeaths`.
- **Fix and ease:** trivial: spell it `ListenToRoleplayChat`, or pass `ignoreCase: true`.

## 15. Using an object the server doesn't know, while trading, throws

- **Status:** Confirmed by reading ACE's `origin/master` at `c5a9ad07e`. Not run.
- **ACE:** `Player.HandleActionUseItem` (`Player_Use.cs:188`) takes `item` from `FindObject`, which returns null for an ID it doesn't find, and calls `item.IsBeingTradedOrContainsItemBeingTraded` when `IsTrading`, three lines before its own `if (item != null)`.
- **Retail:** not involved. The retail client uses only objects it knows, but an object can be gone from the server by the time the use arrives.
- **Impact:** a `NullReferenceException` in the action handler for a player with a trade window open, and no `UseDone` for that use, so the retail client's busy count stays up. What ACE does with the exception isn't traced.
- **Fix and ease:** trivial: test `item != null` first. `HandleActionUseWithTarget` already returns before its trade check when either object is missing.

## 16. Three defects in physics code that only a client would run

- **Status:** Latent. Confirmed by reading ACE's `origin/master` at `c5a9ad07e` and the decompilation. Not run: nothing outside the physics folder calls `ConstrainTo`, `InterpolateTo`, `MoveOrTeleport` or `set_state`.
- **ACE:**
  - `ConstraintManager.adjust_offset` ends with `ConstraintPosOffset = offset.Origin.Length();`.
  - `InterpolationManager`: nothing creates `PositionQueue`. `adjust_offset(AFrame frame, ...)` takes a struct by value, so its `frame = offset` is lost. `UseTime`'s loop starts at `ElementAt(PositionQueue.Count)`.
  - `PhysicsObj.set_state` never assigns the new state, and passes the old one to `set_nodraw` and `set_hidden`.
- **Retail:**
  - `ConstraintManager::adjust_offset` adds the offset's length to `constraint_pos_offset`: the leash measures how far the object has moved since the server's last position.
  - `InterpolationManager::adjust_offset` takes a `Frame *`.
  - `CPhysicsObj::set_state` stores `new_state` before anything else.
- **Impact:** none on the server. In a client, the leash would never tighten, the first interpolated position would throw, and a state change from the server would be lost.
- **Fix and ease:** easy. They are fixed in phase 3 of [ACE.Physics-migration.md](ACE.Physics-migration.md), with the rest of the client's paths, which [ACE.Physics.md](ACE.Physics.md#where-the-port-stands-for-a-client) lists.

## 17. Three trade events carry other values than retail's

- **Status:** Confirmed by reading ACE's `origin/master` at `a3e62c01f`, and by the trades in 89 captures: `pcaps-20170203071513`, `pcaps2-20170203071709` and `Tiderius-playthrough-early-level-pcap-2017-01` in `02-03-2017`, and `CatDevnull-01-30-2107-Aerbax-Citadel` in `02-02-2017`. `RetailTradeTests` in `Mag-ACClient.Core.Tests` prints these counts for a folder named in `ACE_CAPTURE_SWEEP`.
- **ACE:**
  - `GameEventRegisterTrade` writes 0 for the trade's stamp.
  - After a trade goes through, `Player.FinalizeTrade` sends each player a `GameEventResetTrade` that names that player (`HandleActionResetTrade(Guid)`).
  - `GameEventCloseTrade` writes an `EndTradeReason`: 1 by default, which is every close a player asks for, and 2 on entering combat. Its third value, `Canceled = 0x51`, is unused.
- **Retail:**
  - The stamp is a double that isn't 0 in the trades looked at (`5349DEB60202C041` on the wire in the CatDevnull capture). The client keeps it (`Trade::Register`) and sends it back when it accepts (`Trade::Pack`).
  - Of 64 resets, the 53 that come straight after an acceptance all name nobody: the source is 0. The other 11 all name a player.
  - Of 80 closes, the 34 that follow the capture's own player closing the trade all carry `0x451`, which is `WeenieError.TradeClosed`. Of the other 46, 32 carry 2 and 14 carry `0x451`. None carries 1 or `0x51`. What sets 2 apart wasn't traced.
- **Impact:** nothing a retail player sees. The client only stores the stamp, and its trade window ignores the reset's source and the close's reason (`gmSecureTradeUI::RecvNotice_ResetTrade`, `RecvNotice_CloseTrade`). Decal hands both to plugins (`ResetTradeEventArgs.TraderId`, `EndTradeEventArgs.ReasonId`). ACE reads the stamp in `GameActionAcceptTrade` and drops it.
- **Fix and ease:** easy for two of them: 0 as the reset's source after a trade that went through, and `0x451` for a close a player asked for. ACE's `0x51` may be that `0x451` with a digit lost. When retail closes with 2, and what its stamp counts, aren't known.

## Checked, no issue

- **Creating a character:** `CharacterCreateInfo.Unpack` reads the fields in the order the retail client packs them (`ACCharGenResult::CG_Pack`, acclient.c:498309), and leaves the sum at the end unread. All 12 creates in the captures have 55 skills, which is the count ACE insists on.
- **Deleting a character:** ACE takes the request's number as a place in the list it sent, as the retail client means it: in all 5 deletes in the captures the character at that place is the one the next list marks.
- **Leaving the world:** ACE answers the request with the empty log-off, the character list and the server's name, as retail servers did. Seen live: 6.0 s after the request (2026-11-30).
- **Teleports:** ACE sends the teleport message and one position under the new teleport number. Retail servers sent a second position later; the retail client's answer to the first is the same either way. By reading only.
- **Commands:** the retail client turns a leading `/` into `@` before it sends a command it doesn't know as speech, so ACE checking for `@` alone is right (`ClientCommunicationSystem::OnChatCommand`, acclient.c:426126).

- **Public string updates:** ACE writes the property before the object (`GameMessagePublicUpdatePropertyString`), as retail servers did (captures). The retail client reads the object first (`UIQueueManager::HandleStringUpdateEvents`, acclient.c:393994), so on a retail client the update names an object that doesn't exist and does nothing. That is the 2013 client; whether a later one differs isn't known. ACE can't rename an object for a retail client this way.
- **Position reports:** `GameActionAutonomousPosition` reads the position, the four sequences and the contact byte as retail writes them (`AutonomousPositionPack::Pack`, acclient.c:323934).
- **A channel's echo:** ACE sends the sender's own text back with no name (`GameEventChannelBroadcast`), as retail servers did: 681 of the 701 nameless broadcasts in captures were the client's own text.
- **Appraisals:** `AppraiseInfo`'s writer and its armor, creature, weapon and hook profiles put the parts in the order the retail client reads them, with the same widths (`AppraisalProfile::UnPack`). By reading only.
- **State, parent and refusal:** `GameMessageSetState`, `GameMessageParentEvent` and `GameEventInventoryServerSaveFailed` have the layouts the retail client reads. ACE's states and motion updates from the 2026-11-30 runs read to their last byte; no parent update or refusal has been seen from ACE.
- **Item messages:** ACE's writers for the three item moves, the pickup, the stack size and the integer update have the layouts the retail client reads. By reading only.
- **A blow begun:** ACE sends `GameEventCombatCommenceAttack` only for the blows after an attack's first (`Player_Melee.Attack`, when `subsequent`). Retail servers did the same: in 120 captures there are 525 attacks done and 338 blows begun, and the difference is about the number of attacks asked for (148 melee, plus missile attacks, which weren't counted).
- **A blow landed:** `GameEventAttackerNotification` writes the attack's conditions in eight bytes, where the retail client reads four (`UIQueueManager::ProcessNetBlobData`, case `0x1B1`, acclient.c:394716). Retail servers sent eight too: all 441 of these events in 120 captures end with eight bytes after the critical flag.

- **`0x8000` is a real disconnect.** Retail's `ClientNet::LogOffServer` (acclient.c:371626) sends it when the client logs off: empty, plain checksum, seqID 0, to every connection. A ends with one. ACE's name (`Disconnect`) and handling (end the session) match, and `NetworkManager` routes it to the session by header ID and endpoint. acclient-AI-RE `02-networking.md` §2 says `0x8000` is never sent; that's wrong, because `LogOffServer` builds the header inline without naming `CEmptyHeader`.
- **Resent ConnectResponses:** retail resends every 0.333 s. After the first, ACE's session has left `AuthConnectResponse`, so the rest match nothing and are dropped quietly.
- **Queue 7:** ACE's only message on a queue retail doesn't register, `GameMessageAutonomousPosition`, is never sent (commented out at `Player.cs:686`).
- **Resend checksums:** retail computes the header checksum at send time over the header as sent, flags included (acclient.c:369247; `FlowQueue::TransmitAcks` keeps only the payload checksum). ACE recomputes it the same way after setting `Retransmission`.
- **ServerSwitch:** ACE never sends one (`PacketOutboundServerSwitch` is never constructed). The client then takes its current server from the first ConnectRequest (acclient.c:373306–373309), which is right for one server. Retail servers send one after each world connect, with a rising sequence number (A). The dead class's payload `{0x18, 0}` fits retail's `{dwSeqNo, Type}`; its "server ID" comment is wrong.
- **Fragment blob IDs:** ACE sets `Id = 0x80000000`: ephemeral, ordering type 0, stamp 0. Retail servers mix ephemeral and not, with type 3, their server ID and real stamps (A–C). The client doesn't need them. Every queue 9 blob goes through `HandleOrderingForBlob`, which orders by the `0xF7B0` header in the payload (acclient.c:395454, 395570). Ephemeral dedup (`FragIsObsoleteEmphemeral`) is keyed on the sequence ID, which ACE never reuses, so it drops nothing.
- **Flow:** the client ignores Flow it receives (`ClientNet::ProcessOptionalHeader` returns at `0x8000000`, and `SharedNet` has no case), so ACE not sending it has no effect. Retail servers do send it (A–C). ACE ignoring the client's Flow affects only ACE's own pacing.
- **`interval_`:** retail servers advance it every 0.5 s per connection, from 0 (A–C); ACE writes `(ushort)` seconds. The client only checks that it's newer, to decide when to send Flow (acclient.c:372137), and ACE ignores Flow.
- **EchoResponse from a client isn't parsed:** `PacketHeaderOptional.Unpack` has no case for `0x4000000`. Nothing sends one today, because ACE never sends an EchoRequest. If ACE ever does, it has to parse the answer first: the answer comes in a sequenced packet, and one that fails its checksum would be asked for again and again.
- **CICMDCommand:** the client sends `{1, 0}` to port + 1 every 110 s (A–C). ACE accepts and ignores it (`NetworkManager`). What a retail server did with it is unknown.

## Not yet checked

- **`iteration_` on reconnect:** retail servers vary it between connections (1 to 25 in A–C, not always rising); ACE always writes 1. Within a connection the client only needs it to stay the same. But the client ignores a ConnectRequest whose iteration matches a still-live connection to the same server ID (`ClientNet::HandleConnectionRequest`, acclient.c:373248–373253). Whether a retail client can reconnect to ACE while its old connection is live isn't traced.
