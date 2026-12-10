# Blender 4.2: Water Wells 2.0 models -> wells.bin (gzip) + optional renders.
# Usage: blender -b -P gen.py -- <out.bin> [render_dir]
# Models are authored in metres, Blender Z up, origin at the well centre on the ground. UVs point into the game's own
# texture atlases (river rocks, half log, plank quarter, rope) so the meshes are drawn with the game's materials.
# Renders need those atlases as PNGs in tools/tex/ (export them from the game; they are not included here).
import bpy, bmesh, math, random, struct, gzip, sys, os
from mathutils import Vector, Matrix, noise

HERE = os.path.dirname(os.path.abspath(__file__))
args = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), args[0] if args else 'wells.bin')
RENDER = os.path.join(HERE, args[1]) if len(args) > 1 else None

# Game materials (C# finds them by name) and the atlas regions we use.
M_ROCK = 'SmallRiverRockCdynamicWeather_LocalSnow'
M_BARK = 'LogHalf_LocalSnow'
M_WOOD = 'LogPlankQuarter_LocalSnow'
M_ROPE = 'StructureRope'
TEX = {M_ROCK: 'SmallRiverRockCdynamicWeather__BaseColorMap.png', M_BARK: 'LogHalf__BaseColorMap.png',
       M_WOOD: 'LogPlankQuarter__BaseColorMap.png', M_ROPE: 'StructureRope__BaseColorMap.png'}

# Grey river-rock islands in the rock atlas: (u, v, radius), v measured from the bottom.
ISLANDS = [(70, 110, 52), (190, 110, 52), (320, 85, 60), (450, 62, 42), (350, 255, 52), (240, 370, 60), (130, 430, 46),
           (470, 300, 40), (475, 440, 34)]
ISLANDS = [(x / 512, 1 - y / 512, r / 512) for x, y, r in ISLANDS]
BARK_U = (0.03, 0.47)          # LogHalf: bark strips, runs along V
SPLIT_U = (0.58, 0.95)         # LogHalf: split face
PLANK_U = (0.735, 0.865)       # LogPlankQuarter: clean plank face
GRAIN = (0.43, 1 - 150 / 512, 0.118)   # LogPlankQuarter: end grain half disc (flat side up)

rng = random.Random(4207)
FLIPS = {}
MESHES = []   # (name, group, origin(Vector), {mat: (verts, norms, uvs, tris)})


class Builder:
    """Collects triangles per material with per-corner uv and smooth normals per (position, material) group."""
    def __init__(self): self.parts = {}

    def add(self, mat, verts, faces, uvs, smooth=True, away=None):
        # verts: list of Vector, faces: list of index tuples, uvs: per face list of (u,v) per corner
        # away: for open surfaces, f(face centre) -> the direction the visible side must face
        p = self.parts.setdefault(mat, [])
        p.append((verts, faces, uvs, smooth, away))


def finish(name, b, group=0, origin=Vector((0, 0, 0))):
    out = {}
    for mat, plist in b.parts.items():
        V, N, UV, T = [], [], [], []
        for verts, faces, uvs, smooth, away in plist:
            if away:
                nf, nu = [], []
                for f, u in zip(faces, uvs):
                    a = verts[f[0]]
                    n = Vector((0, 0, 0))
                    for i in range(1, len(f) - 1):
                        n += (verts[f[i]] - a).cross(verts[f[i + 1]] - a)
                    c = sum((verts[k] for k in f), Vector((0, 0, 0))) / len(f)
                    if n.dot(away(c)) < 0:
                        f, u = tuple(reversed(f)), list(reversed(u))
                    nf.append(f); nu.append(u)
                faces, uvs = nf, nu
            # Wind every part outward: a part whose signed volume is negative was built inside out.
            edges = {}
            for f in faces:
                for i in range(len(f)):
                    e = tuple(sorted((f[i], f[(i + 1) % len(f)])))
                    edges[e] = edges.get(e, 0) + 1
            closed = bool(edges) and all(c == 2 for c in edges.values())
            if closed:
                cen = sum(verts, Vector((0, 0, 0))) / len(verts)
                vol = 0.0
                for f in faces:
                    for i in range(1, len(f) - 1):
                        vol += (verts[f[0]] - cen).dot((verts[f[i]] - cen).cross(verts[f[i + 1]] - cen))
                if vol < 0:
                    FLIPS[name] = FLIPS.get(name, 0) + 1
                    faces = [tuple(reversed(f)) for f in faces]
                    uvs = [list(reversed(u)) for u in uvs]
            # vertex normals (area weighted) for smooth parts
            vn = [Vector((0, 0, 0)) for _ in verts]
            fn = []
            for f in faces:
                a, c = verts[f[0]], verts[f[1]]
                n = Vector((0, 0, 0))
                for i in range(1, len(f) - 1):
                    n += (verts[f[i]] - a).cross(verts[f[i + 1]] - a)
                fn.append(n.normalized() if n.length > 1e-9 else Vector((0, 0, 1)))
                for i in f: vn[i] += n
            for fi, f in enumerate(faces):
                base = len(V)
                for ci, vi in enumerate(f):
                    V.append(verts[vi] - origin)
                    N.append((vn[vi].normalized() if smooth and vn[vi].length > 1e-9 else fn[fi]))
                    UV.append(uvs[fi][ci])
                for i in range(1, len(f) - 1):
                    T.append((base, base + i, base + i + 1))
        out[mat] = (V, N, UV, T)
    MESHES.append((name, group, origin, out))


