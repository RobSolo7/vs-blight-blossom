"""Writes the dike shapes into resources/assets/blightblossom/shapes/block/dike/.

A dike sits at soil level over a channel dug 1 or 2 blocks deep. Its model is earth banks sloping
from the field edge down into the water, drawn below the block itself, so one block dresses the
whole trench.

Dikes join up like fences: each side (n, s, w, e) is either open, where the channel carries on, or
closed by a bank. There's a shape for every pattern the blocktype uses (straight, corner, T, cross,
dead end), named by its open sides in n, s, w, e order: dike-1-ns, dike-2-nwe, ...

A crossing is a straight dike with planks laid across it: dikecrossing-1-ns, dikecrossing-1-we.

    python tools/make_dike_shapes.py
"""
import json
import math
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "resources/assets/blightblossom/shapes/block/dike"

TOP = 15.0       # farmland surface (15/16 of a block)
RUN = 5.0        # how far each bank reaches in from the block edge; the open water is 16 - 2*RUN wide
THICK = 1.0      # bank plate thickness
SINK = 2.0       # banks end this far under the water surface (source water is 14/16 high)
SEG = 16.0       # longest piece: block textures tile every 16 px, and UVs must stay inside one tile
LIP = 2.5        # width of the low ridge along the top of a bank

SIDES = "nswe"   # the order sides are named in
# Each side's two neighbours, and where along that side's edge they are (low end, high end).
# W and E edges run along z (north is z=0); N and S edges run along x (west is x=0).
ENDS = {"w": ("n", "s"), "e": ("n", "s"), "n": ("w", "e"), "s": ("w", "e")}
CONNS = ["ns", "we", "n", "s", "w", "e", "nw", "ne", "sw", "se", "nsw", "nse", "nwe", "swe", "nswe"]


def face(u0, v0, u1, v1, tex="#bank"):
    return {"texture": tex, "uv": [round(u0, 4), round(v0, 4), round(u1, 4), round(v1, 4)]}


def box_faces(dx, dy, dz, tex="#bank"):
    """UVs for every face of a dx * dy * dz box, each kept inside one 16 px tile."""
    c = lambda v: min(v, 16.0)
    return {
        "north": face(0, 0, c(dx), c(dy), tex), "south": face(0, 0, c(dx), c(dy), tex),
        "west": face(0, 0, c(dz), c(dy), tex), "east": face(0, 0, c(dz), c(dy), tex),
        "up": face(0, 0, c(dx), c(dz), tex), "down": face(0, 0, c(dx), c(dz), tex),
    }


def bank(depth, side, a, b):
    """One sloping bank along `side`, covering a..b along that edge, in plates of at most 16 px
    turned about the same foot so they line up. A plate stands upright at the water's edge and
    leans back until its top meets the field edge."""
    foot = -16.0 * depth + 14.0 - SINK
    rise = TOP - foot
    length = math.hypot(RUN, rise)
    lean = math.degrees(math.atan2(RUN, rise))
    parts, y, n = [], foot, 0
    while y < foot + length - 1e-6:
        s = min(SEG, foot + length - y)
        if side == "w":
            el = {"from": [RUN - THICK, y, a], "to": [RUN, y + s, b], "rotationOrigin": [RUN, foot, 8], "rotationZ": lean}
        elif side == "e":
            el = {"from": [16 - RUN, y, a], "to": [16 - RUN + THICK, y + s, b], "rotationOrigin": [16 - RUN, foot, 8], "rotationZ": -lean}
        elif side == "n":
            el = {"from": [a, y, RUN - THICK], "to": [b, y + s, RUN], "rotationOrigin": [8, foot, RUN], "rotationX": -lean}
        else:
            el = {"from": [a, y, 16 - RUN], "to": [b, y + s, 16 - RUN + THICK], "rotationOrigin": [8, foot, 16 - RUN], "rotationX": lean}
        f, t = el["from"], el["to"]
        el["faces"] = box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2])
        el["name"] = f"Bank{side.upper()}{int(a)}_{n}"
        for k in ("from", "to", "rotationOrigin"):
            el[k] = [round(v, 4) for v in el[k]]
        for k in ("rotationX", "rotationZ"):
            if k in el:
                el[k] = round(el[k], 3)
        parts.append(el)
        y += s
        n += 1
    return parts


