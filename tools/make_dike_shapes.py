"""Writes the dike shapes into resources/assets/blightblossom/shapes/block/dike/.

A dike sits at soil level over a channel dug 1 or 2 blocks deep. Its model is earth banks sloping
from the field edge down into the water, with solid earth behind them, drawn below the block
itself, so one block dresses the whole trench.

Dikes join up like fences: each side (n, s, w, e) is either open, where the channel carries on, or
closed by a bank. There's a shape for every pattern the blocktype uses (straight, corner, T, cross,
dead end), named by its open sides in n, s, w, e order: dike-1-ns, dike-2-nwe, ...

Each pattern comes in ALTERNATES looks, which the game picks between by position, so a run of
dikes doesn't repeat: textures are flipped at random, and tufts of grass (once grown) fall in
different places. The ridge along the top is kept smooth and even. Every shape also carries a grass layer (texture #grass, tufts
#tuft), tinted like grass; the blocktype points those at a transparent texture until grass grows.

A crossing is a straight dike with planks laid on top: dikecrossing-1-ns, dikecrossing-1-we.

    python tools/make_dike_shapes.py
"""
import json
import math
import random
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "resources/assets/blightblossom/shapes/block/dike"

TOP = 15.0       # farmland surface (15/16 of a block)
RUN = 5.0        # how far each bank reaches in from the block edge; the open water is 16 - 2*RUN wide
THICK = 1.0      # bank plate thickness
SINK = 2.0       # banks end this far under the water surface (source water is 14/16 high)
SEG = 16.0       # longest piece: block textures tile every 16 px, and UVs must stay inside one tile
LIP = 2.5        # width of the low ridge along the top of a bank
LIP_TOP = 16.0   # top of the ridge, a pixel above the field; crossing planks rest on it
PLANK_Y = 16.05  # underside of crossing planks
ALTERNATES = 4
GRASS = 0.04     # how far the grass layer sits in front of the earth it covers

SIDES = "nswe"   # the order sides are named in
# Each side's two neighbours, and where along that side's edge they are (low end, high end).
# W and E edges run along z (north is z=0); N and S edges run along x (west is x=0).
ENDS = {"w": ("n", "s"), "e": ("n", "s"), "n": ("w", "e"), "s": ("w", "e")}
CONNS = ["ns", "we", "n", "s", "w", "e", "nw", "ne", "sw", "se", "nsw", "nse", "nwe", "swe", "nswe"]
GRASSY = {"climateColorMap": "climatePlantTint", "seasonColorMap": "seasonalGrass", "renderPass": 1}


def r4(v):
    return round(v, 4)


def face(u0, v0, u1, v1, tex="#bank", rng=None):
    """A face; with rng, the texture is flipped at random so neighbouring faces don't repeat."""
    if rng is not None:
        if rng.random() < 0.5:
            u0, u1 = u1, u0
        if rng.random() < 0.5:
            v0, v1 = v1, v0
    return {"texture": tex, "uv": [r4(u0), r4(v0), r4(u1), r4(v1)]}


def box_faces(dx, dy, dz, tex="#bank", rng=None):
    """UVs for every face of a dx * dy * dz box, each kept inside one 16 px tile."""
    c = lambda v: min(v, 16.0)
    return {
        "north": face(0, 0, c(dx), c(dy), tex, rng), "south": face(0, 0, c(dx), c(dy), tex, rng),
        "west": face(0, 0, c(dz), c(dy), tex, rng), "east": face(0, 0, c(dz), c(dy), tex, rng),
        "up": face(0, 0, c(dx), c(dz), tex, rng), "down": face(0, 0, c(dx), c(dz), tex, rng),
    }


def element(name, f, t, faces, **extra):
    el = {"name": name, "from": [r4(v) for v in f], "to": [r4(v) for v in t], "faces": faces}
    for k, v in extra.items():
        el[k] = [r4(x) for x in v] if isinstance(v, list) else (r4(v) if isinstance(v, float) else v)
    return el


def slope(depth):
    foot = -16.0 * depth + 14.0 - SINK
    rise = TOP - foot
    return foot, rise, math.hypot(RUN, rise), math.degrees(math.atan2(RUN, rise))


