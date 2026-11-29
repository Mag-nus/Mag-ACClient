#!/usr/bin/env python3
"""Summarize AC transport-layer behavior in packet captures.

Usage: python3 tools/acpcap.py <file.pcap> [...]

Per capture and direction (C>S, S>C), it reports:
- checksum mode per header type, and which headers NAKs share a packet with;
- iteration_ values, and how fast each server connection advances interval_;
- fragment blob IDs: ephemeral flag, ordering type, server ID, stamp;
- cadence of EchoRequest, TimeSync, Flow, PAK and CICMD per connection;
- EchoResponse holding times;
- every rare header (0x8000, NetErrorDisconnect, ServerSwitch, Referral...) with its payload.

Standard library only. Reads classic pcap (not pcapng) with IPv4/UDP. A port in
9000-9100 is taken to be the server. Every packet's headers and fragments must
add up to its datalen_, so "bad" counts flag a wrong header size.
"""

import statistics
import struct
import sys
from collections import Counter, defaultdict

SERVER_PORTS = range(9000, 9101)
ENCRYPTED, FRAGMENTS = 0x2, 0x4

# Optional headers in wire order: (mask, name, size). None: u32 count, then u32 each. -1: rest of packet.
OPTIONAL = [
    (0x100, 'ServerSwitch', 8), (0x200, 'LogonServerAddr', 16), (0x400, '0x400', 0),
    (0x800, 'Referral', 32), (0x1000, 'NAK', None), (0x2000, 'EmptyAck', None),
    (0x4000, 'PAK', 4), (0x8000, '0x8000', 0), (0x10000, 'LoginRequest', -1),
    (0x20000, 'WorldLoginRequest', 8), (0x40000, 'ConnectRequest', 32),
    (0x80000, 'ConnectResponse', 8), (0x100000, 'NetError', 8),
    (0x200000, 'NetErrorDisconnect', 8), (0x400000, 'CICMD', 8), (0x1000000, 'TimeSync', 8),
    (0x2000000, 'EchoRequest', 4), (0x4000000, 'EchoResponse', 8), (0x8000000, 'Flow', 6),
]
CADENCE = ('EchoRequest', 'TimeSync', 'Flow', 'PAK', 'CICMD', 'EchoResponse')
RARE = ('0x400', '0x8000', 'ServerSwitch', 'LogonServerAddr', 'Referral', 'NetError',
        'NetErrorDisconnect', 'WorldLoginRequest')


def udp_payloads(path):
    """Yield (time, src port, dst port, payload) for each IPv4 UDP datagram."""
    with open(path, 'rb') as f:
        data = f.read()
    magic = data[:4]
    if magic in (b'\xd4\xc3\xb2\xa1', b'\x4d\x3c\xb2\xa1'):
        endian = '<'
    elif magic in (b'\xa1\xb2\xc3\xd4', b'\xa1\xb2\x3c\x4d'):
        endian = '>'
    else:
        sys.exit(f'{path}: not a classic pcap file')
    tick = 1e9 if magic in (b'\x4d\x3c\xb2\xa1', b'\xa1\xb2\x3c\x4d') else 1e6
    link = struct.unpack(endian + 'I', data[20:24])[0]
    off = 24
    while off + 16 <= len(data):
        sec, frac, incl, _ = struct.unpack(endian + 'IIII', data[off:off + 16])
        frame = data[off + 16:off + 16 + incl]
        off += 16 + incl
        if link == 1:  # Ethernet, with optional VLAN tags
            p, ethertype = 14, struct.unpack('>H', frame[12:14])[0]
            while ethertype == 0x8100:
                ethertype = struct.unpack('>H', frame[p + 2:p + 4])[0]
                p += 4
            if ethertype != 0x0800:
                continue
        elif link in (12, 101, 228):  # raw IP
            p = 0
        elif link == 0:  # BSD loopback
            p = 4
        elif link == 113:  # Linux cooked
            p = 16
        else:
            continue
        ip = frame[p:]
        if len(ip) < 20 or ip[0] >> 4 != 4 or ip[9] != 17:
            continue
        udp = ip[(ip[0] & 15) * 4:]
        if len(udp) >= 8:
            sport, dport = struct.unpack('>HH', udp[:4])
            yield sec + frac / tick, sport, dport, udp[8:]


