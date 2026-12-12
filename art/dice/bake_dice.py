"""Bakes the d20's twenty faces: aged bone, ink in the edges, each numeral cut and inked into its own face.

Original art made for this mod. Nothing from the game is used or copied. Run with Blender's own Python (4.2 or newer):

    blender -b -P bake_dice.py -- [--out <folder for the raw renders>] [--samples 64] [--only 20,6,9]

It builds the die from d20_layout.py (rounded, chipped edges; every face carries its number), photographs each face
straight on under an even light, and packs the twenty pictures into one sheet, 5 x 4, number 1 first:

    src/Plugin/Web/page/assets/dice-faces.webp    192 px a face, for the controller page (served as icon/dice/faces.png)
    src/Plugin/Coop/Panel/dice/faces.png          256 px a face, for the Shared Screen (Unity cannot read WebP)
    art/dice/preview/faces.png                    the sheet on the page's dark background, to look at

The page and the plugin draw the die live from these: a face picture is laid onto its triangle of the turning die
(dice.js, DiceOverlay.cs), so every pose is a true d20 and both screens show the same one. A picture covers a square of
SPAN die radii around the middle of its triangle, numeral upright; outside the triangle it is see-through, with a
dark ink rim a hair wider than the triangle so neighbouring faces overlap without a gap. See README.md.
"""
import bpy, bmesh, sys, os, math, random, time
import numpy as np
from mathutils import Vector, Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import d20_layout

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default):
    return argv[argv.index(name) + 1] if name in argv else default


OUT = os.path.abspath(arg("--out", os.path.join(HERE, "out", "faces")))
SAMPLES = int(arg("--samples", "64"))
ONLY = [int(x) for x in arg("--only", "").split(",") if x]
FONT = arg("--font", r"C:\Windows\Fonts\palab.ttf")   # rendered from, never bundled; needs lining figures (all digits the same height)
ASSETS = os.path.join(HERE, "..", "..", "src", "Plugin", "Web", "page", "assets")
HOST = os.path.join(HERE, "..", "..", "src", "Plugin", "Coop", "Panel", "dice")
PREVIEW = os.path.join(HERE, "preview")

RENDER = 768                     # raw render of one face; 3 x the plugin's tile, 4 x the page's
SPAN = 1.26                      # a face picture covers this many die radii, both ways (dice.js and DiceTrack.cs say the same)
LIFT = 0.1518                    # the picture's middle sits this far above the face's middle, so the triangle is centred
RIM = 0.014                      # the picture reaches this far past the triangle's edges
NUMERAL = 0.33                   # height of a digit on the die (radius 1)
CUTS = 23                        # subdivision of every face edge: enough vertices to round and chip the edges
BG = np.array([0x1b, 0x15, 0x11], dtype=np.float32) / 255.0      # the page's panel, for the preview only
INK = (0.016, 0.010, 0.007)


# ------------------------------------------------------------------ the die

def point_segment(p, a, b):
    ab = b - a
    t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
    return (p - (a + ab * t)).length


def build_die(rng, corners, faces):
    """A d20 of radius 1 with rounded, chipped edges, its faces where d20_layout puts them."""
    bm = bmesh.new()
    vs = [bm.verts.new(c) for c in corners]
    for f in faces:
        bm.faces.new([vs[i] for i in f])
    bm.normal_update()
    edges = [(e.verts[0].co.copy(), e.verts[1].co.copy()) for e in bm.edges]
    pts = [v.co.copy() for v in bm.verts]
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=CUTS, use_grid_fill=True)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table()

    chips = []                    # a handful of bites out of edges and corners
    for _ in range(6):
        a, b = rng.choice(edges)
        chips.append((a.lerp(b, rng.uniform(0.12, 0.88)), rng.uniform(0.08, 0.15), rng.uniform(0.010, 0.024)))
    for c in rng.sample(pts, 3):
        chips.append((c.copy(), rng.uniform(0.11, 0.17), rng.uniform(0.016, 0.03)))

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
    return obj


# ------------------------------------------------------------------ numerals

_glyphs = {}


def glyph_mesh(number, font):
    """Flat mesh of the number, centred. One size for every number: a digit is 1 high. 6 and 9 are underlined, as on real dice."""
    if number in _glyphs:
        return _glyphs[number]

    def outline(text):
        curve = bpy.data.curves.new("num", "FONT")
        curve.body, curve.font, curve.resolution_u = text, font, 8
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
        verts += [(-0.34, -0.71), (0.34, -0.71), (0.34, -0.60), (-0.34, -0.60)]
        polys.append([n, n + 1, n + 2, n + 3])
    _glyphs[number] = (verts, polys)
    return _glyphs[number]