def plate(side, a, b, y, y1, foot, lean, inset):
    """An upright plate on the bank's foot, as from/to/rotation, before leaning back. inset > 0
    puts a zero-thickness sheet that far in front of the bank's face (for the grass layer)."""
    if side == "w":
        x0, x1 = (RUN + inset, RUN + inset) if inset else (RUN - THICK, RUN)
        return [x0, y, a], [x1, y1, b], {"rotationOrigin": [RUN, foot, 8.0], "rotationZ": lean}
    if side == "e":
        x0, x1 = (16 - RUN - inset, 16 - RUN - inset) if inset else (16 - RUN, 16 - RUN + THICK)
        return [x0, y, a], [x1, y1, b], {"rotationOrigin": [16 - RUN, foot, 8.0], "rotationZ": -lean}
    if side == "n":
        z0, z1 = (RUN + inset, RUN + inset) if inset else (RUN - THICK, RUN)
        return [a, y, z0], [b, y1, z1], {"rotationOrigin": [8.0, foot, RUN], "rotationX": -lean}
    z0, z1 = (16 - RUN - inset, 16 - RUN - inset) if inset else (16 - RUN, 16 - RUN + THICK)
    return [a, y, z0], [b, y1, z1], {"rotationOrigin": [8.0, foot, 16 - RUN], "rotationX": lean}


# The face of a bank plate that looks at the water.
FRONT = {"w": "east", "e": "west", "n": "south", "s": "north"}


def fringe_face(side, width, v0, v1, rng):
    """Grass hanging from the top of a bank, the way vanilla draws grass on the side of a grass
    block: the left half of a coverage sheet, top edge up (only flipped sideways). v0..v1 is how
    far down from the top of the bank this piece starts and ends, in 1/16 of the sheet's height;
    the sheet's grass reaches about 6 of 16 down, more as coverage grows."""
    u0, u1 = 0.0, min(width, 16) / 2
    if rng.random() < 0.5:
        u0, u1 = u1, u0
    return {FRONT[side]: {"texture": "#grass", "uv": [r4(u0), r4(v0), r4(u1), r4(v1)]}}


def fringe(depth, side, a, b, rng, length=None, l0=None, l1=None, name="Fringe"):
    """A grass sheet over the top of a bank (the part of the slope within 16 px of its top edge),
    or over the stretch l0..l1 of it, measured along the slope from the water's edge."""
    foot, _, full, lean = slope(depth)
    length = full if length is None else length
    l0 = max(0.0, length - 16) if l0 is None else l0
    l1 = length if l1 is None else l1
    top0, top1 = length - l1, length - l0          # distance from the top edge
    if top0 >= 16 - 1e-6:
        return []
    l0 = max(l0, length - 16)
    f, t, rot = plate(side, a, b, foot + l0, foot + l1, foot, lean, GRASS)
    return [element(f"{name}{side.upper()}{int(a)}_{int(l0)}", f, t,
                    fringe_face(side, b - a, top0, min(16.0, length - l0), rng), **rot, **GRASSY)]


def waterline_tuft(depth, side, a, b, rng):
    """Now and then a tuft of tall grass where the bank meets the water (shown when fully grassed)."""
    if rng.random() >= 0.35:
        return []
    foot, rise, _, _ = slope(depth)
    y = -16.0 * depth + 14.0
    x = RUN * (1 - (y - foot) / rise) + 0.6       # out from the bank face at the water line
    along = rng.uniform(a + 1.5, b - 1.5) if b - a > 3 else (a + b) / 2
    cx, cz = {"w": (x, along), "e": (16 - x, along), "n": (along, x), "s": (along, 16 - x)}[side]
    h = rng.uniform(3.0, 5.0)
    return [element(f"WaterTuft{side.upper()}{int(a)}_{k}", [cx - 2, y, cz], [cx + 2, y + h, cz],
                    {"north": face(0, 0, 16, 16, "#tuft"), "south": face(0, 0, 16, 16, "#tuft")},
                    rotationOrigin=[cx, y, cz], rotationY=rot, **GRASSY)
            for k, rot in enumerate((45.0, -45.0))]


def bank(depth, side, a, b, rng):
    """One sloping bank along `side`, covering a..b along that edge, in plates of at most 16 px
    turned about the same foot so they line up, with grass hanging from its top edge. A plate
    stands upright at the water's edge and leans back until its top meets the field edge."""
    foot, rise, length, lean = slope(depth)
    els, y, n = [], foot, 0
    while y < foot + length - 1e-6:
        s = min(SEG, foot + length - y)
        f, t, rot = plate(side, a, b, y, y + s, foot, lean, 0)
        els.append(element(f"Bank{side.upper()}{int(a)}_{n}", f, t,
                           box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], rng=rng), **rot))
        y += s
        n += 1
    return els + fringe(depth, side, a, b, rng) + waterline_tuft(depth, side, a, b, rng)