def parse(payload):
    """Split an AC packet into header fields, optional headers and fragments. Returns a dict or an error string."""
    if len(payload) < 20:
        return 'short'
    seq, flags, _, rec, interval, size, iteration = struct.unpack('<IIIHHHH', payload[:20])
    body = payload[20:]
    if size != len(body):
        return 'datalen'
    off, headers = 0, {}
    for mask, name, n in OPTIONAL:
        if not flags & mask:
            continue
        if n is None:
            n = 4 + 4 * struct.unpack('<I', body[off:off + 4])[0]
        elif n == -1:
            n = len(body) - off
        headers[name] = body[off:off + n]
        off += n
    frags = []
    if flags & FRAGMENTS:
        while off + 16 <= len(body):
            blob_seq, blob_id, count, frag_size, index, queue = struct.unpack('<IIHHHH', body[off:off + 16])
            if frag_size < 16:
                return 'fragment size'
            frags.append((blob_seq, blob_id, queue))
            off += frag_size
    if off != len(body):
        return f'length (flags {flags:#x})'
    return dict(seq=seq, flags=flags, rec=rec, interval=interval, iteration=iteration, headers=headers, frags=frags)


def gaps(times):
    d = [b - a for a, b in zip(times, times[1:])]
    if not d:
        return f'n={len(times)}'
    common = ', '.join(f'{s}s:{c}' for s, c in Counter(round(x) for x in d).most_common(4))
    return f'n={len(times)} median={statistics.median(d):.2f}s min={min(d):.2f} max={max(d):.2f} (most common: {common})'


def report(path):
    counts = defaultdict(Counter)
    times = defaultdict(list)       # (direction, server port, header) -> times
    intervals = defaultdict(list)   # (server port, recID, iteration) -> (time, interval_)
    holds, rare, connects = [], [], []
    start = None

    for t, sport, dport, payload in udp_payloads(path):
        if (sport in SERVER_PORTS) == (dport in SERVER_PORTS):
            continue
        start = start if start is not None else t
        direction, port = ('S>C', sport) if sport in SERVER_PORTS else ('C>S', dport)
        p = parse(payload)
        if isinstance(p, str):
            counts[direction]['bad: ' + p] += 1
            continue
        flags, headers = p['flags'], p['headers']
        mode = 'encrypted' if flags & ENCRYPTED else 'plain'
        counts[direction]['packets'] += 1
        counts[direction + ' iteration_'][p['iteration']] += 1
        if direction == 'S>C' and p['seq']:
            intervals[(port, p['rec'], p['iteration'])].append((t, p['interval']))
        if 'NAK' in headers:
            others = '+'.join(n for n in headers if n != 'NAK') or 'alone'
            counts[direction + ' NAK'][f'{mode}, with {others}{" +frags" if p["frags"] else ""}'] += 1
        for name in CADENCE:
            if name in headers:
                times[(direction, port, name)].append(t)
                counts[direction + ' ' + name][mode] += 1
        if direction == 'S>C' and 'EchoResponse' in headers:
            holds.append(struct.unpack('<ff', headers['EchoResponse'])[1])
        if 'ConnectRequest' in headers:
            connects.append(f'+{t - start:.0f}s port {port} recID {p["rec"]} iteration {p["iteration"]} interval {p["interval"]}')
        for name in RARE:
            if name in headers:
                rare.append(f'+{t - start:.1f}s {direction} port {port} {name} flags={flags:#x} seq={p["seq"]} payload={headers[name].hex() or "-"}')
        for blob_seq, blob_id, queue in p['frags']:
            kind = 'ephemeral' if blob_id & 0x80000000 else 'ordered'
            stamp = 'stamp' if blob_id & 0xFFFF else 'no stamp'
            counts[direction + ' blob ID'][f'{kind} type={(blob_id >> 24) & 0x1F} server={(blob_id >> 16) & 0xFF} queue={queue} {stamp}'] += 1

    print(f'== {path}')
    for key in sorted(counts):
        print(f'{key}: {dict(counts[key].most_common(10))}')
    for (direction, port, name), ts in sorted(times.items()):
        print(f'cadence {direction} port {port} {name}: {gaps(ts)}')
    for (port, rec, iteration), iv in sorted(intervals.items()):
        if len(iv) >= 50:
            steps = sum(s for s in (((b - a) & 0xFFFF) for (_, a), (_, b) in zip(iv, iv[1:])) if s < 0x8000)
            span = iv[-1][0] - iv[0][0]
            print(f'interval_ port {port} recID {rec} iteration {iteration}: {steps / span:.2f}/s over {span:.0f}s')
    if holds:
        print(f'EchoResponse holding time: n={len(holds)} min={min(holds):.3f} median={statistics.median(holds):.3f} max={max(holds):.3f}')
    for line in connects + rare:
        print(line)


if __name__ == '__main__':
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    for arg in sys.argv[1:]:
        report(arg)
