"""The d20's faces: which number is on which face, and which way each numeral points.

    python3 d20_layout.py            # checks the layout and prints the table that the page and the plugin carry
    python3 d20_layout.py --json     # the same as JSON (bake_dice.py imports this file instead)

One table, three users, so the phone, the Shared Screen and the baked art can never disagree:
  art/dice/bake_dice.py                              bakes one picture per face from it
  src/Plugin/Web/page-parts/script/dice.js           D20_FACES
  src/Plugin/Coop/Decisions/DiceTrack.cs             Faces

The die is a regular icosahedron with its corners on a ball of radius 1: the twelve corners are (0, ±1, ±φ) and its
two rotations of the coordinates, scaled to length 1, in the order made by corners() below. The numbers are laid
out the way common twenty-sided dice are: opposite faces add up to 21, and 20 is surrounded by 2, 8 and 14.
A face is written as three corner numbers, anticlockwise seen from outside; the FIRST corner is the one the numeral's
top points to.
"""
import json, math, sys

PHI = (1 + math.sqrt(5)) / 2
# Neighbours of every number on a common d20 (each face touches three others).
NEAR = {1: (7, 13, 19), 2: (12, 18, 20), 3: (16, 17, 19), 4: (11, 14, 18), 5: (13, 15, 18), 6: (9, 14, 16), 7: (1, 15, 17),
        8: (10, 16, 20), 9: (6, 11, 19), 10: (8, 12, 17), 11: (4, 9, 13), 12: (2, 10, 15), 13: (1, 5, 11), 14: (4, 6, 20),
        15: (5, 7, 12), 16: (3, 6, 8), 17: (3, 7, 10), 18: (2, 4, 5), 19: (1, 3, 9), 20: (2, 8, 14)}


def sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def unit(a): k = math.sqrt(dot(a, a)); return (a[0] / k, a[1] / k, a[2] / k)


def corners():
    out = []
    for a in (-1, 1):
        for b in (-PHI, PHI):
            out += [(0, a, b), (a, b, 0), (b, 0, a)]
    return [unit(v) for v in out]


def triangles(v):
    """All 20 faces as corner triples, anticlockwise seen from outside."""
    edge = min(math.dist(v[0], v[i]) for i in range(1, 12)) + 1e-6
    out = []
    for i in range(12):
        for j in range(i + 1, 12):
            for k in range(j + 1, 12):
                if math.dist(v[i], v[j]) < edge and math.dist(v[j], v[k]) < edge and math.dist(v[i], v[k]) < edge:
                    c = tuple(sum(v[q][n] for q in (i, j, k)) for n in range(3))
                    out.append((i, j, k) if dot(cross(sub(v[j], v[i]), sub(v[k], v[i])), c) > 0 else (i, k, j))
    return out


def layout():
    """-> (corners, faces): faces[n - 1] = the three corners of the face with number n, numeral's top corner first."""
    v = corners()
    tris = triangles(v)
    assert len(tris) == 20
    touch = {a: [b for b in range(20) if b != a and len(set(tris[a]) & set(tris[b])) == 2] for a in range(20)}

    def after(face, corner):          # the neighbour across the edge that starts at this corner, going anticlockwise
        t = tris[face]
        i = t.index(corner)
        pair = {t[i], t[(i + 1) % 3]}
        return next(b for b in touch[face] if pair <= set(tris[b]))

    # 20 on face 0, numeral's top toward its first corner. Anticlockwise from that corner the edges are: left, bottom, right.
    # Left of the 20 is 8, below it 14, right of it 2.
    place = {20: 0, 8: after(0, tris[0][0]), 14: after(0, tris[0][1]), 2: after(0, tris[0][2])}
    used = set(place.values())

    def solve():
        todo = [n for n in range(1, 21) if n not in place]
        if not todo:
            return True
        # the number with the most neighbours already placed is the most constrained
        n = max(todo, key=lambda q: sum(1 for m in NEAR[q] if m in place))
        options = None
        for m in NEAR[n]:
            if m in place:
                s = set(touch[place[m]])
                options = s if options is None else options & s
        for f in sorted(options if options is not None else range(20)):
            if f in used:
                continue
            place[n] = f; used.add(f)
            if all(place[m] in touch[f] for m in NEAR[n] if m in place) and solve():
                return True
            del place[n]; used.discard(f)
        return False

    assert solve(), "the neighbour table does not fit an icosahedron"
    pole = unit(tuple(sum(v[q][n] for q in tris[place[20]]) for n in range(3)))
    faces = []
    for n in range(1, 21):
        t = tris[place[n]]
        if n == 20:
            top = t[0]
        elif n == 1:                  # like the 20: its top is the corner away from the 7 (21 - 14)
            top = next(c for c in t if c not in tris[place[7]])
        else:                         # the one corner that is nearest to, or farthest from, the 20
            h = sorted(t, key=lambda c: dot(v[c], pole))
            top = h[2] if dot(v[h[2]], pole) - dot(v[h[1]], pole) > 1e-6 else h[0]
        i = t.index(top)
        faces.append((t[i], t[(i + 1) % 3], t[(i + 2) % 3]))
    check(v, faces)
    return v, faces


def frame(v, face):
    """-> (centre, right, up, normal) of a face; right and up lie in the face, up toward the numeral's top corner."""
    a, b, c = (v[i] for i in face)
    centre = tuple((a[n] + b[n] + c[n]) / 3 for n in range(3))
    normal = unit(centre)
    up = unit(sub(a, centre))
    return centre, cross(up, normal), up, normal


def check(v, faces):
    assert sorted(set(faces)) == sorted(faces) and len(faces) == 20
    for n in range(1, 21):
        c, right, up, normal = frame(v, faces[n - 1])
        opposite = frame(v, faces[20 - n])[0]
        assert math.dist(c, tuple(-x for x in opposite)) < 1e-9, "opposite faces must add up to 21"
        near = sorted(m for m in range(1, 21) if m != n and len(set(faces[m - 1]) & set(faces[n - 1])) == 2)
        assert near == sorted(NEAR[n]), (n, near)
        assert dot(cross(right, up), normal) > 0.999


if __name__ == "__main__":
    v, faces = layout()
    if "--json" in sys.argv:
        print(json.dumps({"corners": v, "faces": faces}))
    else:
        print("layout fits: 20 faces, opposite faces add up to 21, neighbours as on a common d20")
        print("faces (number 1 first; corners anticlockwise from outside, numeral's top corner first):")
        print("  " + ",".join("%d,%d,%d" % f for f in faces))
