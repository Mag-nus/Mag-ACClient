# ACE issues

Discrepancies from retail and bugs found in ACE's code while building the client. We fix them in ACE too, not just in our copies.

**Process**

1. **Log** the issue here: what ACE does, what retail does (cite acclient-AI-RE), and the impact.
2. **Confirm** it against the decompilation and, where possible, a packet capture or a test.
3. **Fix** it in `../ACE` (the `Mag-nus/ACE` fork), one branch per fix so each can become its own PR to `ACEmulator/ACE`. Apply the same fix to this repo's copies (`Source/ACE.*`, ACE.Networking).
4. **Record** the branch or PR here.

Status is one of: **Candidate**, **Confirmed**, **Fixed**.

## 1. EchoResponse holding time is wrong

- **Status:** Confirmed. What reads the round-trip averages isn't traced yet.
- **ACE:** `NetworkSession.WriteOptionalHeaders` writes `(float)Timers.PortalYearTicks - bundle.ClientTime` as the second float.
- **Retail:** the second float is the holding time: how long the responder held the request before replying (`CEchoResponseHeader::UpdateTimeSensitivePayload`, acclient.c:369838). The client computes round-trip time as `local_time - LocalTime - HoldingTime` and adds it to its link-status averages (`ClientNet::ProcessOptionalHeader`, acclient.c:372736–372743).
- **Impact:** every round-trip sample a retail client takes against ACE is wrong.
- **Fix:** record when the EchoRequest arrived, and send the elapsed time.

## 2. NetErrorDisconnect payload isn't parsed

- **Status:** Candidate. Confirm the payload size with a capture or a retail client against ACE.
- **ACE:** `PacketHeaderOptional.Unpack` has no case for `0x200000`, so its payload is left out of the optional-header checksum. `NetworkSession.ProcessPacket` checks the flag only after `VerifyCRC`.
- **Retail:** sends `0x200000` with a packed `NetError` (`ID_NetError_None`) when the connection is closing (acclient.c:376050–376054). aclogview reads 8 bytes.
- **Expected impact:** the checksum fails and ACE drops the packet, so the session waits for its timeout instead of ending immediately.
- **Fix:** parse NetError (`0x100000`) and NetErrorDisconnect (`0x200000`), 8 bytes each.

## 3. LoginRequest read uses the wrong offset

- **Status:** Confirmed by reading the code. Low priority.
- **ACE:** `PacketHeaderOptional.Unpack` calls `reader.BaseStream.Read(loginBytes, (int)position, (int)length)`. That passes the stream position as the offset into the destination buffer.
- **Impact:** it only works when LoginRequest is the first optional field. Retail's logon packet carries only `0x10000` (acclient.c:371698–371710), so it never triggers.
- **Fix:** use offset 0.

## 4. `0x8000` is named Disconnect

- **Status:** Confirmed. Low priority.
- **ACE:** names `0x8000` `Disconnect` and ends the session when it's set.
- **Retail:** never sends or handles `0x8000`. It disconnects with `0x200000` (acclient-AI-RE `02-networking.md` §2).
- **Impact:** none with retail clients, but the name is misleading.
