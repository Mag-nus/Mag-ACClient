# ACE.Networking plan

A network protocol library for Asheron's Call, derived from ACE.Server's `Network/` folder (`../ACE/Source/ACE.Server/Network`, ACE commit `b5991b693`). The client is its first user.

**Status:** planned, not started.

## Decisions

- **Both directions.** Every type can be used by a client or a server. Names that assume the server's side are made neutral (see [Adapt](#adapt)).
- **First pass is transport only:** packets, fragments, checksums, sequences, the reliable connection, enums and base message types. Individual messages are added as the client needs them, starting with login and the character list.
- **Project:** `Source/ACE.Networking`, netstandard2.0, LangVersion 14, references `ACE.Common` and `ACE.Entity`. Namespace `ACE.Networking`.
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
| `NetworkSession` | `NetworkConnection` | Keep the reliability core: ordering, NAKs, the resend cache, ack and time sync timers, reassembly, bundling. Replace server calls with events (message received, disconnected) and an injected clock in place of `Timers.PortalYearTicks`. |

### Leave out

Server-only: `Session`, `ConnectionListener`, `SocketManager`, `Managers/*`, `Handlers/*`, `NetworkStatistics`, the speed-hack check in `NetworkSession.VerifyEcho`, `GameMessageAttribute`, `GameActionAttribute`, `ChatPacket`, `Motion/*`, `Structure/*`, and all individual messages, events and actions. A small UDP transport replaces the listeners.

## Optional header fields

Fields follow the packet header in ascending bit order. **Client** shows what the client must do to talk to ACE: read what ACE sends (R), write what ACE reads (W). Fields marked — are parsed only so the rest of the packet stays aligned. Sizes come from aclogview's `PacketHeaders.cs`.

| Flag | Bit | Bytes | Client |
|---|---|---|---|
| ServerSwitch | 0x100 | 8 | R/W |
| LogonServerAddr | 0x200 | 16 | — |
| EmptyHeader1 | 0x400 | 0 | — |
| Referral | 0x800 | 32 | R |
| RequestRetransmit (NAK) | 0x1000 | 4 + 4 per sequence | R/W |
| RejectRetransmit | 0x2000 | 4 + 4 per sequence | R/W |
| AckSequence | 0x4000 | 4 | R/W |
| Disconnect | 0x8000 | 0 | W |
| LoginRequest | 0x10000 | rest of packet | W |
| WorldLoginRequest | 0x20000 | 8 | W |
| ConnectRequest | 0x40000 | 32 | R |
| ConnectResponse | 0x80000 | 8 | W |
| NetError | 0x100000 | 8 | — |
| NetErrorDisconnect | 0x200000 | 8 | W |
| CICMDCommand | 0x400000 | 8 | W |
| TimeSync | 0x1000000 | 8 | R/W |
| EchoRequest | 0x2000000 | 4 | W |
| EchoResponse | 0x4000000 | 8 | R |
| Flow | 0x8000000 | 6 | W |

## Client connection flow

1. Send LoginRequest to the server's port P (ACE default 9000), with a plain checksum.
2. Receive ConnectRequest from P: server time, cookie, the client's net ID, and two ISAAC seeds.
3. Send ConnectResponse (the cookie) to **P + 1**. ACE accepts ConnectResponse only on P + 1. From then on the server sends from P + 1 and the client keeps sending to P.
4. From then on checksums are encrypted:
   - The client signs outgoing packets with `ISAAC(IncomingSeed)`, consuming keys in strict order.
   - The client verifies incoming packets with `CryptoSystem(OutgoingSeed)`, which searches ahead to tolerate lost or reordered packets.
   - The seed names are from the server's side, as ACE writes them.

## Steps

1. Create the project and add it to `Mag-ACClient.slnx`. Bring over the [Copy](#copy) files and build.
2. Optional header, inbound and outbound packets. Add unit tests: pack/unpack round trips and checksums.
3. Handshake packets, both readers and writers.
4. `NetworkConnection` and the UDP transport.
5. **Milestone:** log in to a local ACE server and receive the character list as a raw message.

Next comes `Mag-ACClient-cli` (see [TODO](TODO.md)).
