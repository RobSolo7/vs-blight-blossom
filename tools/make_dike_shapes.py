"""Writes the dike shapes into resources/assets/blightblossom/shapes/block/dike/.

A dike sits at soil level over a channel dug 1 or 2 blocks deep. Its model is earth banks sloping
from the field edge down into the water, with solid earth behind them, drawn below the block
itself, so one block dresses the whole trench.

Dikes join up like fences: each side (n, s, w, e) is either open, where the channel carries on, or
closed by a bank. There's a shape for every pattern the blocktype uses (straight, corner, T, cross,
dead end), named by its open sides in n, s, w, e order: dike-1-ns, dike-2-nwe, ...

Each pattern comes in ALTERNATES looks, which the game picks between by position, so a run of
dikes doesn't repeat: textures are flipped at random, and tufts of grass (once grown) fall in
different places. The ridge along the top is kept smooth and even, and stays earth: a strip of the
game's flat grass texture that narrow only reads as a painted stripe. Grass is the game's tall grass
at its normal size (never shrunk to fit), in clumps leaning over the water and the field. Three
texture slots (#blades, #more, #tall) let it thicken as it grows; the blocktype points them at a
transparent texture until then. Down at the water the earth is damp (#wet) with stones (#stone) set
in the bank. Changing the look never changes block codes: those come from the blocktype's variant
groups only.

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
PROUD = 0.02     # how far the damp earth sits in front of the bank it covers
SHEET = 22.6     # size the game draws a tall grass sheet at (shapes/block/basic/cross)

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


def waterline(depth):
    """Where the water meets a bank: (distance up the slope from its foot, height, distance of the
    bank's face from the block edge)."""
    foot, rise, length, _ = slope(depth)
    y = -16.0 * depth + 14.0
    return (y - foot) * length / rise, y, RUN * (1 - (y - foot) / rise)


def wet_line(depth, side, a, b, rng, name="Wet"):
    """Damp earth along the bank where the water laps it, creeping higher in places."""
    foot, _, _, lean = slope(depth)
    lw, _, _ = waterline(depth)
    els, pos, n = [], a, 0
    while pos < b - 1e-6:
        w = min(rng.choice((1.0, 1.5, 2.0, 3.0)), b - pos)
        h = rng.choice((1.0, 1.5, 2.0, 2.0, 2.5, 3.0))
        f, t, rot = plate(side, pos, pos + w, foot + lw - 1.0, foot + lw + h, foot, lean, PROUD)
        u, v = rng.uniform(0, 16 - w), rng.uniform(0, 16 - h - 1)
        els.append(element(f"{name}{side.upper()}{int(a)}_{n}", f, t,
                           {FRONT[side]: face(u, v, u + w, v + h + 1, "#wet")}, **rot))
        pos += w
        n += 1
    return els


def stones(depth, side, a, b, rng):
    """Flat stones set into the bank, mostly low down where the water has washed the earth away."""
    if b - a < 5.0:
        return []
    foot, _, length, lean = slope(depth)
    lw, _, _ = waterline(depth)
    els, pos = [], a + rng.uniform(0, 4)
    while True:
        w, h = rng.uniform(1.5, 4.0), rng.uniform(1.0, 2.2)
        if pos + w > b:
            return els
        l = lw + (rng.uniform(-0.8, 0.3) if rng.random() < 0.7 else rng.uniform(1.0, (length - lw) * 0.6))
        f, t, rot = plate(side, pos, pos + w, foot + l, foot + l + h, foot, lean, 0)
        out = rng.uniform(0.3, 0.7)
        axis = 0 if side in "we" else 2
        if side in "wn":
            t[axis] += out
        else:
            f[axis] -= out
        els.append(element(f"Stone{side.upper()}{int(a)}_{len(els)}", f, t,
                           box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], "#stone", rng), **rot))
        pos += w + rng.uniform(1.5, 7.0)


def blades(side, out, along, y, width, lean, yaw, tex, rng, name):
    """A sheet of tall grass at the game's own size, rooted `out` from the block edge and leaning
    `lean` degrees towards the water (negative: towards the field). Unshaded, like the game's,
    and one face only: the render pass draws both sides, and two faces in one place flicker."""
    w = width / 2
    u0 = rng.uniform(0, 16 - width * 16 / SHEET)
    fc = {"texture": tex, "uv": [r4(u0), 0, r4(u0 + width * 16 / SHEET), 16]}
    if side in "we":
        x = out if side == "w" else 16 - out
        f, t, o = [x, y, along - w], [x, y + SHEET, along + w], [x, y, along]
        rot = {"rotationY": yaw, "rotationZ": -lean if side == "w" else lean}
        faces = {"west": fc}
    else:
        z = out if side == "n" else 16 - out
        f, t, o = [along - w, y, z], [along + w, y + SHEET, z], [along, y, z]
        rot = {"rotationY": yaw, "rotationX": lean if side == "n" else -lean}
        faces = {"north": fc}
    return element(name, f, t, faces, rotationOrigin=o, shade=False, **{k: float(v) for k, v in rot.items()}, **GRASSY)