def numerals_object(items, font, die, mats):
    """items = [(number, face centre, right, up, normal)] in the die's own space."""
    verts, polys, mat_index = [], [], []
    for number, centre, right, up, normal in items:
        gv, gp = glyph_mesh(number, font)
        raise_by = 0.035 if number in (6, 9) else 0.0     # the underline belongs to the numeral: keep the pair centred
        # A light sliver below and to the right of every stroke makes the dark numeral read as cut into the bone.
        for layer, (dx, dy, lift) in enumerate(((0.0, 0.0, 0.008), (0.008, -0.008, 0.005))):
            base = len(verts)
            for x, y in gv:
                verts.append(centre + right * (x * NUMERAL + dx) + up * (y * NUMERAL + dy + raise_by) + normal * lift)
            for p in gp:
                polys.append([base + i for i in p])
                mat_index.append(1 if layer else 0)
    mesh = bpy.data.meshes.new("numerals")
    mesh.from_pydata([tuple(v) for v in verts], [], polys)
    for m in ("ink", "cut"):
        mesh.materials.append(mats[m])
    for poly, m in zip(mesh.polygons, mat_index):
        poly.material_index = m
    obj = bpy.data.objects.new("numerals", mesh)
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
    bsdf.inputs["Roughness"].default_value = 0.72
    bsdf.inputs["Specular IOR Level"].default_value = 0.12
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
    width.inputs[1].default_value = 0.06
    width.inputs[2].default_value = 0.08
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
    recess.inputs["To Min"].default_value = 0.9
    recess.inputs["To Max"].default_value = 0.0
    t.links.new(sep.outputs[0], recess.inputs["Value"])
    blot = node(t, "ShaderNodeMapRange")
    blot.inputs["From Min"].default_value = 0.42
    blot.inputs["From Max"].default_value = 0.70
    blot.inputs["To Max"].default_value = 0.72
    t.links.new(blotch.outputs["Fac"], blot.inputs["Value"])
    grime = node(t, "ShaderNodeMath", operation="MAXIMUM")
    t.links.new(recess.outputs[0], grime.inputs[0])
    t.links.new(blot.outputs[0], grime.inputs[1])
    bone = node(t, "ShaderNodeMixRGB")
    bone.inputs[1].default_value = (0.84, 0.78, 0.63, 1)                  # ivory
    bone.inputs[2].default_value = (0.26, 0.17, 0.09, 1)                  # old brown
    t.links.new(grime.outputs[0], bone.inputs[0])
    col = node(t, "ShaderNodeMixRGB")
    col.inputs[1].default_value = INK + (1,)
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

    for name, colour, rough in (("ink", INK + (1,), 0.85), ("cut", (0.86, 0.78, 0.60, 1), 0.7)):
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        b = m.node_tree.nodes["Principled BSDF"]
        b.inputs["Base Color"].default_value = colour
        b.inputs["Roughness"].default_value = rough
        b.inputs["Specular IOR Level"].default_value = 0.1
        mats[name] = m
    return mats


# ------------------------------------------------------------------ scene

def setup_render():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    prefs = bpy.context.preferences.addons["cycles"].preferences
    device = "CPU"
    for kind in ("OPTIX", "CUDA"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if [d for d in prefs.devices if d.type == kind]:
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
    scene.cycles.max_bounces = 4
    scene.render.film_transparent = False
    scene.render.resolution_x = scene.render.resolution_y = RENDER
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    world = bpy.data.worlds.new("dark")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.9, 0.8, 0.7, 1)                 # a little light from all round, warm
    bg.inputs["Strength"].default_value = 0.16
    scene.world = world
    return device


def bake():
    t0 = time.time()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    corners, faces = d20_layout.layout()
    corners = [Vector(c) for c in corners]
    rng = random.Random(11)
    die = build_die(rng, corners, faces)
    mats = make_materials()
    die.data.materials.append(mats["bone"])
    frames = []
    for f in faces:
        centre, right, up, normal = (Vector(x) for x in d20_layout.frame(corners, f))
        frames.append((centre, right, up, normal))
    font = bpy.data.fonts.load(FONT)
    numerals_object([(n + 1,) + frames[n] for n in range(20)], font, die, mats)
    device = setup_render()

    scene = bpy.context.scene
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type, cam_data.ortho_scale = "ORTHO", SPAN
    cam_data.clip_start, cam_data.clip_end = 1, 50
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    sun_data = bpy.data.lights.new("lamp", "SUN")
    sun_data.color, sun_data.energy, sun_data.angle = (1.0, 0.90, 0.76), 2.9, math.radians(25)
    sun = bpy.data.objects.new("lamp", sun_data)
    scene.collection.objects.link(sun)
    cam.rotation_mode = sun.rotation_mode = "QUATERNION"
    os.makedirs(OUT, exist_ok=True)
    print("BAKE: %s, setup %.1f s" % (device, time.time() - t0), flush=True)
    for n in (ONLY or range(1, 21)):
        centre, right, up, normal = frames[n - 1]
        turn = Matrix((right, up, normal)).transposed().to_quaternion()
        cam.location = centre + up * LIFT + normal * 10
        cam.rotation_quaternion = turn
        # The lamp looks at the face from a little above its top-left: enough to give the pits and the cut numerals relief.
        lamp = (normal + up * 0.22 - right * 0.22).normalized()
        sun.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(lamp)
        scene.render.filepath = os.path.join(OUT, "face_%02d.png" % n)
        bpy.ops.render.render(write_still=True)
    print("BAKE: rendered in %.1f s" % (time.time() - t0), flush=True)


