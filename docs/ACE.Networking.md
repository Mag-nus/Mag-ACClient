# ACE.Networking plan

A network protocol library for Asheron's Call, derived from ACE.Server's `Network/` folder (`../ACE/Source/ACE.Server/Network`, ACE commit `b5991b693`). The client is its first user.

**Status:** planned, not started.

## Decisions

- **Both directions.** Every type can be used by a client or a server. Names that assume the server's side are made neutral (see [Adapt](#adapt)).
- **Retail defines client behavior.** What the client role sends, when, how often and in what format comes from the retail client ([Retail client behavior](#retail-client-behavior)), not from ACE's server code. ACE's code is the implementation. Code comments cite the retail function a behavior comes from, e.g. `// retail: ClientNet::LogonUseTime`.
- **First pass is transport only:** packets, fragments, checksums, sequences, the reliable connection, enums and base message types. Individual messages are added as the client needs them, starting with login and the character list.
- **Project:** `Source/ACE.Networking`, net10.0, LangVersion 14 (like the other ACE libraries), references `ACE.Common` and `ACE.Entity`. Namespace `ACE.Networking`.
- **Fix ACE too.** A discrepancy or bug found in ACE's code is logged in [ACE-ISSUES.md](ACE-ISSUES.md) and fixed here and in ACE. The ACE fix is made from a session in `../ACE`. Most of them are in code this library takes from ACE (`PacketHeaderOptional`, `NetworkSession`).
- **Stay diffable against ACE:** keep ACE's file and member names unless a rename is listed here.

## From ACE.Server

### Copy

Namespace change only.

- `Packet`, `PacketHeader`, `PacketHeaderFlags`, `PacketHeaderFlagsUtil`, `PacketFragment`, `PacketFragmentHeader`
- `GameMessageGroup`, `GameMessages/GameMessage`, `GameMessages/GameMessageOpcode`
- `GameAction/GameActionType`, `GameEvent/GameEventType`
- `Sequence/ISequence`, `Sequence/UIntSequence`
- `Enum/NetAuthType`

### Adapt

| ACE | ACE.Networking | Change |
|---|---|---|
| `ClientPacket` | `InboundPacket` | Drop `NetworkStatistics`. |
| `ClientPacketFragment` | `InboundPacketFragment` | None beyond the rename. |
| `ServerPacket` | `OutboundPacket` | None beyond the rename. |
| `ServerPacketFragment` | `OutboundPacketFragment` | None beyond the rename. |
| `ClientMessage` | `InboundMessage` | None beyond the rename. |
| `PacketHeaderOptional` | same | Read and write every field in the [table below](#optional-header-fields). ACE only reads fields clients send and only writes Ack and Flow. |
| `MessageBuffer`, `MessageFragment`, `NetworkBundle` | same | Use the renamed fragment types. |
| `GameEvent/GameEventMessage` | same | Take the player GUID and event sequence as arguments instead of a server `Session`. |
| `Packets/*` | same, minus `Inbound`/`Outbound` in names | Each handshake packet gets both a reader and a writer. |
| `SessionConnectionData` | `ConnectionData` | Server role generates the seeds and cookie; client role takes them from ConnectRequest. |
| `NetworkSession` | `NetworkConnection` | Keep the reliability core: ordering, NAKs, the resend cache, ack and time sync timers, reassembly, bundling. Replace server calls with events (message received, disconnected) and an injected clock in place of `Timers.PortalYearTicks`. The client role uses retail timings, which differ from ACE's server values. |

### Leave out

Server-only: `Session`, `ConnectionListener`, `SocketManager`, `Managers/*`, `Handlers/*`, `NetworkStatistics`, the speed-hack check in `NetworkSession.VerifyEcho`, `GameMessageAttribute`, `GameActionAttribute`, `ChatPacket`, `Motion/*`, `Structure/*`, and all individual messages, events and actions. A small UDP transport replaces the listeners.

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
| EchoRequest | 0x2000000 | 4 | W |
| EchoResponse | 0x4000000 | 8 | R |
| Flow | 0x8000000 | 6 | W |

## Retail client behavior

What the client role must do on the wire. Source: `../acclient-AI-RE/2013-09 11.4186/docs/02-networking.md`; the 2015 build is the same unless that repo's doc 13 says otherwise.

**Login and connect**

1. **LoginRequest** to port P (ACE default 9000):
   - seqID 0, recID 0, iteration 0, flags `0x10000`, plain checksum.
   - Body: version `"1802"`, auth type 2 (account and password), auth flags 0.
   - Resent every 2.0 s, at most 20 times (`ClientNet::LogonUseTime`).
2. **ConnectRequest** arrives from P: server time, cookie, the client's net ID, OutgoingSeed, IncomingSeed.
3. **ConnectResponse** (the cookie) goes to **P + 1**. It's resent every 0.333 s until the connection is up (`SendConnectAck`, `ClientNet::ProcessConnection` state 4). Everything else is still sent to P.
4. **Encrypted checksums** from then on. Only the checksum is encrypted; payloads are plaintext.
   - Outgoing packets are signed with `ISAAC(IncomingSeed)`.
   - Incoming packets are verified with `CryptoSystem(OutgoingSeed)`.
   - The seed names are from the server's side.

**Reliability**

- NAKs at most every 0.6 s (`EnqueueNaks`), with at most 115 sequence IDs each.
- PAKs (AckSequence) at most every 2.0 s (`EnqueuePak`).
- A resend reuses the original seqID and encrypted checksum, with flags `0x3`, or `0x7` when it carries fragments (`FlowQueue::TransmitAcks`).
- A packet whose seqID is more than `0x7FFF` above the highest received is rejected (`SeqIDSanityCheck`).

**Fragments and queues**

- Up to 448 data bytes per fragment, 464 bytes on the wire (`NetBlob::Fragmentize`).
- Fragment `Id` (the blob ID's high word):
  - `0x23000000` for queues 4, 5 and 8, which go to the logon connection; `0x03000000` otherwise (`Proto_UI::SendBlob`).
  - The ordering stamp goes in its low 16 bits.
- Received fragments on queue 0 or 12 and above are rejected. The client registers queues 2, 4, 5, 9 and 10 (`Client::AddNetQueue`).

**Timeouts and disconnect**

- No data for 140 s means the connection is dead (`ClientNet::ProcessConnection`).
- A dropped world connection reconnects through the referral path. Referrals retry every 0.333 s, about 840 times.
- Logging off sends an empty `0x8000` to every connection: plain checksum, seqID 0 (`ClientNet::LogOffServer`).
- `0x200000` (an 8-byte NetError) goes out only in reply to the server's own, or after the 140 s timeout (`FlowQueue::Empty`).

**Idle cadence and checksums** (decompilation, matched against the captures cited in [ACE-ISSUES.md](ACE-ISSUES.md))

- The local interval advances every 0.5 s (`FlowQueue::Empty`), starts at 1, and goes in `interval_`. `iteration_` echoes the server's value from ConnectRequest.
- Every 6 intervals (3 s), TimeSync (client time) and EchoRequest are queued together (`ClientFlowQueue::IncrementLocalInterval`). They ride the next sequenced packet, so on the wire the gaps are mostly 2 s and 4 s.
- Every 220 intervals (110 s), CICMDCommand `{1, 0}` goes to port + 1 with a plain checksum and seqID 0.
- Flow `{bytes received, previous remote interval}` is queued whenever a packet arrives with a newer remote `interval_` (`SharedNet::ProcessNewRemoteInterval`).
- A packet gets an encrypted checksum and a new seqID if it carries fragments or a non-disposable header: TimeSync, EchoRequest, Flow, NetErrorDisconnect. Otherwise it has a plain checksum and the last seqID sent; a NAK or PAK on its own is plain (`NetPacket::AddOptionalHeader`, `FlowQueue::TransmitNewPackets`).

## Steps

1. Create the project and add it to `Mag-ACClient.slnx`. Bring over the [Copy](#copy) files and build.
2. Optional header, inbound and outbound packets. Add unit tests: pack/unpack round trips and checksums.
3. Handshake packets, both readers and writers.
4. `NetworkConnection` and the UDP transport.
5. **Milestone:** log in to a local ACE server and receive the character list as a raw message.

Next comes `Mag-ACClient-cli` (see [TODO](TODO.md)).