# ---------------------------------------------------------------- primitives
def tube(b, mat, path, radius, segs=10, uv=None, cap=None, wobble=0.0, seed=0, twist=0.0):
    """Generalised cylinder along a polyline. radius: float or callable(t). uv: 'bark' | 'plank' | 'rope'."""
    n = len(path)
    L = [0.0]
    for i in range(1, n): L.append(L[-1] + (path[i] - path[i - 1]).length)
    verts, faces, uvs = [], [], []
    prev = None
    for i, p in enumerate(path):
        t = path[min(i + 1, n - 1)] - path[max(i - 1, 0)]
        t.normalize()
        if prev is None:
            up = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
            x = t.cross(up).normalized()
        else:
            x = (prev - t * prev.dot(t)).normalized()
        y = t.cross(x)
        prev = x
        r = radius(L[i] / L[-1]) if callable(radius) else radius
        for s in range(segs):
            a = 2 * math.pi * s / segs + twist * L[i]
            w = 1 + wobble * noise.noise(Vector((math.cos(a) * 1.7, math.sin(a) * 1.7, L[i] * 2.3 + seed)))
            verts.append(p + (x * math.cos(a) + y * math.sin(a)) * r * w)
    def ring_uv(s, i):
        f = s / segs
        if uv == 'bark': return (BARK_U[0] + (BARK_U[1] - BARK_U[0]) * f, L[i] / 3.2 + seed * 0.37)
        if uv == 'plank': return (PLANK_U[0] + (PLANK_U[1] - PLANK_U[0]) * f, L[i] / 1.4 + seed * 0.37)
        if uv == 'rope': return (f, L[i] / 0.55)
        return (f, L[i])
    for i in range(n - 1):
        for s in range(segs):
            s2 = (s + 1) % segs
            a, b2, c, d = i * segs + s, i * segs + s2, (i + 1) * segs + s2, (i + 1) * segs + s
            faces.append((a, b2, c, d))
            uvs.append([ring_uv(s, i), ring_uv(s + 1, i), ring_uv(s + 1, i + 1), ring_uv(s, i + 1)])
    b.add(mat, verts, faces, uvs)
    if cap:
        for end in (0, n - 1):
            ring = list(range(end * segs, end * segs + segs))
            c = sum((verts[k] for k in ring), Vector()) / segs
            cv = verts + [c]
            ci = len(verts)
            fs, us = [], []
            for s in range(segs):
                k1, k2 = ring[s], ring[(s + 1) % segs]
                f = (ci, k2, k1) if end == 0 else (ci, k1, k2)
                fs.append(f)
                us.append([grain_uv(cv[k] - c, radius(0 if end == 0 else 1) if callable(radius) else radius, path, end) for k in f])
            b.add(cap, cv, fs, us, smooth=False)
    return verts


def grain_uv(d, r, path, end):
    t = (path[-1] - path[0]).normalized()
    up = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
    x = t.cross(up).normalized(); y = t.cross(x)
    a, b = d.dot(x) / max(r, 1e-6), d.dot(y) / max(r, 1e-6)
    return (GRAIN[0] + a * GRAIN[2] * 0.9, GRAIN[1] - abs(b) * GRAIN[2] * 0.9)