def fill(depth, side, a, b):
    """Solid earth behind a bank, so the block reads as a full block with the channel dug out
    rather than a thin board. Horizontal slices step back with the slope, each stopping just
    behind the bank's face at its own top, so only the bank's smooth face shows; 2 px slices in
    the block itself, 4 px below it, where neighbouring soil hides most of them."""
    foot, rise, _, _ = slope(depth)
    els, y = [], foot
    while y < TOP - 1e-6:
        y1 = min(TOP, y + (2.0 if y >= 0 else 4.0))
        reach = RUN * (1 - (y1 - foot) / rise) - 0.05
        if reach > 0.05:
            if side == "w":
                f, t = [0, y, a], [reach, y1, b]
            elif side == "e":
                f, t = [16 - reach, y, a], [16, y1, b]
            elif side == "n":
                f, t = [a, y, 0], [b, y1, reach]
            else:
                f, t = [a, y, 16 - reach], [b, y1, 16]
            faces = box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2])
            # The bank hides each slice's top and water-side face, and nothing sees underneath.
            for hidden in ("up", "down", FRONT[side]):
                del faces[hidden]
            els.append(element(f"Fill{side.upper()}{int(a)}_{len(els)}", f, t, faces))
        y = y1
    return els


def lip(side, a, b, rng):
    """The low earth ridge along the top of a bank: the dike itself. One smooth piece, so a run
    of dikes reads as one clean edge, with grass on top and hanging over its face."""
    els, pos, n = [], a, 0
    while pos < b - 1e-6:
        ln = b - pos
        top = LIP_TOP
        wid = LIP
        lo, hi = pos, pos + ln
        if side == "w":
            f, t = [0, 14, lo], [wid, top, hi]
        elif side == "e":
            f, t = [16 - wid, 14, lo], [16, top, hi]
        elif side == "n":
            f, t = [lo, 14, 0], [hi, top, wid]
        else:
            f, t = [lo, 14, 16 - wid], [hi, top, 16]
        dx, dy, dz = t[0] - f[0], t[1] - f[1], t[2] - f[2]
        els.append(element(f"Lip{side.upper()}{int(a)}_{n}", f, t, box_faces(dx, dy, dz, rng=rng)))
        # Grass: a sheet on top (top half of the coverage sheet) and one on the water side,
        # using the bottom half's grass that hangs from the top edge.
        g = [f[0], top + GRASS, f[2]], [t[0], top + GRASS, t[2]]
        els.append(element(f"LipGrass{side.upper()}{int(a)}_{n}", *g,
                           {"up": face(8, 0, 8 + dx / 2, dz, "#grass", rng)}, **GRASSY))
        if side in "we":
            x = t[0] + GRASS if side == "w" else f[0] - GRASS
            s = ([x, 14, f[2]], [x, top, t[2]])
            fc = face(0, 0, min(dz, 16) / 2, 1.0, "#grass")
        else:
            z = t[2] + GRASS if side == "n" else f[2] - GRASS
            s = ([f[0], 14, z], [t[0], top, z])
            fc = face(0, 0, min(dx, 16) / 2, 1.0, "#grass")
        els.append(element(f"LipSide{side.upper()}{int(a)}_{n}", *s, {FRONT[side]: fc}, **GRASSY))
        # Now and then a tuft of tall grass, only shown once the bank is fully grassed.
        if rng.random() < 0.3:
            cx, cz = (f[0] + t[0]) / 2 + rng.uniform(-0.5, 0.5), (f[2] + t[2]) / 2 + rng.uniform(-0.5, 0.5)
            h = rng.uniform(3.0, 5.5)
            for k, rot in enumerate((45.0, -45.0)):
                els.append(element(f"Tuft{side.upper()}{int(a)}_{n}_{k}", [cx - 2, top, cz], [cx + 2, top + h, cz],
                                   {"north": face(0, 0, 16, 16, "#tuft"), "south": face(0, 0, 16, 16, "#tuft")},
                                   rotationOrigin=[cx, top, cz], rotationY=rot, **GRASSY))
        pos += ln
        n += 1
    return els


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
    merged = []
    for a, b in segs:
        if merged and merged[-1][1] == a:
            merged[-1] = (merged[-1][0], b)
        else:
            merged.append((a, b))
    return merged


