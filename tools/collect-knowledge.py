#!/usr/bin/env python3
"""Collects what the boss modules know about shapes, head markers, puddles and enrages, for fights without a module.

usage: tools/collect-knowledge.py <repository> [<repository> ...]

Reads the comments and components of the modules in the given checkouts and writes
  BossMod/Data/AttackShapes.tsv   action id, kind (cone: full angle in degrees; donut: inner radius), value
  BossMod/Data/HeadMarkers.tsv    icon id, kind (spread, stack, tankbuster), radius, seconds until it goes off
  BossMod/Data/Puddles.tsv        object id, radius
  BossMod/Data/Enrages.tsv        action id of casts that kill everybody unless the enemy dies first
Whatever the modules disagree about is left out.
"""
import collections
import pathlib
import re
import statistics
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
ENTRY = re.compile(r"^\s*(\w+)\s*=\s*(\d+|0x[0-9A-Fa-f]+)\s*,?\s*(?://\s*(.*))?$")
ENUM = re.compile(r"enum\s+(\w+)\s*(?::\s*\w+)?")
CONE = re.compile(r"(?<![\d?.])(\d+(?:\.\d+)?)[- ]?deg\w*\s+cone")
DONUT = re.compile(r"range (\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)(?:\+R)? donut(?! (?:seg|sec))")
ICON = re.compile(r"\b(SpreadFromIcon|StackWithIcon)\(\s*module\s*,\s*(?:\(uint\)\s*)?(?:\w+\.)*IconID\.(\w+)\s*,\s*([^;{]*)")
BUSTER = re.compile(r"tank_?buster", re.IGNORECASE)
PUDDLE = re.compile(r"\bVoidzone(?:AtCastTarget)?\(\s*module\s*,\s*(\d+(?:\.\d+)?)f?\s*,([^;{]*)")
OBJECT = re.compile(r"\bOID\.(\w+)|\b(0x1E[0-9A-Fa-f]{4})\b")
ENRAGE = re.compile(r"enrage", re.IGNORECASE)
NOT_ENRAGE = re.compile(r"soft|visual|start|no cast|enrage(?:d| buff)|'enrage'|pre-?enrage|transition|on failure|interruptible|->player|range [12]?\d\b|cone|rect", re.IGNORECASE)
FIRST_OBJECT = 0x1E0000  # below that are enemies, and their numbers only mean something in their own fight
NUMBER = re.compile(r"(?<![\w.])(\d+(?:\.\d+)?)[fd]?(?![\w.])")


def enums(text):
    """yields (enum name, entry name, value, comment)"""
    current = None
    for line in text.splitlines():
        if m := ENUM.search(line):
            current = m[1]
        elif line.startswith("}"):
            current = None
        elif current and (m := ENTRY.match(line)):
            yield current, m[1], int(m[2], 0), m[3] or ""


def main(repositories):
    shapes = collections.defaultdict(set)
    markers = collections.defaultdict(list)
    busters = collections.defaultdict(list)
    puddles = collections.defaultdict(list)
    enrages = set()
    for repository in repositories:
        by_folder = collections.defaultdict(dict)
        files = [(p, p.read_text(encoding="utf-8-sig", errors="replace")) for p in sorted(pathlib.Path(repository).rglob("*.cs")) if "/obj/" not in str(p)]
        for path, text in files:
            for enum, name, value, comment in enums(text):
                if enum == "OID":
                    by_folder[path.parent]["OID", name] = value
                    by_folder[path]["OID", name] = value
                if enum == "AID" and ENRAGE.search(name + comment) and "s cast" in comment and not NOT_ENRAGE.search(name + comment):
                    enrages.add(value)
                if enum == "IconID":
                    by_folder[path.parent][name] = value
                    by_folder[path][name] = value
                    # an area around the tank needs a module; only count the plain ones
                    busters[value].append(bool(BUSTER.search(name)) and "share" not in name.lower() and "stack" not in name.lower())
                if enum != "AID" or "->" not in comment:
                    continue
                if m := CONE.search(comment):
                    angle = float(m[1])
                    if 0 < angle < 360:
                        shapes[value, "cone"].add(round(angle, 1))
                elif (m := DONUT.search(comment)) and float(m[1]) < float(m[2]):
                    shapes[value, "donut"].add(round(float(m[1]), 1))
        for path, text in files:
            for kind, name, rest in ICON.findall(text):
                icon = by_folder[path].get(name) or by_folder[path.parent].get(name)
                numbers = [float(n) for n in NUMBER.findall(rest)]
                if icon and len(numbers) >= 2 and 1 < numbers[0] <= 30 and 0 < numbers[1] < 20:
                    markers[icon].append(("spread" if kind == "SpreadFromIcon" else "stack", numbers[0], numbers[1]))
            for radius, rest in PUDDLE.findall(text):
                for name, number in OBJECT.findall(rest):
                    oid = int(number, 16) if number else by_folder[path].get(("OID", name)) or by_folder[path.parent].get(("OID", name), 0)
                    if oid >= FIRST_OBJECT:
                        puddles[oid].append(float(radius))

    with open(ROOT / "BossMod/Data/AttackShapes.tsv", "w", newline="\n") as out:
        out.write("# collected by tools/collect-knowledge.py\n")
        for (action, kind), values in sorted(shapes.items()):
            if len(values) == 1:
                out.write(f"{action}\t{kind}\t{values.pop():g}\n")

    with open(ROOT / "BossMod/Data/HeadMarkers.tsv", "w", newline="\n") as out:
        out.write("# collected by tools/collect-knowledge.py\n")
        for icon, named in busters.items():
            if icon not in markers and sum(named) >= 5 and sum(named) >= 0.35 * len(named):
                markers[icon] = [("tankbuster", 0, 5)] * sum(named)
        for icon, uses in sorted(markers.items()):
            kinds = {kind for kind, _, _ in uses}
            # one fight says little about others; the same marker has to mean the same in at least three
            if len(kinds) != 1 or len(uses) < 3:
                continue
            radii = [radius for _, radius, _ in uses]
            # better a bit too far apart than too close; stacks work the other way around
            quantiles = statistics.quantiles(radii, n=4)
            radius = quantiles[2] if kinds == {"spread"} else quantiles[0]
            delay = statistics.median(delay for _, _, delay in uses)
            out.write(f"{icon}\t{kinds.pop()}\t{radius:g}\t{delay:g}\n")

    with open(ROOT / "BossMod/Data/Puddles.tsv", "w", newline="\n") as out:
        out.write("# collected by tools/collect-knowledge.py\n")
        for oid, radii in sorted(puddles.items()):
            # some objects are used in many sizes
            if max(radii) <= 1.35 * min(radii):
                out.write(f"0x{oid:X}\t{max(radii):g}\n")

    with open(ROOT / "BossMod/Data/Enrages.tsv", "w", newline="\n") as out:
        out.write("# collected by tools/collect-knowledge.py\n")
        for action in sorted(enrages):
            out.write(f"{action}\n")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(sys.argv[1:])
