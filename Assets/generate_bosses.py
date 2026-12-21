import json
import math
import struct
from pathlib import Path

ROOT = Path(__file__).resolve().parent

PALETTE = [
    (93, 113, 127),   # 0: Primary Armor (recolored by ShipMesh.LoadGlb)
    (43, 55, 66),     # 1: Dark Armor
    (255, 115, 42),   # 2: Accent / Trim / Energy Conduits
    (112, 220, 247),  # 3: Glowing Core / Bridge Visor
]

vertices = []
indices = []


def add_vertex(pos, norm, mat):
    x, y, z = pos
    nx, ny, nz = norm
    ln = math.sqrt(nx * nx + ny * ny + nz * nz)
    if ln < 1e-8:
        nx, ny, nz = 0.0, 1.0, 0.0
    else:
        nx, ny, nz = nx / ln, ny / ln, nz / ln
    anx, any_, anz = abs(nx), abs(ny), abs(nz)
    if any_ >= anx and any_ >= anz:
        uv = ((x + 10.0) / 16.0, (z + 10.0) / 16.0)
    elif anx >= anz:
        uv = ((z + 10.0) / 16.0, (y + 10.0) / 16.0)
    else:
        uv = ((x + 10.0) / 16.0, (y + 10.0) / 16.0)
    vertices.append([pos, (nx, ny, nz), PALETTE[mat], uv, mat])
    return len(vertices) - 1


def tri(a, b, c, mat):
    ux, uy, uz = b[0] - a[0], b[1] - a[1], b[2] - a[2]
    vx, vy, vz = c[0] - a[0], c[1] - a[1], c[2] - a[2]
    n = (uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx)
    ia = add_vertex(a, n, mat)
    ib = add_vertex(b, n, mat)
    ic = add_vertex(c, n, mat)
    indices.extend((ia, ib, ic))


def quad(a, b, c, d, mat):
    tri(a, b, c, mat)
    tri(a, c, d, mat)


def smooth_vertex_normals():
    """Smooth normals across vertices sharing the same position & material so hulls look sleek and organic."""
    accum = {}
    for v in vertices:
        px, py, pz = v[0]
        key = (round(px, 3), round(py, 3), round(pz, 3), v[4])
        nx, ny, nz = v[1]
        if key in accum:
            ax, ay, az = accum[key]
            accum[key] = (ax + nx, ay + ny, az + nz)
        else:
            accum[key] = (nx, ny, nz)
    for v in vertices:
        px, py, pz = v[0]
        key = (round(px, 3), round(py, 3), round(pz, 3), v[4])
        nx, ny, nz = accum[key]
        ln = math.sqrt(nx * nx + ny * ny + nz * nz)
        if ln > 1e-6:
            v[1] = (nx / ln, ny / ln, nz / ln)


def catmull_rom_sections(ctrl, subdivs=3):
    out = []
    n = len(ctrl)
    for i in range(n - 1):
        p0 = ctrl[max(0, i - 1)]
        p1 = ctrl[i]
        p2 = ctrl[i + 1]
        p3 = ctrl[min(n - 1, i + 2)]
        for s in range(subdivs):
            t = s / subdivs
            t2, t3 = t * t, t * t * t
            row = tuple(
                0.5 * (
                    2 * p1[k]
                    + (-p0[k] + p2[k]) * t
                    + (2 * p0[k] - 5 * p1[k] + 4 * p2[k] - p3[k]) * t2
                    + (-p0[k] + 3 * p1[k] - 3 * p2[k] + p3[k]) * t3
                )
                for k in range(len(p1))
            )
            out.append(row)
    out.append(ctrl[-1])
    return out


