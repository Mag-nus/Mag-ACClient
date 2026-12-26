#!/usr/bin/env python3
"""Writes the portals of the world, for the client's routes, from a release of ACE's world database.

    python3 tools/portals.py ACE-World-Database-v0.9.296.sql.zip Source/Mag-ACClient.Core/Routes/portals.txt

The database is at https://github.com/ACEmulator/ACE-World-16PY-Patches/releases (AGPL-3.0). Only portals that stand in the world by themselves are
written: not those that something summons, nor a house's. The spells are those that take the character to a place of their own, and that a player can have:
from a scroll, or in a gem, a wand or the like.
"""
import io
import re
import sys
import zipfile

PORTAL = 7                                     # WeenieType.Portal
SCROLL, CASTER, GEM = 34, 35, 38               # WeenieType
SPELL = 28                                     # PropertyDataId.Spell
DESTINATION = 2                                # PositionType.Destination
MIN_LEVEL, MAX_LEVEL, RESTRICTIONS = 86, 87, 111   # PropertyInt.MinLevel, MaxLevel, PortalBitmask
NAME, QUEST = 1, 37                            # PropertyString.Name, QuestRestriction

VALUE = re.compile(r"'((?:[^'\\]|\\.|'')*)'|([^,()']+)")
TABLES = ('landblock_instance', 'landblock_instance_link', 'points_of_interest', 'spell', 'weenie', 'weenie_properties_d_i_d', 'weenie_properties_int',
          'weenie_properties_position', 'weenie_properties_string')


def split(line):
    """The rows of an INSERT, each as a list of texts."""
    row = None
    at = line.index('VALUES') + 6
    while at < len(line):
        c = line[at]
        if c == '(':
            row = []
            at += 1
        elif c == ')':
            yield row
            row = None
            at += 1
        elif c in ', ;\r\n' and row is None or c == ',':
            at += 1
        else:
            m = VALUE.match(line, at)
            row.append(re.sub(r"\\(.)|''", lambda e: e.group(1) or "'", m.group(1)) if m.group(1) is not None else m.group(2))
            at = m.end()


def read(path):
    tables = {name: [] for name in TABLES}
    with zipfile.ZipFile(path) as archive, archive.open(archive.namelist()[0]) as raw:
        for line in io.TextIOWrapper(raw, 'utf-8', newline='\n'):
            m = re.match(r'INSERT INTO `(\w+)`', line)
            if m and m.group(1) in tables:
                tables[m.group(1)].extend(split(line))
    return tables


def place(cell, *numbers):
    return f"{int(cell):08X} " + ' '.join(f"{float(n):.3f}".rstrip('0').rstrip('.') for n in numbers)


def main(source, target):
    tables = read(source)
    kinds = {row[0]: (row[1], int(row[2])) for row in tables['weenie']}
    portals = {wcid for wcid, (_, kind) in kinds.items() if kind == PORTAL}

    ints, texts, destinations = {}, {}, {}
    for _, wcid, kind, value in tables['weenie_properties_int']:
        if wcid in portals:
            ints[wcid, int(kind)] = int(value)
    for _, wcid, kind, value in tables['weenie_properties_string']:
        if wcid in portals:
            texts[wcid, int(kind)] = value
    for row in tables['weenie_properties_position']:
        if int(row[2]) == DESTINATION:
            destinations[row[1]] = row[3:7]

    # A portal whose weenie names no destination leads to the spot that it is linked to.
    spots = {row[0]: row[2:6] for row in tables['landblock_instance'] if kinds.get(row[1], ('',))[0] == 'portaldestination'}
    linked = {row[1]: spots[row[2]] for row in tables['landblock_instance_link'] if row[2] in spots}

    lines = set()
    for row in tables['landblock_instance']:
        guid, wcid = row[0], row[1]
        to = linked.get(guid) or destinations.get(wcid)
        allowed = ints.get((wcid, RESTRICTIONS), 1)
        if wcid not in portals or to is None or int(to[0]) == 0:
            continue
        lines.add('|'.join((texts.get((wcid, NAME), ''), place(*row[2:6]), place(*to), str(ints.get((wcid, MIN_LEVEL), 0)), str(ints.get((wcid, MAX_LEVEL), 0)),
                            f"{allowed:X}", texts.get((wcid, QUEST), ''))))

    places = [f"{name}|{place(*destinations[wcid])}" for _, name, wcid, _ in tables['points_of_interest'] if wcid in destinations]

    owned = {row[3] for row in tables['weenie_properties_d_i_d'] if int(row[2]) == SPELL and kinds[row[1]][1] in (SCROLL, CASTER, GEM)}
    recalls = [f"{int(row[0])}|{row[1]}|{place(*row[49:53])}" for row in tables['spell'] if row[0] in owned and row[49] not in ('NULL', '0')]

    with open(target, 'w', encoding='utf-8', newline='\n') as out:
        out.write(f"# From {re.sub(r'.*/', '', source)} (ACEmulator/ACE-World-16PY-Patches, AGPL-3.0), by tools/portals.py.\n")
        out.write("# A place: its name, and where it is.\n[places]\n" + '\n'.join(sorted(places)) + '\n')
        out.write("# A portal: its name, where it stands, where it leads, the lowest and the highest level it takes, its PortalBitmask, and the quest it asks for.\n")
        out.write("[portals]\n" + '\n'.join(sorted(lines)) + '\n')
        out.write("# A spell that takes the character somewhere: its number, its name, and where it leads.\n")
        out.write("[recalls]\n" + '\n'.join(recalls) + '\n')
    print(f"{len(places)} places, {len(lines)} portals, {len(recalls)} recalls")


if __name__ == '__main__':
    main(*sys.argv[1:])