def grass(depth, side, a, b, rng, ridge=True):
    """A few clumps of grass along a bank, so the earth still shows: some standing on the ridge,
    some drooping from its edge over the water, and now and then one lower down. Under a
    crossing's planks (ridge=False) only the lower ones."""
    els = []

    def clump(out, along, y, width, lean, tex):
        """Two crossed sheets, like the game's own grass, tipped towards the water."""
        turn = rng.uniform(-15, 15)
        for yaw in (-40, 40):
            els.append(blades(side, out, along, y, width, lean, yaw + turn, tex, rng,
                              f"Grass{side.upper()}{int(a)}_{len(els)}"))

    foot, rise, _, _ = slope(depth)
    water = waterline(depth)[1]
    # One spot every 5 px or so along the bank, not all of them taken.
    pos = a + 2.5
    while pos <= b - 2.0:
        along, roll, width = pos + rng.uniform(-1, 1), rng.random(), rng.uniform(3.0, 5.5)
        if roll < 0.28:
            if ridge:
                clump(LIP - 1.0, along, LIP_TOP - 0.3, width, rng.uniform(0, 15), rng.choice(("#blades", "#more", "#tall")))
        elif roll < 0.5:
            if ridge:
                els.append(blades(side, LIP - 0.4, along, LIP_TOP - 0.6, width, rng.uniform(35, 60), rng.uniform(-20, 20),
                                  rng.choice(("#blades", "#more")), rng, f"Grass{side.upper()}{int(a)}_{len(els)}"))
        elif roll < 0.7:
            y = rng.uniform(water + 0.5, TOP - 5)
            clump(RUN * (1 - (y - foot) / rise), along, y, width * 0.8, rng.uniform(10, 25), rng.choice(("#blades", "#more")))
        pos += 5.0
    return els


def bank(depth, side, a, b, rng, ridge=True):
    """One sloping bank along `side`, covering a..b along that edge, in plates of at most 16 px
    turned about the same foot so they line up, dressed with damp earth, stones and grass. A plate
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
    return (els + wet_line(depth, side, a, b, rng) + stones(depth, side, a, b, rng)
            + grass(depth, side, a, b, rng, ridge))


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
    of dikes reads as one clean edge."""
    wid, top = LIP, LIP_TOP
    f, t = {"w": ([0, 14, a], [wid, top, b]), "e": ([16 - wid, 14, a], [16, top, b]),
            "n": ([a, 14, 0], [b, top, wid]), "s": ([a, 14, 16 - wid], [b, top, 16])}[side]
    return [element(f"Lip{side.upper()}{int(a)}", f, t,
                    box_faces(t[0] - f[0], t[1] - f[1], t[2] - f[2], rng=rng))]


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
        lw = waterline(depth)[0]
        if l <= lw < l + h:
            els += wet_line(depth, side, a, b, rng, name="CornerWet")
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
    if rng.random() < 0.5:                          # a clump of grass on top
        turn = rng.uniform(-15, 15)
        for k, yaw in enumerate((-40, 40)):
            els.append(blades("w" if xlow else "e", s / 2, s / 2 if zlow else 16 - s / 2, top - 0.3, 4.0, 5.0,
                              yaw + turn, "#more", rng, f"PostGrass{int(x0)}{int(z0)}_{k}"))
    return els


def dike_elements(depth, conn, rng, ridge=True):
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
            # Where two closed sides meet, one ridge runs through and the other stops at it:
            # overlapping tops would flicker.
            la = LIP if side in "ns" and a == 0 and "w" not in conn else a
            lb = 16 - LIP if side in "ns" and b == 16 and "e" not in conn else b
            els += lip(side, la, lb, rng)
            els += bank(depth, side, a, b, rng, ridge)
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
                write(f"dikecrossing-{depth}-{conn}-{alt}", dike_elements(depth, conn, rng, ridge=False) + deck(conn, rng))
    print("wrote", len(list(OUT.glob("*.json"))), "shapes to", OUT)


if __name__ == "__main__":
    main()
