"""Renders the tie-break dice for the controller page: an aged bone d20, inked, thrown onto an invisible table.

Original art made for this mod. Nothing from the game is used or copied. Run with Blender's own Python:

    blender -b -P render_dice.py -- --out <folder> [--variant a|b|both] [--size 352] [--samples 96] [--sim-only] [--only-frames 1,8,24]

Per variant it writes <out>/<variant>/f_01.png … f_40.png (the tumble; the face that ends on top is blank),
n_<number>_<frame>.png (the same frames with that number on the face that ends on top) and meta.json. pack_dice.py turns those
into the sprite sheets the page loads. See README.md.
"""
import bpy, bmesh, sys, os, math, random, json, time
from mathutils import Vector, Matrix, Quaternion

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None, flag=False):
    if name not in argv:
        return False if flag else default
    return True if flag else argv[argv.index(name) + 1]


OUT = arg("--out", os.path.join(os.path.dirname(os.path.abspath(__file__)), "out"))
VARIANTS = ["a", "b"] if arg("--variant", "both") == "both" else [arg("--variant")]
SIZE = int(arg("--size", "512"))
SAMPLES = int(arg("--samples", "96"))
CPU = int(arg("--cpu", "0"))    # > 0: this many processor threads instead of the graphics card
SIM_ONLY = arg("--sim-only", flag=True)
ONLY = [int(x) for x in arg("--only-frames", "").split(",") if x]
FONT = arg("--font", r"C:\Windows\Fonts\palab.ttf")   # rendered from, never bundled; needs lining figures (all digits the same height)

FRAMES = 40                      # tumble frames; the last one is the die at rest
NUMERAL = 0.27                   # height of a digit on the die (radius 1)
CUTS = 23                        # subdivision of every face edge: enough vertices to round and chip the edges
# Two different throws: where the die starts, how it moves and spins for the first frames, and the random seed.
THROWS = {
    "a": dict(start=(-0.55, 0.30, 2.5), vel=(0.05, -0.03, -0.10), spin=(0.12, 0.30, -0.20), seed=11),
    "b": dict(start=(0.5, 0.4, 2.4), vel=(-0.05, -0.036, -0.09), spin=(-0.18, 0.28, 0.25), seed=29),
}
KEY_LIGHT = Vector((-4.0, -2.5, 8.6))     # candle: upper left of the picture, a little toward the viewer
CAM_ELEVATION, CAM_AZIMUTH = math.radians(66), math.radians(-90)   # 3/4 view from above, looking along +Y
CAM_END = math.radians(86)       # the view leans over the die as it settles, so the result is the middle triangle


# ------------------------------------------------------------------ the die

def point_segment(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length


def build_die(rng):
    """-> (object, faces): a d20 of radius 1 with rounded, chipped edges; faces = [(centre, normal, [corners])]."""
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1.0)
    bm.faces.ensure_lookup_table()
    faces = [(f.calc_center_median().copy(), f.normal.copy(), [v.co.copy() for v in f.verts]) for f in bm.faces]
    edges = [(e.verts[0].co.copy(), e.verts[1].co.copy()) for e in bm.edges]
    corners = [v.co.copy() for v in bm.verts]
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=CUTS, use_grid_fill=True)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table()

    # chips: a handful of bites out of edges and corners
    chips = []
    for _ in range(5):
        a, b = rng.choice(edges)
        chips.append((a.lerp(b, rng.uniform(0.12, 0.88)), rng.uniform(0.09, 0.17), rng.uniform(0.012, 0.028)))
    for c in rng.sample(corners, 2):
        chips.append((c.copy(), rng.uniform(0.13, 0.2), rng.uniform(0.02, 0.04)))

    dist = []
    for v in bm.verts:
        p = v.co.copy()
        d = min(point_segment(p, a, b) for a, b in edges)
        dist.append(d)
        inward = -p.normalized()
        push = 0.0
        if d < 0.10:
            push += 0.042 * (1 - d / 0.10) ** 2                       # rounded edges
        for c, r, depth in chips:
            q = (p - c).length
            if q < r:
                push += depth * (1 - q / r) ** 1.5 * (0.75 + 0.25 * math.sin(40 * p.x + 31 * p.y + 23 * p.z))
        v.co = p + inward * push
    mesh = bpy.data.meshes.new("die")
    bm.to_mesh(mesh)
    bm.free()
    for poly in mesh.polygons:
        poly.use_smooth = True
    attr = mesh.color_attributes.new("edge", "FLOAT_COLOR", "POINT")     # R: distance to the nearest edge (0.3 = 1)
    for i, d in enumerate(dist):
        attr.data[i].color = (min(1.0, d / 0.3), 0, 0, 1)
    obj = bpy.data.objects.new("die", mesh)
    bpy.context.scene.collection.objects.link(obj)
    return obj, faces