# ------------------------------------------------------------------ packing

def load(path):
    """-> float array (h, w, 3), top row first, sRGB values 0-1."""
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    return buf.reshape(h, w, 4)[::-1, :, :3].copy()


def save(arr, path, fmt, quality=90):
    h, w, _ = arr.shape
    img = bpy.data.images.new("out", w, h, alpha=True)
    img.alpha_mode = "STRAIGHT"
    img.pixels.foreach_set(np.clip(arr[::-1], 0, 1).astype(np.float32).ravel())
    img.filepath_raw = path
    img.file_format = fmt
    img.save(quality=quality)
    bpy.data.images.remove(img)
    return os.path.getsize(path)


def to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def to_srgb(c):
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - 0.055)


def shrink(arr, cell):
    """Box filter down to cell x cell in linear light."""
    k = arr.shape[0] // cell
    return to_srgb(to_linear(arr).reshape(cell, k, cell, k, 3).mean(axis=(1, 3))).astype(np.float32)


def mask(cell):
    """-> (how much of each pixel lies inside the triangle grown by RIM: the picture's see-through edge, one pixel soft;
    how far each pixel is outside the triangle itself, in die radii)."""
    edge = d20_layout.math.dist(*[d20_layout.corners()[i] for i in d20_layout.layout()[1][0][:2]])
    top, low, half = edge / math.sqrt(3), -edge / (2 * math.sqrt(3)), edge / 2
    px = SPAN / cell
    xs = ((np.arange(cell) + 0.5) / cell - 0.5) * SPAN
    ys = (0.5 - (np.arange(cell) + 0.5) / cell) * SPAN + LIFT
    x, y = np.meshgrid(xs, ys)
    pts = [(0.0, top), (-half, low), (half, low)]                       # anticlockwise
    inside = None
    for i in range(3):
        (ax, ay), (bx, by) = pts[i], pts[(i + 1) % 3]
        ex, ey = bx - ax, by - ay
        d = ((x - ax) * ey - (y - ay) * ex) / math.hypot(ex, ey)        # outside is positive
        inside = d if inside is None else np.maximum(inside, d)
    return np.clip(0.5 + (RIM - inside) / px, 0, 1).astype(np.float32), inside


def sheet(cell):
    a, beyond = mask(cell)
    ink = np.array(INK, dtype=np.float32) ** (1 / 2.2)
    rim_ink = np.clip(beyond / (RIM * 0.6), 0, 1)[..., None]          # 0 on the triangle, 1 from a little way past its edge
    out = np.zeros((4 * cell, 5 * cell, 4), dtype=np.float32)
    worst = 0.0
    for n in range(1, 21):
        rgb = shrink(load(os.path.join(OUT, "face_%02d.png" % n)), cell)
        # Past the triangle's own edge the picture runs into plain ink, and see-through pixels keep that dark colour, so no
        # light fringe can appear when the picture is scaled or turned.
        rgb = np.where(a[..., None] > 0, rgb * (1 - rim_ink) + ink * rim_ink, ink)
        rim = (a > 0.02) & (a < 0.98)
        worst = max(worst, float(rgb[rim].max()) if rim.any() else 0.0)
        y, x = divmod(n - 1, 5)
        out[y * cell:(y + 1) * cell, x * cell:(x + 1) * cell] = np.dstack([rgb, a])
    return out, worst


def pack():
    for folder in (ASSETS, HOST, PREVIEW):
        os.makedirs(folder, exist_ok=True)
    page, w1 = sheet(192)
    host, w2 = sheet(256)
    sizes = {
        "dice-faces.webp (page)": save(page, os.path.join(ASSETS, "dice-faces.webp"), "WEBP", 88),
        "faces.png (Shared Screen)": save(host, os.path.join(HOST, "faces.png"), "PNG", 100),
    }
    flat = host[..., :3] * host[..., 3:4] + BG * (1 - host[..., 3:4])
    save(np.dstack([flat, np.ones(flat.shape[:2], np.float32)]), os.path.join(PREVIEW, "faces.png"), "PNG")
    print("PACK: brightest colour on a see-through edge %.3f (0-1; bone is about 0.8, so well below means no light fringe)" % max(w1, w2), flush=True)
    for name, size in sizes.items():
        print("PACK %-28s %7.1f KB" % (name, size / 1024.0), flush=True)


if "--pack-only" not in argv:
    bake()
if not ONLY:
    pack()
print("BAKE done", flush=True)
