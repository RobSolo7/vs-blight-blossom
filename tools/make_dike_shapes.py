"""Writes the dike bank shapes (resources/assets/blightblossom/shapes/block/dike-1/2.json).

A dike sits at soil level over a channel dug 1 or 2 blocks deep. Its model is two earth banks
sloping from the field edge down into the water, drawn below the block itself, so one block dresses
the whole trench. The channel runs north-south in the shape; the blocktype turns it for east-west.

    python tools/make_dike_shapes.py
"""
import json
import math
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "resources/assets/blightblossom/shapes/block"

TOP = 15.0       # farmland surface (15/16 of a block)
RUN = 5.0        # how far each bank reaches in from the block edge; the open water is 16 - 2*RUN wide
THICK = 1.0      # bank plate thickness
SINK = 2.0       # banks end this far under the water surface (source water is 14/16 high)
SEG = 16.0       # longest piece: block textures tile every 16 px, and UVs must stay inside one tile


def face(u0, v0, u1, v1):
    return {"texture": "#bank", "uv": [u0, v0, u1, v1]}


def bank(depth, side):
    """One sloping bank as plates of at most 16 px, all turned about the same foot so they line up.

    side -1 is the west bank, +1 the east. The plate stands upright on its foot at the water's
    edge and leans back until its top meets the field edge.
    """
    foot_y = -16.0 * depth + 14.0 - SINK
    rise = TOP - foot_y
    length = math.hypot(RUN, rise)
    lean = math.degrees(math.atan2(RUN, rise))
    if side < 0:
        x0, x1, ox, rot = RUN - THICK, RUN, RUN, lean
    else:
        x0, x1, ox, rot = 16 - RUN, 16 - RUN + THICK, 16 - RUN, -lean

    parts, y, n = [], foot_y, 0
    while y < foot_y + length - 1e-6:
        s = min(SEG, foot_y + length - y)
        parts.append({
            "name": f"{'West' if side < 0 else 'East'}Bank{n}",
            "from": [round(x0, 4), round(y, 4), 0.0],
            "to": [round(x1, 4), round(y + s, 4), 16.0],
            "rotationOrigin": [round(ox, 4), round(foot_y, 4), 8.0],
            "rotationZ": round(rot, 3),
            "faces": {
                "east": face(0, 16 - s, 16, 16),
                "west": face(0, 16 - s, 16, 16),
                "up": face(0, 0, 16, THICK),
            },
        })
        y += s
        n += 1
    return parts


def lip(side):
    """A low earth ridge along the top of each bank, a pixel above the field: the dike itself."""
    x0, x1 = (0.0, 2.5) if side < 0 else (13.5, 16.0)
    return {
        "name": "WestLip" if side < 0 else "EastLip",
        "from": [x0, 14.0, 0.0],
        "to": [x1, 16.0, 16.0],
        "faces": {
            "up": face(x0, 0, x1, 16),
            "east" if side < 0 else "west": face(0, 0, 16, 2),
            "north": face(x0, 0, x1, 2),
            "south": face(x0, 0, x1, 2),
        },
    }


def shape(depth):
    return {
        "editor": {"allAngles": True},
        "textureWidth": 16,
        "textureHeight": 16,
        "textures": {},
        "elements": [lip(-1), lip(1)] + bank(depth, -1) + bank(depth, 1),
    }


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for depth in (1, 2):
        path = OUT / f"dike-{depth}.json"
        path.write_text(json.dumps(shape(depth), indent=2) + "\n", encoding="utf-8")
        print("wrote", path)


if __name__ == "__main__":
    main()