def box(b, mat, center, size, rot=Matrix.Identity(3), uvmode='plank', seed=0, chamfer=0.006):
    """Board: a box with lightly chamfered long edges; uv runs along the longest axis."""
    hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
    # 8 corners plus chamfer by insetting the top/bottom faces a little
    c = chamfer
    pts = []
    for z, inset in ((-hz, c), (-hz + c, 0), (hz - c, 0), (hz, c)):
        for x, y in ((-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)):
            pts.append(Vector((x if abs(x) < hx else math.copysign(hx, x), y - math.copysign(inset, y), z)))
    j = lambda v: rot @ (v + Vector((rng.uniform(-1, 1) * 0.002, 0, 0))) + center
    verts = [j(p) for p in pts]
    faces, uvs = [], []
    def puv(p):
        long = max(size)
        s = 1 / 1.4
        if uvmode == 'plank':
            return (PLANK_U[0] + (p.y / size[1] + 0.5) * (PLANK_U[1] - PLANK_U[0]) * min(1, size[1] / 0.25), p.x * s + seed * 0.29)
        return (p.x, p.y)
    rings = [[i * 4 + k for k in range(4)] for i in range(4)]
    for i in range(3):
        for k in range(4):
            k2 = (k + 1) % 4
            faces.append((rings[i][k], rings[i][k2], rings[i + 1][k2], rings[i + 1][k]))
    for r, flip in ((rings[0], True), (rings[3], False)):
        faces.append(tuple(reversed(r)) if flip else tuple(r))
    # Each face takes the plank face of the atlas at its true size, projected along its own normal, so no side is
    # smeared: long faces run the grain along the board, the board ends get a short patch of the same wood.
    w = PLANK_U[1] - PLANK_U[0]
    def across(t, size): return PLANK_U[0] + 0.004 + (t / max(size, 1e-6) + 0.5) * (w - 0.008) * min(1, size / 0.2)
    for f in faces:
        a0 = pts[f[0]]
        n = (pts[f[1]] - a0).cross(pts[f[2]] - a0)
        ax = max(range(3), key=lambda i: abs(n[i]))
        cu = []
        for v in f:
            q = pts[v]
            if ax == 0:   cu.append((across(q.y, size[1]), 0.3 + q.z / 1.4 + seed * 0.29))
            elif ax == 1: cu.append((across(q.z, size[2]), q.x / 1.4 + seed * 0.29))
            else:         cu.append((across(q.y, size[1]), q.x / 1.4 + seed * 0.29))
        uvs.append(cu)
    b.add(mat, verts, faces, uvs, smooth=False)


def stone(b, center, L, H, D, tangent, curve_r, seed, island, cuts=4):
    """One dry-stone block: a noisy rounded box, bedded flat top and bottom, bent to the ring. ~250 tris."""
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=2)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=cuts, use_grid_fill=True)
    bm.verts.ensure_lookup_table()
    tx = tangent.normalized(); up = Vector((0, 0, 1)); rad = up.cross(tx).normalized() * -1  # outward
    off = Vector((seed * 3.1, seed * 1.7, seed * 0.9))
    verts = []
    r2 = random.Random(int(seed * 1000))
    blows = []
    for _ in range(6):
        n = Vector((r2.uniform(-1, 1), r2.uniform(-1, 1), r2.uniform(-0.6, 0.6))).normalized()
        blows.append((n, r2.uniform(0.62, 0.85)))
    for v in bm.verts:
        p = v.co.copy()
        s = p.normalized()
        q = p * 0.55 + s * 0.45 * 1.3                       # rounded box, firm edges
        q.z = max(-0.9, min(0.9, q.z * 1.08))                # flat beds
        n1 = noise.noise(q * 0.9 + off) * 0.16 + noise.noise(q * 2.3 + off) * 0.07 + noise.noise(q * 5.5 + off) * 0.025
        q.x += noise.noise(q * 0.7 + off * 1.3) * 0.12        # lopsided ends
        for n, d in blows:                                    # split faces: the stone was dressed with a few blows
            k = q.dot(n)
            if k > d: q -= n * (k - d) * 0.85
        q *= 1 + n1
        lx, lz, ly = q.x * L / 2, q.z * H / 2, q.y * D / 2
        # bend along the ring so faces follow the circle
        bend = -(lx * lx) / (2 * curve_r)
        w = center + tx * lx + up * lz + rad * (ly + bend)
        verts.append(w)
    faces = [tuple(v.index for v in f.verts) for f in bm.faces]
    pts = [v.co.copy() for v in bm.verts]
    bm.free()
    iu, iv, ir = island
    uvs = []
    S = max(L, H, D) / 2
    for f in faces:
        # box projection at true size: each cube side maps its own two axes, so no face is smeared
        fc = sum((pts[k] for k in f), Vector((0, 0, 0))) / len(f)
        ax = max(range(3), key=lambda i: abs(fc[i]))
        cu = []
        for k in f:
            p = pts[k]; x, y, z = p.x * L / 2 / S, p.y * D / 2 / S, p.z * H / 2 / S
            a, c = ((y, z) if ax == 0 else (x, z) if ax == 1 else (x, y))
            cu.append((iu + a * ir * 0.85, iv + c * ir * 0.85))
        uvs.append(cu)
    b.add(M_ROCK, verts, faces, uvs)


# ---------------------------------------------------------------- stone wall (tier 2)
WALL_R = 0.97          # centre line of the wall
COURSE_H = 0.235
COURSES = [(-0.17, 0.30), (0.05, 0.32), (0.29, 0.31), (0.52, 0.30)]   # (base z, depth)