def corner_bank(depth, side, at_low, rng):
    """The bank of `side` in an inner corner, where two open arms meet: the land there is a post
    that slopes down into both arms. Each bank stops where it meets the other one (a mitre), so
    the plate is cut into short strips, each as wide as the post is at that height."""
    foot, rise, length, lean = slope(depth)
    els, l, n = [], 0.0, 0
    while l < length - 1e-6:
        h = min(2.0, length - l)
        reach = max(0.1, RUN * (1 - (l + h / 2) / length))
        a, b = (0.0, reach) if at_low else (16 - reach, 16.0)
        f, t, rot = plate(side, a, b, foot + l, foot + l + h, foot, lean, 0)
        els.append(element(f"Corner{side.upper()}{int(a)}_{n}", f, t,
                           box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], rng=rng), **rot))
        els += fringe(depth, side, a, b, rng, l0=l, l1=l + h, name="CornerFringe")
        l += h
        n += 1
    return els


def corner_post(depth, xlow, zlow, rng):
    """Earth inside an inner corner: square slices shrinking with height, so the post steps back
    into both arms at once, with a lump of the ridge on top."""
    foot, rise, _, _ = slope(depth)
    els, y = [], foot
    while y < TOP - 1e-6:
        y1 = min(TOP, y + (2.0 if y >= 0 else 4.0))
        r = RUN * (1 - (y1 - foot) / rise) - 0.05
        if r > 0.05:
            x0, x1 = (0, r) if xlow else (16 - r, 16)
            z0, z1 = (0, r) if zlow else (16 - r, 16)
            faces = box_faces(x1 - x0, y1 - y, z1 - z0)
            for hidden in ("up", "down"):
                del faces[hidden]
            els.append(element(f"Post{int(x0)}{int(z0)}_{len(els)}", [x0, y, z0], [x1, y1, z1], faces))
        y = y1
    s = LIP
    top = LIP_TOP
    x0, x1 = (0, s) if xlow else (16 - s, 16)
    z0, z1 = (0, s) if zlow else (16 - s, 16)
    els.append(element(f"PostLip{int(x0)}{int(z0)}", [x0, 14, z0], [x1, top, z1], box_faces(x1 - x0, top - 14, z1 - z0, rng=rng)))
    els.append(element(f"PostGrass{int(x0)}{int(z0)}", [x0, top + GRASS, z0], [x1, top + GRASS, z1],
                       {"up": face(8, 0, 8 + s / 2, s, "#grass", rng)}, **GRASSY))
    return els


def dike_elements(depth, conn, rng):
    els = []
    for side in SIDES:
        open_side = side in conn
        for a, b in segments(side, conn):
            if open_side:
                # A side that's open only has banks in its inner corners, where two arms meet.
                els += corner_bank(depth, side, a == 0.0, rng)
                if side in "we":
                    els += corner_post(depth, side == "w", a == 0.0, rng)
                continue
            els += lip(side, a, b, rng)
            els += bank(depth, side, a, b, rng)
            els += fill(depth, side, a, b)
    return els


def deck(conn, rng):
    """Three planks laid on top of the banks across a straight channel, each a little askew."""
    els = []
    for i, (a, b) in enumerate([(1, 5), (6, 10), (11, 15)]):
        y = PLANK_Y + rng.uniform(0, 0.1)
        shift, short = rng.uniform(-0.4, 0.4), rng.uniform(0, 0.6)
        lo, hi = 0 + short / 2 + shift, 16 - short / 2 + shift
        if conn == "ns":
            f, t = [lo, y, a], [hi, y + 1.2, b]
        else:
            f, t = [a, y, lo], [b, y + 1.2, hi]
        mid = [(f[0] + t[0]) / 2, y, (f[2] + t[2]) / 2]
        els.append(element(f"Plank{i}", f, t, box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], "#wood", rng),
                           rotationOrigin=mid, rotationY=r4(rng.uniform(-2.5, 2.5))))
    return els


def shape(elements):
    return {"editor": {"allAngles": True}, "textureWidth": 16, "textureHeight": 16,
            "textures": {}, "elements": elements}


def write(name, elements):
    path = OUT / f"{name}.json"
    path.write_text(json.dumps(shape(elements), separators=(",", ":")) + "\n", encoding="utf-8")


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.json"):
        old.unlink()
    for depth in (1, 2):
        for alt in range(1, ALTERNATES + 1):
            for conn in CONNS:
                rng = random.Random(f"dike-{depth}-{conn}-{alt}")
                write(f"dike-{depth}-{conn}-{alt}", dike_elements(depth, conn, rng))
            for conn in ("ns", "we"):
                rng = random.Random(f"dikecrossing-{depth}-{conn}-{alt}")
                write(f"dikecrossing-{depth}-{conn}-{alt}", dike_elements(depth, conn, rng) + deck(conn, rng))
    print("wrote", len(list(OUT.glob("*.json"))), "shapes to", OUT)


if __name__ == "__main__":
    main()