def fill(depth, side, a, b):
    """Solid earth behind a bank, so the block reads as a full block with the channel dug out
    rather than a thin board. Horizontal slices step back with the slope, each tucked just under
    the bank plate so the plate stays the visible surface; 2 px slices in the block itself, 4 px
    below it, where neighbouring soil hides most of them."""
    foot = -16.0 * depth + 14.0 - SINK
    rise = TOP - foot
    els, y = [], foot
    while y < TOP - 1e-6:
        step = 2.0 if y >= 0 else 4.0
        y1 = min(TOP, y + step)
        reach = RUN * (1 - (y1 - foot) / rise) + 0.5   # just under the plate at the slice's top
        if side == "w":
            f, t = [0, y, a], [reach, y1, b]
        elif side == "e":
            f, t = [16 - reach, y, a], [16, y1, b]
        elif side == "n":
            f, t = [a, y, 0], [b, y1, reach]
        else:
            f, t = [a, y, 16 - reach], [b, y1, 16]
        f, t = [round(v, 4) for v in f], [round(v, 4) for v in t]
        els.append({"name": f"Fill{side.upper()}{int(a)}_{len(els)}", "from": f, "to": t,
                    "faces": box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2])})
        y = y1
    return els


def lip(side, a, b):
    """A low earth ridge along the top of a bank, a pixel above the field: the dike itself."""
    if side == "w":
        f, t = [0, 14, a], [LIP, 16, b]
    elif side == "e":
        f, t = [16 - LIP, 14, a], [16, 16, b]
    elif side == "n":
        f, t = [a, 14, 0], [b, 16, LIP]
    else:
        f, t = [a, 14, 16 - LIP], [b, 16, 16]
    return {"name": f"Lip{side.upper()}{int(a)}", "from": f, "to": t,
            "faces": box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2])}


def segments(side, conn):
    """Which stretches of `side`'s edge get a bank. The middle is banked when the side is closed;
    each end when the side is closed or the neighbouring side is open (the bank of that arm)."""
    lo_side, hi_side = ENDS[side]
    closed = side not in conn
    segs = []
    if closed or lo_side in conn:
        segs.append((0.0, RUN))
    if closed:
        segs.append((RUN, 16 - RUN))
    if closed or hi_side in conn:
        segs.append((16 - RUN, 16.0))
    # Join touching stretches so a closed side is one plate, not three.
    merged = []
    for a, b in segs:
        if merged and merged[-1][1] == a:
            merged[-1] = (merged[-1][0], b)
        else:
            merged.append((a, b))
    return merged


def dike_elements(depth, conn):
    els = []
    for side in SIDES:
        for a, b in segments(side, conn):
            els.append(lip(side, a, b))
            els += bank(depth, side, a, b)
            els += fill(depth, side, a, b)
    return els


def deck(conn):
    """Three planks laid across a straight channel, flush with the top of the banks."""
    els = []
    for i, (a, b) in enumerate([(1, 5), (6, 10), (11, 15)]):
        if conn == "ns":
            f, t = [0, 14.5, a], [16, 16, b]
        else:
            f, t = [a, 14.5, 0], [b, 16, 16]
        els.append({"name": f"Plank{i}", "from": f, "to": t,
                    "faces": box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], "#wood")})
    return els


def shape(elements):
    return {"editor": {"allAngles": True}, "textureWidth": 16, "textureHeight": 16,
            "textures": {}, "elements": elements}


def write(name, elements):
    path = OUT / f"{name}.json"
    path.write_text(json.dumps(shape(elements), indent=1) + "\n", encoding="utf-8")


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.json"):
        old.unlink()
    for depth in (1, 2):
        for conn in CONNS:
            write(f"dike-{depth}-{conn}", dike_elements(depth, conn))
        for conn in ("ns", "we"):
            write(f"dikecrossing-{depth}-{conn}", dike_elements(depth, conn) + deck(conn))
    print("wrote", len(list(OUT.glob("*.json"))), "shapes to", OUT)


if __name__ == "__main__":
    main()