def add_sculpted_loft(ctrl_sections, sides=28, mat=0, belly_mat=None, subdivs=3, super_exp=1.0):
    """Smooth sculpted fuselage/nacelle loft. Sections: (cx, cy, cz, rx, ry)."""
    sections = catmull_rom_sections(ctrl_sections, subdivs) if subdivs > 1 else ctrl_sections
    rings = []
    for cx, cy, cz, rx, ry in sections:
        rx = max(0.02, rx)
        ry = max(0.02, ry)
        ring = []
        for s in range(sides):
            a = math.tau * s / sides
            ca, sa = math.cos(a), math.sin(a)
            if super_exp != 1.0:
                ca = math.copysign(abs(ca) ** super_exp, ca)
                sa = math.copysign(abs(sa) ** super_exp, sa)
            ring.append((cx + ca * rx, cy + sa * ry, cz))
        rings.append(ring)
    for r in range(len(rings) - 1):
        for s in range(sides):
            ns = (s + 1) % sides
            m = belly_mat if (belly_mat is not None and s >= sides // 2) else mat
            quad(rings[r][s], rings[r][ns], rings[r + 1][ns], rings[r + 1][s], m)
    # Caps
    cx0, cy0, cz0, _, _ = sections[0]
    cx1, cy1, cz1, _, _ = sections[-1]
    for s in range(sides):
        ns = (s + 1) % sides
        tri((cx0, cy0, cz0), rings[0][ns], rings[0][s], mat)
        tri((cx1, cy1, cz1), rings[-1][s], rings[-1][ns], mat)


def add_dome(cx, cy, cz, rx, ry, rz, mat=3, lon=24, lat=12):
    grid = []
    for j in range(lat + 1):
        phi = -math.pi * 0.5 + math.pi * j / lat
        cp, sp = math.cos(phi), math.sin(phi)
        ring = []
        for i in range(lon):
            th = math.tau * i / lon
            ring.append((cx + cp * math.cos(th) * rx, cy + sp * ry, cz + cp * math.sin(th) * rz))
        grid.append(ring)
    for j in range(lat):
        for i in range(lon):
            ni = (i + 1) % lon
            quad(grid[j][i], grid[j][ni], grid[j + 1][ni], grid[j + 1][i], mat)


def add_ring_torus(cx, cy, cz, major_r, minor_rx, minor_ry, major_segs=48, minor_segs=14, mat=0, mat_inner=None):
    grid = []
    for i in range(major_segs):
        a = math.tau * i / major_segs
        ca, sa = math.cos(a), math.sin(a)
        ring = []
        for j in range(minor_segs):
            b = math.tau * j / minor_segs
            cb, sb = math.cos(b), math.sin(b)
            rad = major_r + cb * minor_rx
            ring.append((cx + ca * rad, cy + sb * minor_ry, cz + sa * rad))
        grid.append(ring)
    for i in range(major_segs):
        ni = (i + 1) % major_segs
        for j in range(minor_segs):
            nj = (j + 1) % minor_segs
            m = mat_inner if (mat_inner is not None and (minor_segs // 4 < j < 3 * minor_segs // 4)) else mat
            quad(grid[i][j], grid[ni][j], grid[ni][nj], grid[i][nj], m)


def add_airfoil_wing(side, stations, mat_top=0, mat_bot=1):
    """Curved NACA-like airfoil wing with smooth rounded leading edge & sharp trailing edge."""
    # Chord fractions around airfoil loop (trailing -> top -> leading -> bottom -> trailing)
    profile = [
        (1.00, 0.00), (0.76, 0.34), (0.48, 0.50), (0.22, 0.44), (0.06, 0.26),
        (0.00, 0.00),
        (0.06, -0.20), (0.24, -0.34), (0.52, -0.36), (0.78, -0.22),
    ]
    pcount = len(profile)
    rings = []
    for x, y, zl, zt, thick in stations:
        sx = side * x
        ring = []
        for u, v in profile:
            z = zl + (zt - zl) * u
            ring.append((sx, y + v * thick, z))
        rings.append(ring)
    for i in range(len(rings) - 1):
        for p in range(pcount):
            np = (p + 1) % pcount
            m = mat_top if p < pcount // 2 else mat_bot
            if side > 0:
                quad(rings[i][p], rings[i + 1][p], rings[i + 1][np], rings[i][np], m)
            else:
                quad(rings[i][p], rings[i][np], rings[i + 1][np], rings[i + 1][p], m)
    # Rounded tip cap
    tip = rings[-1]
    cx = sum(pt[0] for pt in tip) / pcount
    cy = sum(pt[1] for pt in tip) / pcount
    cz = sum(pt[2] for pt in tip) / pcount
    for p in range(pcount):
        np = (p + 1) % pcount
        if side > 0:
            tri((cx, cy, cz), tip[p], tip[np], mat_top)
        else:
            tri((cx, cy, cz), tip[np], tip[p], mat_top)


def add_engine_pod(cx, cy, z_back, z_front, r_max, mat_body=1, mat_rim=2, mat_core=3):
    add_sculpted_loft([
        (cx, cy, z_back, r_max * 0.78, r_max * 0.78),
        (cx, cy, z_back + (z_front - z_back) * 0.22, r_max, r_max),
        (cx, cy, z_back + (z_front - z_back) * 0.78, r_max * 0.94, r_max * 0.94),
        (cx, cy, z_front, r_max * 0.45, r_max * 0.45),
    ], sides=20, mat=mat_body, subdivs=2)
    add_ring_torus(cx, cy, z_back + 0.08, r_max * 0.76, r_max * 0.14, r_max * 0.14, major_segs=20, minor_segs=8, mat=mat_rim)
    add_dome(cx, cy, z_back + 0.12, r_max * 0.62, r_max * 0.62, 0.22, mat=mat_core, lon=18, lat=6)


def pack_glb(filename, name):
    smooth_vertex_normals()
    pos_bytes = bytearray()
    norm_bytes = bytearray()
    col_bytes = bytearray()
    uv_bytes = bytearray()
    min_p = [1e9, 1e9, 1e9]
    max_p = [-1e9, -1e9, -1e9]

    for (px, py, pz), (nx, ny, nz), (r, g, b), (u, v), _ in vertices:
        pos_bytes.extend(struct.pack("<fff", px, py, pz))
        norm_bytes.extend(struct.pack("<fff", nx, ny, nz))
        col_bytes.extend(struct.pack("<ffff", r / 255.0, g / 255.0, b / 255.0, 1.0))
        uv_bytes.extend(struct.pack("<ff", u, v))
        min_p[0], min_p[1], min_p[2] = min(min_p[0], px), min(min_p[1], py), min(min_p[2], pz)
        max_p[0], max_p[1], max_p[2] = max(max_p[0], px), max(max_p[1], py), max(max_p[2], pz)

    idx_bytes = bytearray()
    for idx in indices:
        idx_bytes.extend(struct.pack("<I", idx))

    def pad4(b):
        rem = len(b) % 4
        if rem:
            b.extend(b"\x00" * (4 - rem))

    chunks = [pos_bytes, norm_bytes, col_bytes, uv_bytes, idx_bytes]
    offsets = []
    blob = bytearray()
    for ch in chunks:
        pad4(blob)
        offsets.append((len(blob), len(ch)))
        blob.extend(ch)
    pad4(blob)

    vcount = len(vertices)
    icount = len(indices)
    gltf = {
        "asset": {"version": "2.0", "generator": "AeroArena3D Sculpted Boss Generator"},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"mesh": 0, "name": name}],
        "meshes": [{
            "name": name,
            "primitives": [{
                "attributes": {
                    "POSITION": 0,
                    "NORMAL": 1,
                    "COLOR_0": 2,
                    "TEXCOORD_0": 3,
                },
                "indices": 4,
            }]
        }],
        "buffers": [{"byteLength": len(blob)}],
        "bufferViews": [
            {"buffer": 0, "byteOffset": offsets[0][0], "byteLength": offsets[0][1], "target": 34962},
            {"buffer": 0, "byteOffset": offsets[1][0], "byteLength": offsets[1][1], "target": 34962},
            {"buffer": 0, "byteOffset": offsets[2][0], "byteLength": offsets[2][1], "target": 34962},
            {"buffer": 0, "byteOffset": offsets[3][0], "byteLength": offsets[3][1], "target": 34962},
            {"buffer": 0, "byteOffset": offsets[4][0], "byteLength": offsets[4][1], "target": 34963},
        ],
        "accessors": [
            {"bufferView": 0, "componentType": 5126, "count": vcount, "type": "VEC3", "min": min_p, "max": max_p},
            {"bufferView": 1, "componentType": 5126, "count": vcount, "type": "VEC3"},
            {"bufferView": 2, "componentType": 5126, "count": vcount, "type": "VEC4"},
            {"bufferView": 3, "componentType": 5126, "count": vcount, "type": "VEC2"},
            {"bufferView": 4, "componentType": 5125, "count": icount, "type": "SCALAR"},
        ],
    }

    jbytes = json.dumps(gltf, separators=(",", ":")).encode("utf-8")
    while len(jbytes) % 4:
        jbytes += b" "

    total_len = 12 + 8 + len(jbytes) + 8 + len(blob)
    glb = bytearray()
    glb.extend(struct.pack("<III", 0x46546C67, 2, total_len))
    glb.extend(struct.pack("<II", len(jbytes), 0x4E4F534A))
    glb.extend(jbytes)
    glb.extend(struct.pack("<II", len(blob), 0x004E4942))
    glb.extend(blob)
    (ROOT / filename).write_bytes(glb)
    print(f"Generated {name} -> {filename} ({vcount} verts, {icount // 3} tris)")


# =========================================================================
# BOSS 1: IRON VALKYRIE — Sleek Sculpted Crescent-Wing Predator Ace
# =========================================================================
def build_boss_valkyrie():
    vertices.clear()
    indices.clear()

    # Smooth needle-sleek sculpted predator fuselage
    add_sculpted_loft([
        (0, 0.0, -6.2, 0.45, 0.40),
        (0, 0.08, -4.4, 1.38, 0.88),
        (0, 0.16, -1.2, 1.85, 1.02),
        (0, 0.14, 2.2, 1.42, 0.78),
        (0, 0.00, 5.4, 0.56, 0.36),
        (0, -0.08, 7.8, 0.06, 0.06),
    ], sides=32, mat=0, belly_mat=1, subdivs=3, super_exp=0.88)

    # Sculpted curved glass predator canopy + glowing dorsal reactor dome
    add_dome(0, 0.84, 2.1, 0.68, 0.44, 2.25, mat=3, lon=22, lat=10)
    add_ring_torus(0, 0.88, -1.2, 1.05, 0.24, 0.18, major_segs=32, minor_segs=10, mat=2)
    add_dome(0, 0.85, -1.2, 0.78, 0.34, 0.78, mat=3, lon=20, lat=8)

    # Swept airfoil predator crest & ventral stabilizer fin
    add_airfoil_wing(1, [(0.0, 0.85, -0.2, -4.6, 0.26), (0.0, 2.05, -2.6, -5.2, 0.10)], mat_top=2, mat_bot=1)
    add_airfoil_wing(1, [(0.0, -0.75, 2.4, -3.2, 0.24), (0.0, -1.65, 0.4, -3.8, 0.08)], mat_top=1, mat_bot=2)

    for s in (-1, 1):
        # Sweeping organic airfoil CRESCENT SCYTHE main wings!
        add_airfoil_wing(s, [
            (1.2, 0.10, 3.4, -3.8, 0.92),
            (3.4, 0.24, 1.9, -3.2, 0.72),
            (6.0, 0.38, 0.7, -2.1, 0.52),
            (8.4, 0.62, 2.5, -0.2, 0.34),
            (9.9, 0.96, 4.8, 2.8, 0.16),
        ], mat_top=0, mat_bot=1)
        # Sculpted lower gull-wing sub-blades
        add_airfoil_wing(s, [
            (1.4, -0.32, 2.0, -2.6, 0.46),
            (4.6, -1.08, 0.5, -1.8, 0.32),
            (7.4, -1.55, 2.4, 0.7, 0.16),
        ], mat_top=1, mat_bot=2)
        # Sculpted forward twin rail-lances & wing plasma nacelles
        add_sculpted_loft([
            (s * 2.15, -0.05, -1.4, 0.46, 0.42),
            (s * 2.15, -0.05, 3.6, 0.36, 0.32),
            (s * 2.15, -0.05, 6.4, 0.10, 0.10),
        ], sides=18, mat=1, subdivs=2)
        add_dome(s * 2.15, 0.26, 2.8, 0.18, 0.16, 1.6, mat=2, lon=14, lat=6)
        add_sculpted_loft([
            (s * 5.6, 0.46, -1.8, 0.36, 0.36),
            (s * 5.6, 0.46, 0.6, 0.52, 0.52),
            (s * 5.6, 0.46, 2.5, 0.12, 0.12),
        ], sides=18, mat=2, subdivs=2)
        add_dome(s * 5.6, 0.46, 2.35, 0.22, 0.22, 0.45, mat=3, lon=14, lat=6)
        # Sculpted canted twin tails
        add_airfoil_wing(s, [
            (1.4, 0.30, -2.2, -5.2, 0.32),
            (3.6, 2.35, -3.5, -5.8, 0.14),
        ], mat_top=1, mat_bot=2)
        # Quad sculpted engine nacelles
        add_engine_pod(s * 1.35, -0.14, -5.65, -2.2, 0.68, mat_body=1, mat_rim=2, mat_core=3)
        add_engine_pod(s * 2.75, 0.06, -5.55, -2.4, 0.62, mat_body=1, mat_rim=2, mat_core=3)

    pack_glb("BossValkyrie.glb", "BossValkyrie")


# =========================================================================
# BOSS 2: GOLIATH DREADNOUGHT — Sculpted Curved Armored Sky Battleship
# =========================================================================
def build_boss_goliath():
    vertices.clear()
    indices.clear()

    # Smooth beveled super-elliptical central dreadnought hull (zero Minecraft cubes!)
    add_sculpted_loft([
        (0, -0.1, -7.0, 1.85, 1.05),
        (0, 0.0, -5.2, 3.15, 1.65),
        (0, 0.05, -0.5, 3.45, 1.82),
        (0, 0.0, 4.2, 2.95, 1.52),
        (0, -0.1, 6.4, 1.80, 0.92),
        (0, -0.2, 7.6, 0.45, 0.35),
    ], sides=36, mat=0, belly_mat=1, subdivs=3, super_exp=0.72)

    # Smooth armored ventral reactor dome (glowing molten plasma core)
    add_dome(0, -1.78, 0.2, 1.65, 0.68, 2.85, mat=1, lon=24, lat=10)
    add_dome(0, -2.18, 0.2, 1.15, 0.46, 2.15, mat=3, lon=24, lat=10)

    # Sculpted curved dorsal command citadel + panoramic glowing bridge visor
    add_sculpted_loft([
        (0, 1.75, -4.4, 1.35, 0.65),
        (0, 1.95, -2.2, 1.85, 0.95),
        (0, 1.85, 0.4, 1.55, 0.80),
        (0, 1.55, 2.0, 0.75, 0.45),
    ], sides=28, mat=0, belly_mat=1, subdivs=2, super_exp=0.78)
    add_dome(0, 2.48, -1.2, 1.35, 0.48, 1.45, mat=3, lon=24, lat=10)
    add_dome(0, 2.78, -2.1, 0.95, 0.38, 1.15, mat=1, lon=20, lat=8)

    # Sculpted forward dorsal siege turret dome + twin smooth cannon barrels
    add_dome(0, 1.68, 2.8, 1.12, 0.56, 1.25, mat=1, lon=20, lat=8)
    for s in (-1, 1):
        add_sculpted_loft([
            (s * 0.45, 1.85, 3.2, 0.24, 0.24),
            (s * 0.45, 1.85, 6.6, 0.14, 0.14),
        ], sides=14, mat=2, subdivs=2)

        # Twin sculpted aerodynamic catamaran battle-prows
        add_sculpted_loft([
            (s * 2.55, 0.10, 0.6, 1.18, 0.95),
            (s * 2.55, 0.15, 4.6, 1.25, 0.98),
            (s * 2.55, 0.18, 7.6, 0.72, 0.58),
            (s * 2.55, 0.15, 9.2, 0.12, 0.12),
        ], sides=24, mat=0, belly_mat=1, subdivs=3, super_exp=0.78)
        # Glowing prow energy conduit spine
        add_dome(s * 2.55, 0.98, 4.8, 0.28, 0.22, 2.85, mat=2, lon=16, lat=8)
        add_dome(s * 3.55, 0.15, 4.8, 0.24, 0.28, 2.65, mat=3, lon=16, lat=8)

        # Broad curved airfoil armored fortress wings!
        add_airfoil_wing(s, [
            (2.8, 0.12, 3.8, -5.0, 1.65),
            (5.8, 0.04, 3.0, -4.5, 1.22),
            (8.8, -0.10, 1.7, -3.6, 0.85),
            (11.0, -0.32, 0.1, -2.5, 0.42),
        ], mat_top=0, mat_bot=1)
        # Wingtip curved stabilizer fins
        add_airfoil_wing(s, [
            (9.6, 0.2, 1.0, -2.8, 0.36),
            (10.8, 1.85, -0.2, -3.2, 0.16),
        ], mat_top=2, mat_bot=1)

        # Sculpted rounded wing turret domes + twin barrels
        for tx, tz in ((4.9, 1.3), (7.6, 0.2)):
            add_dome(s * tx, 0.85, tz, 0.72, 0.44, 0.85, mat=1, lon=18, lat=8)
            add_sculpted_loft([
                (s * tx, 0.92, tz + 0.4, 0.18, 0.18),
                (s * tx, 0.92, tz + 2.8, 0.10, 0.10),
            ], sides=12, mat=2, subdivs=2)

        # 6 Massive sculpted cylindrical fortress engine pods
        add_engine_pod(s * 1.6, 0.0, -6.5, -3.2, 0.92, mat_body=1, mat_rim=2, mat_core=3)
        add_engine_pod(s * 3.8, -0.08, -6.2, -3.0, 0.88, mat_body=1, mat_rim=2, mat_core=3)
        add_engine_pod(s * 6.2, -0.18, -5.6, -2.8, 0.78, mat_body=1, mat_rim=2, mat_core=3)

    pack_glb("BossGoliath.glb", "BossGoliath")


# =========================================================================
# BOSS 3: HYPERION APEX — Smooth Alien Orbital Ring & Singularity Mothership
# =========================================================================
def build_boss_hyperion():
    vertices.clear()
    indices.clear()

    # Colossal smooth armored outer orbital halo + inner glowing plasma halo
    add_ring_torus(0, 0.0, 0.0, 9.4, 1.25, 0.82, major_segs=56, minor_segs=16, mat=0, mat_inner=1)
    add_ring_torus(0, 0.0, 0.0, 7.95, 0.38, 0.38, major_segs=56, minor_segs=12, mat=2)
    add_ring_torus(0, 0.68, 0.0, 9.4, 0.46, 0.24, major_segs=56, minor_segs=10, mat=1)

    # Secondary sculpted inner armored crown rings
    add_ring_torus(0, 1.15, 0.0, 5.4, 0.58, 0.42, major_segs=42, minor_segs=12, mat=0, mat_inner=1)
    add_ring_torus(0, -1.15, 0.0, 5.4, 0.58, 0.42, major_segs=42, minor_segs=12, mat=1)
    add_ring_torus(0, 0.0, 0.0, 5.4, 0.28, 0.28, major_segs=42, minor_segs=10, mat=3)

    # Smooth sculpted Sovereign Singularity Core (sleek curved spindle + glowing equatorial sphere)
    add_sculpted_loft([
        (0, -6.4, 0, 0.08, 0.08),
        (0, -3.6, 0, 1.35, 1.35),
        (0, -1.4, 0, 2.85, 2.85),
        (0, 0.0, 0, 3.25, 3.25),
        (0, 1.4, 0, 2.85, 2.85),
        (0, 3.6, 0, 1.45, 1.45),
        (0, 6.8, 0, 0.08, 0.08),
    ], sides=32, mat=1, subdivs=2)
    # Wait: add_sculpted_loft extrudes along Z! For vertical Y spire, build with domes + torus!
    vertices.clear()
    indices.clear()

    # Rebuild Hyperion cleanly with true Y-axis symmetry (smooth rings, domes & curved scythe arms!)
    add_ring_torus(0, 0.0, 0.0, 9.4, 1.25, 0.82, major_segs=56, minor_segs=16, mat=0, mat_inner=1)
    add_ring_torus(0, 0.0, 0.0, 7.95, 0.38, 0.38, major_segs=56, minor_segs=12, mat=2)
    add_ring_torus(0, 0.68, 0.0, 9.4, 0.46, 0.24, major_segs=56, minor_segs=10, mat=1)
    add_ring_torus(0, 1.15, 0.0, 5.4, 0.58, 0.42, major_segs=42, minor_segs=12, mat=0, mat_inner=1)
    add_ring_torus(0, -1.15, 0.0, 5.4, 0.58, 0.42, major_segs=42, minor_segs=12, mat=1)
    add_ring_torus(0, 0.0, 0.0, 5.4, 0.28, 0.28, major_segs=42, minor_segs=10, mat=3)

    # Central Sovereign Singularity Core (smooth armored oblate core + blazing glowing core + vertical needle spires)
    add_dome(0, 0.0, 0.0, 3.25, 2.45, 3.25, mat=1, lon=32, lat=16)
    add_ring_torus(0, 0.0, 0.0, 3.30, 0.46, 0.58, major_segs=36, minor_segs=12, mat=3)
    add_dome(0, 3.4, 0.0, 1.15, 3.25, 1.15, mat=0, lon=20, lat=10)
    add_dome(0, -3.2, 0.0, 1.15, 3.05, 1.15, mat=1, lon=20, lat=10)
    add_dome(0, 6.2, 0.0, 0.38, 1.15, 0.38, mat=3, lon=14, lat=8)
    add_dome(0, -5.8, 0.0, 0.38, 1.15, 0.38, mat=3, lon=14, lat=8)

    # 8 Smooth sculpted radial spokes & glowing curved energy pylon domes (zero square blocks!)
    for i in range(8):
        ang = i * math.pi * 0.25
        ca, sa = math.cos(ang), math.sin(ang)
        # Smooth radial spoke nacelle
        for r0 in (4.2, 6.6, 8.6):
            add_dome(ca * r0, 0.0, sa * r0, 1.15, 0.62, 1.15, mat=0 if i % 2 == 0 else 1, lon=14, lat=8)
        # Outer glowing crystal emitter nodes
        add_dome(ca * 10.65, 0.0, sa * 10.65, 0.68, 0.68, 0.68, mat=3, lon=16, lat=8)
        if i % 2 == 0:
            add_dome(ca * 9.5, 1.65, sa * 9.5, 0.65, 1.55, 0.65, mat=2, lon=16, lat=8)
            add_dome(ca * 9.5, -1.65, sa * 9.5, 0.65, 1.55, 0.65, mat=2, lon=16, lat=8)

    # Sweeping sculpted forward apex prow lance & aft thruster nacelle
    add_sculpted_loft([
        (0, 0.0, 8.6, 1.65, 0.85),
        (0, 0.0, 11.4, 1.15, 0.62),
        (0, 0.1, 14.2, 0.14, 0.14),
    ], sides=24, mat=0, belly_mat=1, subdivs=2)
    add_dome(0, 0.28, 12.2, 0.42, 0.36, 1.65, mat=3, lon=16, lat=8)
    add_engine_pod(0, 0.0, -12.4, -8.8, 1.45, mat_body=1, mat_rim=2, mat_core=3)

    pack_glb("BossHyperion.glb", "BossHyperion")


if __name__ == "__main__":
    build_boss_valkyrie()
    build_boss_goliath()
    build_boss_hyperion()