def stone_wall():
    stones = []
    for ci, (z0, depth) in enumerate(COURSES):
        circ = 2 * math.pi * WALL_R
        lens = []
        tot = 0
        while tot < circ - 0.3:
            l = rng.uniform(0.34, 0.6); lens.append(l); tot += l + 0.03
        k = (circ - 0.03 * len(lens)) / sum(lens)
        lens = [l * k for l in lens]
        a = rng.uniform(0, 2 * math.pi) if ci == 0 else start + (lens[0] / WALL_R) * 0.5
        start = a
        for i, l in enumerate(lens):
            mid = a + (l / 2) / WALL_R
            h = COURSE_H * rng.uniform(0.78, 1.12)
            d = depth * rng.uniform(0.9, 1.1)
            rr = WALL_R + rng.uniform(-0.02, 0.02) - (0.02 if ci == len(COURSES) - 1 else 0)
            c = Vector((math.cos(mid) * rr, math.sin(mid) * rr, z0 + h / 2 + rng.uniform(-0.01, 0.01)))
            tan = Vector((-math.sin(mid), math.cos(mid), 0))
            stones.append((ci, mid, c, l, h, d, tan))
            a += (l + 0.03) / WALL_R
    # 10 add-stone groups: bottom course first, round the ring
    order = sorted(range(len(stones)), key=lambda i: (stones[i][0], stones[i][1] % (2 * math.pi)))
    groups = [Builder() for _ in range(10)]
    centres = [[] for _ in range(10)]
    for n, i in enumerate(order):
        ci, mid, c, l, h, d, tan = stones[i]
        grp = min(9, n * 10 // len(stones))
        isl = ISLANDS[rng.randrange(len(ISLANDS))]
        stone(groups[grp], c, l, h, d, tan, WALL_R, seed=i * 1.37, island=isl)
        # chinking: small stones driven into the joints, so the gaps show stone, not daylight or the water
        z0 = COURSES[ci][0]
        ja = mid + (l / 2 + 0.015) / WALL_R
        jt = Vector((-math.sin(ja), math.cos(ja), 0))
        jc = Vector((math.cos(ja) * (WALL_R - 0.01), math.sin(ja) * (WALL_R - 0.01), z0 + h * rng.uniform(0.35, 0.6)))
        stone(groups[grp], jc, 0.13, h * 0.55, d * 0.8, jt, WALL_R, seed=i * 2.71 + 0.5, island=isl, cuts=2)
        if ci < len(COURSES) - 1:
            sc = Vector((math.cos(mid) * (WALL_R - 0.01), math.sin(mid) * (WALL_R - 0.01), z0 + COURSE_H + 0.005))
            stone(groups[grp], sc, l * 0.55, 0.075, d * 0.75, tan, WALL_R, seed=i * 3.13 + 0.7, island=isl, cuts=2)
        centres[grp].append(c)
    # one mesh per add-stone step, its origin at the middle of its stones (the drop animation moves it from above)
    for g in range(10):
        finish('wall_%d' % g, groups[g], group=g, origin=sum(centres[g], Vector()) / len(centres[g]))
    print('wall stones', len(stones))


# ---------------------------------------------------------------- windlass (tier 3)
POST_X = 1.27
AXLE_Z = 1.12
ROOF_RIDGE = 2.12

def windlass():
    for sx in (-1, 1):
        b = Builder()
        x = POST_X * sx
        base = Vector((x, 0, -0.35))
        top = Vector((x + rng.uniform(-0.01, 0.01), rng.uniform(-0.01, 0.01), ROOF_RIDGE - 0.06))
        path = [base.lerp(top, t / 8) for t in range(9)]
        tube(b, M_BARK, path, lambda t: 0.095 - 0.015 * t, segs=12, uv='bark', cap=M_WOOD, wobble=0.06, seed=sx + 3)
        # brace: a short diagonal strut from the post to the ground on the outside
        bp = [Vector((x + sx * 0.55, 0, -0.1)).lerp(Vector((x + sx * 0.06, 0, 0.75)), t / 4) for t in range(5)]
        tube(b, M_BARK, bp, 0.045, segs=8, uv='bark', cap=M_WOOD, wobble=0.08, seed=sx + 7)
        finish('post_' + ('a' if sx < 0 else 'b'), b)
    # ridge beam on the post tops, eave beams, rafters
    b = Builder()
    ridge = [Vector((-POST_X - 0.25, 0, ROOF_RIDGE)).lerp(Vector((POST_X + 0.25, 0, ROOF_RIDGE)), t / 6) for t in range(7)]
    tube(b, M_BARK, ridge, 0.07, segs=10, uv='bark', cap=M_WOOD, wobble=0.05, seed=11)
    finish('ridge', b)
    EAVE_Y, EAVE_Z = 0.98, 1.62
    for sy in (-1, 1):
        b = Builder()
        for sx in (-1, 1):
            x = POST_X * sx
            rp = [Vector((x, 0, ROOF_RIDGE + 0.04)).lerp(Vector((x, sy * (EAVE_Y + 0.08), EAVE_Z - 0.05)), t / 4) for t in range(5)]
            tube(b, M_BARK, rp, 0.045, segs=8, uv='bark', cap=M_WOOD, wobble=0.06, seed=sx * 2 + sy)
        ep = [Vector((-POST_X - 0.2, sy * EAVE_Y, EAVE_Z)).lerp(Vector((POST_X + 0.2, sy * EAVE_Y, EAVE_Z)), t / 6) for t in range(7)]
        tube(b, M_BARK, ep, 0.045, segs=8, uv='bark', cap=M_WOOD, wobble=0.05, seed=13 + sy)
        finish('frame_' + ('a' if sy < 0 else 'b'), b)
    b = Builder()
    # shingle boards: three overlapping courses each side, staggered, laid down the slope
    run = math.hypot(EAVE_Y + 0.18, ROOF_RIDGE - EAVE_Z + 0.04)
    for sy in (-1, 1):
        d = Vector((0, sy * (EAVE_Y + 0.18), -(ROOF_RIDGE - EAVE_Z + 0.04))).normalized()   # down the slope
        xa = Vector((1, 0, 0))
        nrm = xa.cross(d) if xa.cross(d).z > 0 else d.cross(xa)
        rot = Matrix((d, xa, nrm)).transposed()          # box x -> down slope, y -> along ridge, z -> roof normal
        top = Vector((0, sy * 0.02, ROOF_RIDGE + 0.1))
        for row in range(3):
            length = 0.48
            along = 0.02 + row * (run - 0.1) / 3 + length / 2
            n = 12
            w = 2 * (POST_X + 0.3) / n
            for k in range(n + (row % 2)):
                x = -(POST_X + 0.3) + w * (k + 0.5 - (0.5 if row % 2 else 0))
                x = max(-(POST_X + 0.3) + w * 0.25, min(POST_X + 0.3 - w * 0.25, x))
                ww = w * (0.55 if row % 2 and k in (0, n) else 1.04)
                c = top + d * along + nrm * (0.03 - row * 0.016) + xa * x
                jitter = Matrix.Rotation(rng.uniform(-0.03, 0.03), 3, nrm)
                box(b, M_WOOD, c, (length + rng.uniform(-0.03, 0.03), ww, 0.022), jitter @ rot, seed=k + row * 7 + sy)
    finish('shingles', b)

    # axle with rope drum and crank: rotates around X at (0, 0, AXLE_Z)
    a = Builder()
    pivot = Vector((0, 0, AXLE_Z))
    ap = [Vector((-POST_X - 0.16, 0, AXLE_Z)).lerp(Vector((POST_X + 0.16, 0, AXLE_Z)), t / 10) for t in range(11)]
    tube(a, M_WOOD, ap, 0.075, segs=12, uv='plank', cap=M_WOOD, wobble=0.03, seed=21)
    # rope coil: 9 turns
    hp = []
    turns, steps = 9, 9 * 16
    for i in range(steps + 1):
        t = i / steps
        ang = turns * 2 * math.pi * t
        x = -0.17 + 0.34 * t
        r = 0.075 + 0.014 + 0.012 * math.sin(t * math.pi)   # rope sits proud of the axle, thicker mid-coil
        hp.append(Vector((x, math.cos(ang) * r, AXLE_Z + math.sin(ang) * r)))
    tube(a, M_ROPE, hp, 0.012, segs=6, uv='rope')
    # crank: arm and handle on +x
    cx = POST_X + 0.12
    arm = [Vector((cx, 0, AXLE_Z)).lerp(Vector((cx, 0, AXLE_Z - 0.34)), t / 3) for t in range(4)]
    tube(a, M_WOOD, arm, 0.035, segs=8, uv='plank', cap=M_WOOD, seed=23)
    hd = [Vector((cx, 0, AXLE_Z - 0.34)).lerp(Vector((cx + 0.24, 0, AXLE_Z - 0.34)), t / 3) for t in range(4)]
    tube(a, M_WOOD, hd, 0.026, segs=8, uv='plank', cap=M_WOOD, seed=24)
    # pegs through the posts keep the axle in place
    for sx in (-1, 1):
        pg = [Vector((sx * (POST_X - 0.13), 0, AXLE_Z + 0.09)).lerp(Vector((sx * (POST_X - 0.13), 0, AXLE_Z - 0.09)), t) for t in (0, 1)]
        tube(a, M_WOOD, pg, 0.014, segs=6, uv='plank', seed=25 + sx)
    finish('windlass_axle', a, origin=pivot)

    # hanging rope: 1 m long, origin at the top, hangs down -z; C# scales z by the length
    r = Builder()
    rp = [Vector((0, 0.09, 0)).lerp(Vector((0, 0.09, -1)), t / 6) for t in range(7)]
    tube(r, M_ROPE, rp, 0.012, segs=6, uv='rope')
    finish('rope_line', r)


# ---------------------------------------------------------------- bucket
def bucket():
    b = Builder()
    n = 14
    R0, R1, H = 0.13, 0.155, 0.27
    gap = 0.004
    for i in range(n):
        a0 = 2 * math.pi * i / n + gap
        a1 = 2 * math.pi * (i + 1) / n - gap
        am = (a0 + a1) / 2
        verts, faces, uvs = [], [], []
        th = 0.018
        for (r, z) in ((R0, 0), (R1, H + rng.uniform(-0.006, 0.006))):
            for (rr) in (r, r - th):
                for a in (a0, am, a1):
                    verts.append(Vector((math.cos(a) * rr, math.sin(a) * rr, z)))
        # indices: ring b(z0): outer 0..2, inner 3..5; top: outer 6..8, inner 9..11
        def q(a, b2, c, d): faces.append((a, b2, c, d))
        q(0, 1, 7, 6); q(1, 2, 8, 7)              # outer
        q(4, 3, 9, 10); q(5, 4, 10, 11)           # inner
        q(6, 7, 10, 9); q(7, 8, 11, 10)           # top rim
        q(0, 6, 9, 3); q(2, 5, 11, 8)             # edges
        u0 = PLANK_U[0] + (i % 4) * 0.03
        for f in faces:
            uvs.append([(u0 + (k % 3) * 0.012 + (0.008 if (k % 6) >= 3 else 0), verts[k].z / 1.4 + i * 0.17) for k in f])
        b.add(M_WOOD, verts, faces, uvs, smooth=False)
    # bottom disc
    bv = [Vector((0, 0, 0.02))] + [Vector((math.cos(2 * math.pi * i / 16) * (R0 - 0.01), math.sin(2 * math.pi * i / 16) * (R0 - 0.01), 0.02)) for i in range(16)]
    bf = [(0, i + 1, (i + 1) % 16 + 1) for i in range(16)]
    b.add(M_WOOD, bv, bf, [[(PLANK_U[0] + 0.06 + bv[k].x * 0.4, 0.5 + bv[k].y * 0.4) for k in f] for f in bf], smooth=False)
    # two rope hoops
    for z in (0.05, H - 0.05):
        r = R0 + (R1 - R0) * z / H + 0.008
        hp = [Vector((math.cos(2 * math.pi * i / 28) * r, math.sin(2 * math.pi * i / 28) * r, z)) for i in range(29)]
        tube(b, M_ROPE, hp, 0.009, segs=5, uv='rope')
    # bail: rope arc over the top, its apex is the hang point
    bp = []
    for i in range(17):
        t = i / 16
        a = math.pi * t
        bp.append(Vector((math.cos(a) * (R1 + 0.005), 0, H - 0.02 + math.sin(a) * 0.17)))
    tube(b, M_ROPE, bp, 0.01, segs=5, uv='rope')
    finish('bucket', b, origin=Vector((0, 0, H - 0.02 + 0.17)))


# ---------------------------------------------------------------- trough
def trough():
    """A log split lengthwise and hollowed with an adze: bark outside, hewn bowl inside, solid ends."""
    b = Builder()
    L, R, T, E = 1.75, 0.29, 0.075, 0.11     # length, radius, wall, solid end thickness
    segs = 16
    zc = R * 0.9                              # log axis height (the bottom is flattened into the ground a little)
    RIM = zc + 0.05                           # split face height (a bit above the axis: more than half a log)
    ra = math.asin(0.05 / R)                  # angle where the outer circle meets the split face
    ri = R - T
    rai = math.asin(min(0.99, 0.05 / ri))
    def arc(r, a0):
        return [(math.cos(math.pi - a0 + (math.pi + 2 * a0) * s / segs) * r, zc + math.sin(math.pi - a0 + (math.pi + 2 * a0) * s / segs) * r) for s in range(segs + 1)]
    outer = arc(R, ra)                        # from the left rim, under, to the right rim
    inner = arc(ri, rai)
    nx = 10
    def bow(x): return 0.015 * math.sin(math.pi * (x / L + 0.5))     # slight bend of a real log
    def wob(x, y, z, k):
        f = 1 + 0.035 * noise.noise(Vector((x * 1.7, y * 2.1 + k, z * 2.3)))
        return Vector((x, y * f + bow(x), (z - zc) * f + zc))
    xs = [-L / 2 + L * i / nx for i in range(nx + 1)]
    no = segs + 1
    ov = [wob(x, y, z, 1) for x in xs for (y, z) in outer]
    f, u = [], []
    for i in range(nx):
        for s in range(segs):
            q = (i * no + s, (i + 1) * no + s, (i + 1) * no + s + 1, i * no + s + 1)
            f.append(q); u.append([(BARK_U[0] + (k % no) / segs * (BARK_U[1] - BARK_U[0]), ov[k].x / 3.2 + 0.3) for k in q])
    b.add(M_BARK, ov, f, u, away=lambda c: Vector((0, c.y, c.z - zc)))
    # hewn bowl: shorter than the log by the solid ends
    xi = [-L / 2 + E + (L - 2 * E) * i / nx for i in range(nx + 1)]
    iv = [wob(x, y, z, 2) for x in xi for (y, z) in inner]
    f, u = [], []
    for i in range(nx):
        for s in range(segs):
            q = (i * no + s, i * no + s + 1, (i + 1) * no + s + 1, (i + 1) * no + s)
            f.append(q); u.append([(SPLIT_U[0] + (k % no) / segs * (SPLIT_U[1] - SPLIT_U[0]), iv[k].x / 1.8) for k in q])
    b.add(M_BARK, iv, f, u, away=lambda c: Vector((0, -c.y, zc - c.z)))
    # split faces along both rims: from the outer edge to the bowl edge
    for si in (0, segs):
        rv = []
        for i in range(nx + 1):
            rv.append(ov[i * no + si])
        for i in range(nx + 1):
            rv.append(iv[i * no + si])
        # outer edge spans the full length, the bowl edge is inset: connect as a strip
        f, u = [], []
        for i in range(nx):
            q = (i, i + 1, nx + 1 + i + 1, nx + 1 + i)
            if si == segs: q = tuple(reversed(q))
            f.append(q); u.append([(SPLIT_U[0] + 0.02 + (0.06 if k > nx else 0), rv[k].x / 1.8) for k in q])
        b.add(M_BARK, rv, f, u, smooth=False, away=lambda c: Vector((0, 0, 1)))
    # solid ends: outer end face (end grain, the whole split-log section) and the inner face of the bowl end
    for e, sx in ((0, -1), (nx, 1)):
        x = xs[e]
        ring = [ov[e * no + s] for s in range(no)]
        c = Vector((x, bow(x), zc - 0.02))
        cv = ring + [c]
        f, u = [], []
        for s in range(segs):
            q = (no, s, s + 1) if sx > 0 else (no, s + 1, s)
            f.append(q)
            u.append([(GRAIN[0] + (cv[k].y - bow(x)) / R * GRAIN[2] * 0.92, GRAIN[1] - max(0, zc - cv[k].z) / R * GRAIN[2] * 0.92) for k in q])
        q = (0, segs, no) if sx > 0 else (segs, 0, no)          # the flat strip under the rim chord
        f.append(q); u.append([(GRAIN[0], GRAIN[1])] * 3)
        b.add(M_WOOD, cv, f, u, smooth=False, away=lambda c, sx=sx: Vector((sx, 0, 0)))
        # end of the bowl: the hewn face that closes it, plus the end-top split face joining to the outer end
        ie = (0 if e == 0 else nx)
        ring_i = [iv[ie * no + s] for s in range(no)]
        top_c = Vector((xi[ie], bow(xi[ie]), RIM))
        cv = ring_i + [top_c]
        f, u = [], []
        for s in range(segs):
            q = (no, s + 1, s) if sx > 0 else (no, s, s + 1)
            f.append(q); u.append([(SPLIT_U[0] + 0.15 + cv[k].y * 0.25, 0.2 + cv[k].z * 0.4) for k in q])
        b.add(M_BARK, cv, f, u, smooth=False, away=lambda c, sx=sx: Vector((-sx, 0, 0)))
        # top of the solid end: quad from the outer rim chord to the bowl end chord
        tv = [ov[e * no + 0], ov[e * no + segs], iv[ie * no + segs], iv[ie * no + 0]]
        q = (0, 1, 2, 3) if sx < 0 else (3, 2, 1, 0)
        b.add(M_BARK, tv, [q], [[(SPLIT_U[0] + 0.05 + (k % 2) * 0.1, tv[k].x / 1.8) for k in q]], smooth=False, away=lambda c: Vector((0, 0, 1)))
    # two chocks under it so it sits steady
    for x in (-L * 0.3, L * 0.3):
        box(b, M_WOOD, Vector((x, 0, 0.035)), (0.11, R * 2.2, 0.07), Matrix.Rotation(math.pi / 2, 3, 'Z'), seed=int(x * 10))
    finish('trough', b)
    print('trough: water top z', round(RIM - 0.04, 3), 'bowl bottom z', round(zc - ri, 3), 'inner r', round(ri, 3), 'inner length', L - 2 * E)


stone_wall()
windlass()
bucket()
trough()

# ---------------------------------------------------------------- export (Unity space: x -> -x, z -> y, y -> -z)
def U(v): return (-v.x, v.z, -v.y)
buf = bytearray(b'WWM1')
buf += struct.pack('<i', len(MESHES))
tris = 0
for name, group, origin, parts in MESHES:
    nb = name.encode(); buf += struct.pack('<i', len(nb)) + nb
    buf += struct.pack('<i', group) + struct.pack('<3f', *U(origin))
    buf += struct.pack('<i', len(parts))
    for mat, (V, N, UV, T) in parts.items():
        mb = mat.encode(); buf += struct.pack('<i', len(mb)) + mb
        buf += struct.pack('<i', len(V))
        for v in V: buf += struct.pack('<3f', *U(v))
        for n in N: buf += struct.pack('<3f', *U(n))
        for u in UV: buf += struct.pack('<2f', *u)
        buf += struct.pack('<i', len(T) * 3)
        for t in T: buf += struct.pack('<3i', t[0], t[2], t[1])
        tris += len(T)
open(OUT, 'wb').write(gzip.compress(bytes(buf)))
print('flipped parts', FLIPS)
print('exported', len(MESHES), 'meshes', tris, 'tris ->', OUT)

# ---------------------------------------------------------------- render preview
if RENDER:
    os.makedirs(RENDER, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mats = {}
    for m, f in TEX.items():
        mat = bpy.data.materials.new(m); mat.use_nodes = True
        bsdf = mat.node_tree.nodes['Principled BSDF']
        img = mat.node_tree.nodes.new('ShaderNodeTexImage'); img.image = bpy.data.images.load(os.path.join(HERE, 'tex', f))
        if m == M_ROPE:
            mp = mat.node_tree.nodes.new('ShaderNodeMapping'); tc = mat.node_tree.nodes.new('ShaderNodeTexCoord')
            mp.inputs['Scale'].default_value = (3.95, 2, 1)
            mat.node_tree.links.new(tc.outputs['UV'], mp.inputs['Vector']); mat.node_tree.links.new(mp.outputs['Vector'], img.inputs['Vector'])
        mat.node_tree.links.new(img.outputs['Color'], bsdf.inputs['Base Color'])
        bsdf.inputs['Roughness'].default_value = 0.85
        mats[m] = mat
    def place(name, offset, origin):
        for n, g, o, parts in MESHES:
            if not n.startswith(name): continue
            me = bpy.data.meshes.new(n)
            V, F, UVs, slots, LN = [], [], [], [], []
            for mi, (mat, (Vv, Nn, Uu, Tt)) in enumerate(parts.items()):
                base = len(V)
                V += [tuple(v + o) for v in Vv]
                for t in Tt: F.append((base + t[0], base + t[1], base + t[2])); slots.append(mi); UVs.append([Uu[t[0]], Uu[t[1]], Uu[t[2]]]); LN += [tuple(Nn[t[0]]), tuple(Nn[t[1]]), tuple(Nn[t[2]])]
            me.from_pydata(V, [], F)
            uvl = me.uv_layers.new()
            for pi, p in enumerate(me.polygons):
                p.material_index = slots[pi]; p.use_smooth = True
                for k, li in enumerate(p.loop_indices): uvl.data[li].uv = UVs[pi][k]
            me.normals_split_custom_set(LN)
            for mat in parts: me.materials.append(mats[mat])
            ob = bpy.data.objects.new(n, me); ob.location = offset; bpy.context.scene.collection.objects.link(ob)
    place('wall_', Vector((0, 0, 0)), None)
    for nm in ('post_', 'ridge', 'frame_', 'shingles'): place(nm, Vector((0, 0, 0)), None)
    place('windlass_axle', Vector((0, 0, 0)), None)
    place('bucket', Vector((0, 0, 0.62)), None)
    place('rope_line', Vector((0, 0, AXLE_Z)), None)
    place('trough', Vector((0, 2.0, 0)), None)
    # ground + water
    bpy.ops.mesh.primitive_plane_add(size=12, location=(0, 0, 0.0))
    g = bpy.context.object; gm = bpy.data.materials.new('ground'); gm.use_nodes = True
    gm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.13, 0.11, 0.07, 1); g.data.materials.append(gm)
    bpy.ops.mesh.primitive_cylinder_add(radius=0.82, depth=0.02, location=(0, 0, 0.2))
    w = bpy.context.object; wm = bpy.data.materials.new('water'); wm.use_nodes = True
    p = wm.node_tree.nodes['Principled BSDF']; p.inputs['Base Color'].default_value = (0.02, 0.05, 0.06, 1); p.inputs['Roughness'].default_value = 0.05
    w.data.materials.append(wm)
    sun = bpy.data.lights.new('sun', 'SUN'); sun.energy = 4; so = bpy.data.objects.new('sun', sun)
    so.rotation_euler = (math.radians(50), 0, math.radians(35)); bpy.context.scene.collection.objects.link(so)
    world = bpy.data.worlds.new('w'); bpy.context.scene.world = world; world.use_nodes = True
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (0.5, 0.6, 0.7, 1); world.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.6
    sc = bpy.context.scene
    sc.render.engine = 'CYCLES'; sc.cycles.samples = 48; sc.cycles.device = 'CPU'
    sc.render.resolution_x, sc.render.resolution_y = 960, 720
    cam = bpy.data.cameras.new('cam'); co = bpy.data.objects.new('cam', cam); sc.collection.objects.link(co); sc.camera = co
    cam.lens = 35
    def shot(name, loc, target):
        co.location = loc
        d = Vector(target) - Vector(loc); co.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()
        sc.render.filepath = os.path.join(RENDER, name + '.png'); bpy.ops.render.render(write_still=True)
    shot('a_front', (4.2, -4.6, 2.6), (0, 0.4, 0.9))
    shot('b_close', (1.6, -2.0, 1.4), (0, 0, 0.55))
    shot('c_trough', (1.8, 3.4, 1.1), (0, 2.0, 0.15))
    shot('d_side', (-3.6, -1.2, 1.5), (0, 0, 1.0))