def build_hull(die, rng):
    """Ink outline: a slightly larger shell with its normals turned inside out, drawn only where it faces the camera."""
    mesh = die.data.copy()
    mesh.name = "outline"
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.normal_update()
    for v in bm.verts:
        wobble = 0.5 + 0.5 * math.sin(9 * v.co.x + 5 * v.co.z) * math.sin(7 * v.co.y + 3)
        v.co += v.normal * (0.062 + 0.014 * wobble)                    # uneven line weight
    bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new("outline", mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = die
    for flag in ("visible_shadow", "visible_diffuse", "visible_glossy", "visible_transmission", "visible_volume_scatter"):
        setattr(obj, flag, False)
    return obj


# ------------------------------------------------------------------ numerals

_glyphs = {}


def glyph_mesh(number, font):
    """Flat mesh of the number, centred. One size for every number: a digit is 1 high. 6 and 9 are underlined, as on real dice."""
    if number in _glyphs:
        return _glyphs[number]

    def outline(text):
        curve = bpy.data.curves.new("num", "FONT")
        curve.body, curve.font, curve.resolution_u = text, font, 6
        obj = bpy.data.objects.new("num", curve)
        bpy.context.scene.collection.objects.link(obj)
        mesh = bpy.data.meshes.new_from_object(obj.evaluated_get(bpy.context.evaluated_depsgraph_get()))
        bpy.data.objects.remove(obj)
        verts, polys = [(v.co.x, v.co.y) for v in mesh.vertices], [list(p.vertices) for p in mesh.polygons]
        bpy.data.meshes.remove(mesh)
        return verts, polys

    ones = [y for _, y in outline("1")[0]]
    low, tall = min(ones), max(ones) - min(ones)
    verts, polys = outline(str(number))
    xs = [x for x, _ in verts]
    cx = (min(xs) + max(xs)) / 2
    verts = [((x - cx) / tall, (y - low) / tall - 0.5) for x, y in verts]
    if number in (6, 9):
        n = len(verts)
        verts += [(-0.36, -0.74), (0.36, -0.74), (0.36, -0.62), (-0.36, -0.62)]
        polys.append([n, n + 1, n + 2, n + 3])
    _glyphs[number] = (verts, polys)
    return _glyphs[number]


def numerals_object(name, items, font, die, mats):
    """items = [(number, face centre, face normal, up direction in the face plane)] in the die's own space."""
    verts, polys, mat_index = [], [], []
    for number, centre, normal, up in items:
        gv, gp = glyph_mesh(number, font)
        up = (up - normal * up.dot(normal)).normalized()
        right = up.cross(normal).normalized()
        radius = NUMERAL                              # all alike: a bigger result would give the roll away
        # A light sliver below and to the right of every stroke makes the dark numeral read as cut into the bone.
        for layer, (dx, dy, lift) in enumerate(((0.0, 0.0, 0.008), (0.010, -0.010, 0.005))):
            base = len(verts)
            for x, y in gv:
                verts.append(centre + right * (x * radius + dx) + up * (y * radius + dy) + normal * lift)
            for p in gp:
                polys.append([base + i for i in p])
                mat_index.append(2 if layer else 0)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([tuple(v) for v in verts], [], polys)
    for m in ("ink", "worn", "cut"):
        mesh.materials.append(mats[m])
    for poly, m in zip(mesh.polygons, mat_index):
        poly.material_index = m
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = die
    obj.visible_shadow = False
    return obj


# ------------------------------------------------------------------ materials

def node(tree, kind, **props):
    n = tree.nodes.new(kind)
    for k, v in props.items():
        setattr(n, k, v)
    return n


def make_materials():
    mats = {}

    # aged bone with ink in the edges and grime in the recesses
    m = bpy.data.materials.new("bone")
    m.use_nodes = True
    t = m.node_tree
    t.nodes.clear()
    out = node(t, "ShaderNodeOutputMaterial")
    bsdf = node(t, "ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 0.68
    bsdf.inputs["Specular IOR Level"].default_value = 0.22
    t.links.new(bsdf.outputs[0], out.inputs[0])
    attr = node(t, "ShaderNodeAttribute", attribute_name="edge")
    sep = node(t, "ShaderNodeSeparateColor")
    t.links.new(attr.outputs["Color"], sep.inputs[0])
    coords = node(t, "ShaderNodeTexCoord")
    wob = node(t, "ShaderNodeTexNoise")                                   # makes the ink line uneven
    wob.inputs["Scale"].default_value = 5.5
    wob.inputs["Detail"].default_value = 3.0
    t.links.new(coords.outputs["Object"], wob.inputs["Vector"])
    width = node(t, "ShaderNodeMath", operation="MULTIPLY_ADD")           # line half-width, in the attribute's units
    width.inputs[1].default_value = 0.08
    width.inputs[2].default_value = 0.125
    t.links.new(wob.outputs["Fac"], width.inputs[0])
    gap = node(t, "ShaderNodeMath", operation="SUBTRACT")
    t.links.new(sep.outputs[0], gap.inputs[0])
    t.links.new(width.outputs[0], gap.inputs[1])
    paper = node(t, "ShaderNodeMapRange")                                 # 0 = ink, 1 = bone
    paper.inputs["From Min"].default_value = -0.012
    paper.inputs["From Max"].default_value = 0.012
    t.links.new(gap.outputs[0], paper.inputs["Value"])
    blotch = node(t, "ShaderNodeTexNoise")
    blotch.inputs["Scale"].default_value = 2.3
    blotch.inputs["Detail"].default_value = 6.0
    blotch.inputs["Roughness"].default_value = 0.65
    t.links.new(coords.outputs["Object"], blotch.inputs["Vector"])
    recess = node(t, "ShaderNodeMapRange")                                # grime gathers toward the edges
    recess.inputs["From Min"].default_value = 0.05
    recess.inputs["From Max"].default_value = 0.75
    recess.inputs["To Min"].default_value = 0.95
    recess.inputs["To Max"].default_value = 0.0
    t.links.new(sep.outputs[0], recess.inputs["Value"])
    blot = node(t, "ShaderNodeMapRange")
    blot.inputs["From Min"].default_value = 0.40
    blot.inputs["From Max"].default_value = 0.68
    blot.inputs["To Max"].default_value = 0.8
    t.links.new(blotch.outputs["Fac"], blot.inputs["Value"])
    grime = node(t, "ShaderNodeMath", operation="MAXIMUM")
    t.links.new(recess.outputs[0], grime.inputs[0])
    t.links.new(blot.outputs[0], grime.inputs[1])
    bone = node(t, "ShaderNodeMixRGB")
    bone.inputs[1].default_value = (0.84, 0.78, 0.63, 1)                  # ivory
    bone.inputs[2].default_value = (0.26, 0.17, 0.09, 1)                  # old brown
    t.links.new(grime.outputs[0], bone.inputs[0])
    col = node(t, "ShaderNodeMixRGB")
    col.inputs[1].default_value = (0.022, 0.015, 0.010, 1)                # ink
    t.links.new(paper.outputs[0], col.inputs[0])
    t.links.new(bone.outputs[0], col.inputs[2])
    t.links.new(col.outputs[0], bsdf.inputs["Base Color"])
    pits = node(t, "ShaderNodeTexNoise")
    pits.inputs["Scale"].default_value = 26.0
    pits.inputs["Detail"].default_value = 2.0
    t.links.new(coords.outputs["Object"], pits.inputs["Vector"])
    bump = node(t, "ShaderNodeBump")
    bump.inputs["Strength"].default_value = 0.32
    bump.inputs["Distance"].default_value = 0.03
    t.links.new(pits.outputs["Fac"], bump.inputs["Height"])
    t.links.new(bump.outputs[0], bsdf.inputs["Normal"])
    mats["bone"] = m

    for name, colour, rough in (("ink", (0.016, 0.010, 0.007, 1), 0.85), ("worn", (0.15, 0.085, 0.04, 1), 0.85), ("cut", (0.95, 0.88, 0.70, 1), 0.7)):
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        b = m.node_tree.nodes["Principled BSDF"]
        b.inputs["Base Color"].default_value = colour
        b.inputs["Roughness"].default_value = rough
        b.inputs["Specular IOR Level"].default_value = 0.1
        mats[name] = m

    # outline shell: black where its (reversed) faces look at the camera, nothing otherwise
    m = bpy.data.materials.new("outline")
    m.use_nodes = True
    t = m.node_tree
    t.nodes.clear()
    out = node(t, "ShaderNodeOutputMaterial")
    mix = node(t, "ShaderNodeMixShader")
    geo = node(t, "ShaderNodeNewGeometry")
    black = node(t, "ShaderNodeEmission")
    black.inputs["Color"].default_value = (0.012, 0.008, 0.006, 1)
    black.inputs["Strength"].default_value = 1.0
    clear = node(t, "ShaderNodeBsdfTransparent")
    t.links.new(geo.outputs["Backfacing"], mix.inputs[0])
    t.links.new(black.outputs[0], mix.inputs[1])
    t.links.new(clear.outputs[0], mix.inputs[2])
    t.links.new(mix.outputs[0], out.inputs[0])
    mats["outline"] = m
    return mats


# ------------------------------------------------------------------ throw

def simulate(die, throw):
    """Rigid-body throw. -> world matrices per simulated frame, from release until the die lies still."""
    scene = bpy.context.scene
    bpy.ops.mesh.primitive_plane_add(size=60)
    ground = bpy.context.active_object
    ground.name = "table"
    bpy.ops.rigidbody.world_add()
    world = scene.rigidbody_world
    scene.gravity = (0, 0, -34)           # a small, heavy die: it falls and settles fast
    world.substeps_per_frame = 30
    world.solver_iterations = 30
    world.point_cache.frame_start, world.point_cache.frame_end = 1, 400
    for obj, kind in ((ground, "PASSIVE"), (die, "ACTIVE")):
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.rigidbody.object_add(type=kind)
    ground.rigid_body.friction, ground.rigid_body.restitution = 0.95, 0.42
    ground.rigid_body.collision_shape = "BOX"
    rb = die.rigid_body
    rb.collision_shape, rb.mass, rb.friction, rb.restitution = "CONVEX_HULL", 1.0, 0.9, 0.38
    rb.linear_damping, rb.angular_damping = 0.06, 0.42
    rb.collision_margin = 0.0
    # Hand-animate the first frames, then let go: the die keeps that speed and spin.
    die.rotation_mode = "XYZ"
    release = 4
    for f in range(1, release + 1):
        k = f - 1
        die.location = Vector(throw["start"]) + Vector(throw["vel"]) * k
        die.rotation_euler = [s * k for s in throw["spin"]]
        die.keyframe_insert("location", frame=f)
        die.keyframe_insert("rotation_euler", frame=f)
        rb.kinematic = f < release
        rb.keyframe_insert("kinematic", frame=f)
    mats, still = [], 0
    for f in range(1, 400):
        scene.frame_set(f)
        mats.append(die.matrix_world.copy())
        if f > release + 10:
            a, b = mats[-2], mats[-1]
            moved = (a.translation - b.translation).length + a.to_quaternion().rotation_difference(b.to_quaternion()).angle
            still = still + 1 if moved < 2e-4 else 0
            if still >= 6:
                break
    # The useful part ends when the die is within a hair of its resting pose; the long tail of tiny rocking is dropped.
    last = mats[-1]
    settle = len(mats) - 1
    for i in range(len(mats) - 1, release, -1):
        m = mats[i]
        if (m.translation - last.translation).length > 0.012 or m.to_quaternion().rotation_difference(last.to_quaternion()).angle > math.radians(1.2):
            break
        settle = i
    mats[settle] = last
    # take the physics away again; the chosen frames become plain keyframes
    die.animation_data_clear()
    for obj in (die, ground):
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.rigidbody.object_remove()
    bpy.ops.rigidbody.world_remove()
    return mats[release - 1:settle + 1], ground


def square_up(rest, faces):
    """Turns the resting die on the table so its top triangle points straight up in the picture."""
    rot = rest.to_3x3()
    centre, _, corners = max(faces, key=lambda f: (rot @ f[1]).z)
    tips = [rot @ (c - centre) for c in corners]
    off = min((math.atan2(t.x, t.y) for t in tips), key=abs)          # the camera looks along +Y
    return Matrix.Translation(rest.translation) @ Matrix.Rotation(off, 4, "Z") @ rot.to_4x4()


def choreograph(rest, faces, name):
    """The roll itself, evenly timed: fast tumbling and bounces, a stop on the edge of a neighbouring number, then the die
    tips over onto the result. Only the resting pose comes from the physics."""
    rot = rest.to_3x3()
    up = Vector((0, 0, 1))
    normals = [(rot @ f[1]).normalized() for f in faces]
    top = max(range(20), key=lambda i: normals[i].z)
    side = 1 if name == "a" else -1
    beside = max((i for i in range(20) if i != top and normals[i].z > 0.7), key=lambda i: normals[i].x * side)
    axis, tip = normals[beside].cross(up).normalized(), math.acos(normals[beside].z)
    corners = [rot @ c for f in faces for c in f[2]]
    floor = min(c.z for c in corners)
    hops = ((-0.16, 0.15, 1.15), (0.15, 0.33, 0.62), (0.33, 0.47, 0.28), (0.47, 0.57, 0.10))

    def pose(u):
        if u < 0.62:
            k = 1 - u / 0.62
            angle, yaw = tip + 15.0 * k ** 1.7, side * 4.0 * k ** 2
        elif u < 0.86:
            k = (u - 0.62) / 0.24
            angle, yaw = tip * (1 - 0.52 * k ** 2.2), 0.0
        elif u < 0.93:
            k = (u - 0.86) / 0.07
            angle, yaw = tip * 0.48 * (1 - k ** 1.5), 0.0
        else:
            angle, yaw = tip * 0.09 * math.sin(math.pi * min(1.0, (u - 0.93) / 0.05)), 0.0
        turn = Matrix.Rotation(yaw, 3, up) @ Matrix.Rotation(angle, 3, axis)
        hop = sum(h * 4 * (u - a) * (b - u) / (b - a) ** 2 for a, b, h in hops if a <= u < b)
        z = hop - min((turn @ c).z for c in corners) + floor + rest.translation.z
        return Matrix.Translation((0, 0, z)) @ (turn @ rot).to_4x4()
    return [pose(i / (FRAMES - 1)) for i in range(FRAMES)]


def keyframe_throw(die, picks):
    """The poses on frames 1 to FRAMES, then the last one held for six more."""
    die.rotation_mode = "QUATERNION"
    prev = None
    for i, m in enumerate(picks + [picks[-1]] * 6):
        loc, quat, _ = m.decompose()
        if prev is not None and prev.dot(quat) < 0:
            quat.negate()
        prev = quat
        die.location, die.rotation_quaternion = loc, quat
        die.keyframe_insert("location", frame=i + 1)
        die.keyframe_insert("rotation_quaternion", frame=i + 1)
    for fc in die.animation_data.action.fcurves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"
    return picks


# ------------------------------------------------------------------ scene

def camera_basis(i=FRAMES - 1):
    """The camera's right, up and back directions on frame i (from 0); the default is the die at rest."""
    k = max(0.0, min(1.0, (i / (FRAMES - 1) - 0.45) / 0.45))
    e = CAM_ELEVATION + (CAM_END - CAM_ELEVATION) * k * k * (3 - 2 * k)
    ce, se, ca, sa = math.cos(e), math.sin(e), math.cos(CAM_AZIMUTH), math.sin(CAM_AZIMUTH)
    back = Vector((ce * ca, ce * sa, se))            # from the scene toward the camera
    right = Vector((-sa, ca, 0)).normalized()
    up = back.cross(right).normalized()
    return right, up, back


def setup_camera(die, hull, picks):
    """Orthographic 3/4 camera that slides along with the die over the table (the page adds the sideways travel), framed
    so the die and its outline are inside the picture on every frame, and its shadow whenever it is near the table."""
    xs, ys = [], []
    pts = [v.co for v in hull.data.vertices][::7]
    for i, m in enumerate(picks):
        right, up, back = camera_basis(i)
        slide = Vector((m.translation.x, m.translation.y, 0))
        for p in pts:
            w = m @ p
            xs.append((w - slide).dot(right)); ys.append((w - slide).dot(up))
            if w.z > 0.02 and m.translation.z < 1.25:  # the shadow counts once the die is on or just above the table (pack_dice.py fades it out with height)
                s = KEY_LIGHT + (w - KEY_LIGHT) * (KEY_LIGHT.z / (KEY_LIGHT.z - w.z))
                xs.append((s - slide).dot(right)); ys.append((s - slide).dot(up))
    cx, cy = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    span = max(max(xs) - min(xs), max(ys) - min(ys)) * 1.10
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type, cam_data.ortho_scale = "ORTHO", span
    cam_data.clip_start, cam_data.clip_end = 1, 200
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    cam.rotation_mode = "QUATERNION"
    for i, m in enumerate(picks + [picks[-1]] * 6):
        right, up, back = camera_basis(min(i, FRAMES - 1))
        cam.location = right * cx + up * cy + back * 40 + Vector((m.translation.x, m.translation.y, 0))
        cam.rotation_quaternion = Matrix((right, up, back)).transposed().to_quaternion()
        cam.keyframe_insert("rotation_quaternion", frame=i + 1)
        cam.keyframe_insert("location", frame=i + 1)
    for fc in cam.animation_data.action.fcurves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"
    bpy.context.scene.camera = cam
    return span, up


def setup_lights():
    def light(name, kind, pos, colour, power, radius, shadow=True):
        d = bpy.data.lights.new(name, kind)
        d.color, d.energy, d.shadow_soft_size = colour, power, radius
        d.use_shadow = shadow
        o = bpy.data.objects.new(name, d)
        o.location = pos
        bpy.context.scene.collection.objects.link(o)
        return o
    light("candle", "POINT", KEY_LIGHT, (1.0, 0.73, 0.46), 6300, 0.34)
    light("rim", "POINT", (5.5, 6.0, 3.2), (0.42, 0.58, 1.0), 420, 1.0, shadow=False)
    light("ember", "POINT", (2.5, -6.0, 1.2), (1.0, 0.45, 0.2), 60, 2.0, shadow=False)     # keeps the shadow side from going flat black
    world = bpy.data.worlds.new("dark")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.05, 0.03, 0.02, 1)
    bg.inputs["Strength"].default_value = 0.08
    bpy.context.scene.world = world


def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    prefs = bpy.context.preferences.addons["cycles"].preferences
    device = "CPU"
    if CPU:
        scene.render.threads_mode, scene.render.threads = "FIXED", CPU
    for kind in () if CPU else ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            gpus = [d for d in prefs.devices if d.type == kind]
            if gpus:
                for d in prefs.devices:
                    d.use = d.type == kind
                device = kind
                break
        except Exception:
            pass
    scene.cycles.device = "GPU" if device != "CPU" else "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = True
    scene.cycles.seed = 7
    scene.cycles.max_bounces = 6
    scene.cycles.transparent_max_bounces = 12
    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = SIZE
    scene.render.resolution_percentage = 100
    scene.render.use_motion_blur = True
    scene.render.motion_blur_shutter = 0.55
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.frame_start, scene.frame_end = 1, FRAMES + 6
    return device


def render(path, frame):
    scene = bpy.context.scene
    scene.frame_set(frame)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# ------------------------------------------------------------------ one variant

def make_variant(name):
    t0 = time.time()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    _glyphs.clear()
    throw = THROWS[name]
    rng = random.Random(throw["seed"])
    die, faces = build_die(rng)
    mats, ground = simulate(die, throw)
    picks = keyframe_throw(die, choreograph(square_up(mats[-1], faces), faces, name))
    rest = picks[-1]
    rot = rest.to_3x3()
    top = max(range(20), key=lambda i: (rot @ faces[i][1]).z)
    tilt = math.degrees(math.acos(max(-1, min(1, (rot @ faces[top][1]).z))))
    height = max(m.translation.z for m in picks)
    xs, ys, zs = [m.translation.x for m in mats], [m.translation.y for m in mats], [m.translation.z for m in mats]
    bounces = sum(1 for i in range(1, len(zs) - 1) if zs[i] < zs[i - 1] and zs[i] <= zs[i + 1] and zs[i + 1] - zs[i] > 0.004)
    print("DICE %s: %d simulated frames, top face %d (tilt %.2f deg), highest point %.2f, rest at (%.2f, %.2f), x %.2f..%.2f, y %.2f..%.2f, bounces %d"
          % (name, len(mats), top, tilt, height, rest.translation.x, rest.translation.y, min(xs), max(xs), min(ys), max(ys), bounces), flush=True)
    out = os.path.join(OUT, name)
    os.makedirs(out, exist_ok=True)
    if SIM_ONLY:
        return

    materials = make_materials()
    die.data.materials.append(materials["bone"])
    hull = build_hull(die, rng)
    hull.data.materials.clear()
    hull.data.materials.append(materials["outline"])
    ground.is_shadow_catcher = True
    span, cam_up = setup_camera(die, hull, picks)
    setup_lights()
    device = setup_render()
    font = bpy.data.fonts.load(FONT)

    # Numbers: 1-19 on the other faces in a shuffled order; the top face is the one the page fills in.
    others = [i for i in range(20) if i != top]
    numbers = list(range(1, 20))
    rng.shuffle(numbers)
    on_face = dict(zip(others, numbers))
    up_in_die = rot.inverted() @ cam_up                       # so the top numeral reads upright in the picture

    def face_item(i, number):
        centre, normal, corners = faces[i]
        # Every numeral is square to its triangle (toward a corner or toward an edge), whichever is most upright at rest.
        ways = [(c - centre).normalized() * k for c in corners for k in (1, -1)]
        up = max(ways, key=lambda w: w.dot(up_in_die))
        return (number, centre, normal, up)

    side_ups = {i: face_item(i, on_face[i]) for i in others}
    base = numerals_object("numerals", [side_ups[i] for i in others], font, die, materials)
    print("DICE %s: %s, die is %.0f%% of the frame width, setup %.1f s" % (name, device, 100 * 2.1 / span, time.time() - t0), flush=True)

    scene = bpy.context.scene
    frames = ONLY or list(range(1, FRAMES + 1))
    for f in frames:
        scene.render.use_motion_blur = f < FRAMES             # the last frame is the die at rest: no blur, same pixels as the numbers
        render(os.path.join(out, "f_%02d.png" % f), FRAMES + 6 if f == FRAMES else f)
    # The same frames without the table: the die alone. pack_dice.py uses the difference to treat the shadow separately.
    ground.hide_render = True
    scene.cycles.samples, scene.cycles.use_denoising = 24, False
    for f in frames:
        scene.render.use_motion_blur = f < FRAMES
        render(os.path.join(out, "a_%02d.png" % f), FRAMES + 6 if f == FRAMES else f)
    ground.hide_render = False
    scene.cycles.samples, scene.cycles.use_denoising = SAMPLES, True
    # Every number, through the whole throw: the die is cut with n on the face that ends on top, so it lands on n.
    # A frame where neither changed face can be seen is the same for every number and is skipped.
    base.hide_render = True
    for n in ((20, 14, 6) if ONLY else range(1, 21)):
        # If n is already on another face, that face takes 20 instead (the one number not in use).
        items, changed = [face_item(top, n)], [top]
        for i in others:
            number, centre, normal, up = side_ups[i]
            if number == n:
                changed.append(i)
            items.append((20 if number == n else number, centre, normal, up))
        obj = numerals_object("result", items, font, die, materials)
        for f in frames:
            near = picks[max(0, f - 2):f + 1]
            back = camera_basis(f - 1)[2]
            if not any((m.to_3x3() @ faces[i][1]).dot(back) > 0.02 for m in near for i in changed):
                continue
            scene.render.use_motion_blur = f < FRAMES
            render(os.path.join(out, "n_%02d_%02d.png" % (n, f)), FRAMES + 6 if f == FRAMES else f)
        bpy.data.objects.remove(obj)
        print("DICE %s: number %d, %.0f s" % (name, n, time.time() - t0), flush=True)
    base.hide_render = False
    with open(os.path.join(out, "meta.json"), "w") as fh:
        json.dump({"variant": name, "size": SIZE, "frames": FRAMES, "samples": SAMPLES, "device": device, "top_face": top,
                   "simulated_frames": len(mats), "height": [round(m.translation.z, 3) for m in picks],
                   "seconds": round(time.time() - t0, 1)}, fh, indent=1)
    print("DICE %s: rendered in %.1f s" % (name, time.time() - t0), flush=True)


for v in VARIANTS:
    make_variant(v)
print("DICE done", flush=True)
