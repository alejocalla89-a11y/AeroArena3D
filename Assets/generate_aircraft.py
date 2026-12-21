import json
import math
import struct
from pathlib import Path


ROOT = Path(__file__).resolve().parent
vertices = []
indices = []
AIRFRAME_VARIANT = "ARCTIC"

PALETTE = [
    (93, 113, 127),
    (43, 55, 66),
    (255, 115, 42),
    (112, 220, 247),
]


def add_vertex(position, normal, material):
    x, y, z = position
    length = math.sqrt(sum(component * component for component in normal))
    if length < 1e-8:
        normal = (0.0, 1.0, 0.0)
    else:
        normal = tuple(component / length for component in normal)
    color = PALETTE[material]
    # Triplanar UVs: pick the two axes least aligned with the normal so panels
    # keep a consistent scale on wings, sides and belly instead of stretching.
    nx, ny, nz = abs(normal[0]), abs(normal[1]), abs(normal[2])
    if ny >= nx and ny >= nz:
        uv = ((x + 8.0) / 14.0, (z + 8.0) / 14.0)
    elif nx >= nz:
        uv = ((z + 8.0) / 14.0, (y + 8.0) / 14.0)
    else:
        uv = ((x + 8.0) / 14.0, (y + 8.0) / 14.0)
    vertices.append((
        (x, y, z),
        normal,
        tuple(component / 255.0 for component in color) + (1.0,),
        uv,
    ))
    indices.append(len(vertices) - 1)


def smooth_vertex_normals():
    groups = {}
    for index in range(0, len(vertices), 3):
        a, b, c = (vertices[index + offset][0] for offset in range(3))
        ab = tuple(b[axis] - a[axis] for axis in range(3))
        ac = tuple(c[axis] - a[axis] for axis in range(3))
        face_normal = (
            ab[1] * ac[2] - ab[2] * ac[1],
            ab[2] * ac[0] - ab[0] * ac[2],
            ab[0] * ac[1] - ab[1] * ac[0],
        )
        length = math.sqrt(sum(component * component for component in face_normal))
        if length < 1e-8:
            continue
        face_normal = tuple(component / length for component in face_normal)
        for offset in range(3):
            position, _, color, uv = vertices[index + offset]
            key = tuple(round(component, 5) for component in position)
            groups.setdefault(key, []).append((face_normal, color))

    for index, (position, original_normal, color, uv) in enumerate(vertices):
        key = tuple(round(component, 5) for component in position)
        neighbors = groups.get(key, ())
        smoothed = [0.0, 0.0, 0.0]
        for face_normal, _ in neighbors:
            dot = sum(face_normal[axis] * original_normal[axis] for axis in range(3))
            if dot >= 0.38:
                for axis in range(3):
                    smoothed[axis] += face_normal[axis]
        length = math.sqrt(sum(component * component for component in smoothed))
        if length < 1e-8:
            smoothed = list(original_normal)
        else:
            smoothed = [component / length for component in smoothed]
        vertices[index] = (position, tuple(smoothed), color, uv)


def triangle(a, b, c, material, hint=None):
    ab = tuple(b[i] - a[i] for i in range(3))
    ac = tuple(c[i] - a[i] for i in range(3))
    normal = (
        ab[1] * ac[2] - ab[2] * ac[1],
        ab[2] * ac[0] - ab[0] * ac[2],
        ab[0] * ac[1] - ab[1] * ac[0],
    )
    if sum(component * component for component in normal) < 1e-12:
        return
    if hint is not None and sum(normal[i] * hint[i] for i in range(3)) < 0:
        b, c = c, b
        normal = tuple(-value for value in normal)
    add_vertex(a, normal, material)
    add_vertex(b, normal, material)
    add_vertex(c, normal, material)


def quad(a, b, c, d, material, hint=None):
    triangle(a, b, c, material, hint)
    triangle(a, c, d, material, hint)


FUSELAGE_PROFILE = []


def fuselage_top_y(z):
    """Height of the hull centreline top at z, from the smoothed sections."""
    profile = FUSELAGE_PROFILE
    if not profile:
        return 0.5
    if z <= profile[0][0]:
        return profile[0][1]
    if z >= profile[-1][0]:
        return profile[-1][1]
    for index in range(len(profile) - 1):
        z0, top0 = profile[index]
        z1, top1 = profile[index + 1]
        if z0 <= z <= z1:
            amount = 0.0 if abs(z1 - z0) < 1e-6 else (z - z0) / (z1 - z0)
            return top0 + (top1 - top0) * amount
    return profile[-1][1]


def fuselage_ring(z, radius_x, radius_y, center_y=0.0, sides=48):
    return [
        (
            math.cos(math.tau * side / sides) * radius_x,
            center_y + math.sin(math.tau * side / sides) * radius_y,
            z,
        )
        for side in range(sides)
    ]


def add_fuselage():
    control_sections = [
        (-5.35, 0.18, 0.19, 0.08),
        (-4.65, 0.42, 0.34, 0.08),
        (-3.55, 0.62, 0.43, 0.06),
        (-2.0, 0.79, 0.57, 0.02),
        (0.0, 0.92, 0.65, 0.0),
        (1.65, 0.77, 0.57, -0.02),
        (3.0, 0.55, 0.43, -0.04),
        (4.25, 0.33, 0.28, -0.06),
        (5.35, 0.13, 0.14, -0.08),
    ]
    sections = []
    subdivisions = 4
    for index in range(len(control_sections) - 1):
        previous = control_sections[max(0, index - 1)]
        start = control_sections[index]
        end = control_sections[index + 1]
        following = control_sections[min(len(control_sections) - 1, index + 2)]
        for step in range(subdivisions):
            t = step / subdivisions
            t2 = t * t
            t3 = t2 * t
            sections.append(tuple(
                0.5 * (
                    2 * start[component]
                    + (-previous[component] + end[component]) * t
                    + (2 * previous[component] - 5 * start[component]
                       + 4 * end[component] - following[component]) * t2
                    + (-previous[component] + 3 * start[component]
                       - 3 * end[component] + following[component]) * t3
                )
                for component in range(4)
            ))
    sections.append(control_sections[-1])
    rings = [fuselage_ring(*section) for section in sections]
    for section in range(len(rings) - 1):
        for side in range(48):
            next_side = (side + 1) % 48
            material = 0 if side in (0, 1, 2, 14, 15) else 1
            if section in (3, 4) and side in (0, 1, 14, 15):
                material = 2
            if AIRFRAME_VARIANT == "BASTION" and material == 1:
                material = 0
            quad(
                rings[section][side],
                rings[section][next_side],
                rings[section + 1][next_side],
                rings[section + 1][side],
                material,
            )

    # Rounded radome: a handful of shrinking rings keep the nose curved instead
    # of collapsing straight into a sharp cone.
    radome_length = 0.62
    radome_profile = (0.22, 0.45, 0.68, 0.86, 0.96)
    radome_rings = []
    for u in radome_profile:
        scale = math.sqrt(max(0.0, 1.0 - u * u * 0.99))
        radome_rings.append(fuselage_ring(
            sections[-1][0] + radome_length * u,
            sections[-1][1] * scale,
            sections[-1][2] * scale,
            sections[-1][3] - 0.02 * u * u))

    for section in range(len(radome_rings)):
        forward = rings[-1] if section == 0 else radome_rings[section - 1]
        behind = radome_rings[section]
        for side in range(48):
            next_side = (side + 1) % 48
            quad(forward[side], forward[next_side],
                 behind[next_side], behind[side], 0)

    nose = (0.0, sections[-1][3] - 0.035,
            sections[-1][0] + radome_length + 0.02)
    for side in range(48):
        triangle(nose, radome_rings[-1][side],
                 radome_rings[-1][(side + 1) % 48], 0, (0, 0, 1))

    tail_center = (0.0, 0.08, -5.34)
    for side in range(48):
        triangle(tail_center, rings[0][(side + 1) % 48], rings[0][side], 1, (0, 0, -1))

    # Armored dorsal spine laid flush on the current hull, so it cannot lift off
    # the fuselage and read as a thin bright line along the canopy.
    global FUSELAGE_PROFILE
    FUSELAGE_PROFILE = [
        (section[0], section[3] + section[2]) for section in sections
    ]
    for z, width in [(-3.2, 0.24), (-2.4, 0.30), (-1.6, 0.34),
                     (0.0, 0.30), (1.45, 0.22), (2.65, 0.15)]:
        back_y = fuselage_top_y(z - 0.32) + 0.010
        front_y = fuselage_top_y(z + 0.32) + 0.010
        quad(
            (-width, back_y, z - 0.32), (width, back_y, z - 0.32),
            (width * 0.78, front_y, z + 0.32),
            (-width * 0.78, front_y, z + 0.32),
            0, (0, 1, 0),
        )


WING_THICKNESS_ROOT = 0.085
WING_THICKNESS_TIP = 0.055
WING_CAMBER = 0.014


def wing_section(chord_fraction, chord_length):
    """NACA 4-digit style section: returns (camber, half thickness) in metres."""
    x = min(1.0, max(0.0, chord_fraction))
    shape = (0.2969 * math.sqrt(x) - 0.1260 * x - 0.3516 * x * x
             + 0.2843 * x ** 3 - 0.1036 * x ** 4)
    span = min(1.0, max(0.0, chord_length / 3.6))
    ratio = WING_THICKNESS_TIP + (WING_THICKNESS_ROOT - WING_THICKNESS_TIP) * span
    half_thickness = 5.0 * ratio * shape * chord_length

    pivot = 0.42
    if x < pivot:
        camber = WING_CAMBER * (2.0 * pivot * x - x * x) / (pivot * pivot)
    else:
        camber = WING_CAMBER * ((1.0 - 2.0 * pivot) + 2.0 * pivot * x - x * x) \
            / ((1.0 - pivot) ** 2)
    return camber * chord_length, half_thickness


def add_wing(side, stations, material=0, lower_material=1):
    smooth_stations = []
    subdivisions = 3
    for index in range(len(stations) - 1):
        previous = stations[max(0, index - 1)]
        start = stations[index]
        end = stations[index + 1]
        following = stations[min(len(stations) - 1, index + 2)]
        for step in range(subdivisions):
            t = step / subdivisions
            t2 = t * t
            t3 = t2 * t
            smooth_stations.append(tuple(
                0.5 * (
                    2 * start[component]
                    + (-previous[component] + end[component]) * t
                    + (2 * previous[component] - 5 * start[component]
                       + 4 * end[component] - following[component]) * t2
                    + (-previous[component] + 3 * start[component]
                       - 3 * end[component] + following[component]) * t3
                )
                for component in range(3)
            ))
    smooth_stations.append(stations[-1])

    chord_segments = 18
    # Cosine spacing packs sections at the nose and trailing edge, where the
    # curvature is highest, so the leading edge reads as a round nose.
    chord_amounts = [0.5 - 0.5 * math.cos(math.pi * index / chord_segments)
                     for index in range(chord_segments + 1)]

    def wing_point(station, amount, upper):
        x, leading, trailing = station
        chord = trailing - leading
        camber, half_thickness = wing_section(amount, abs(chord))
        y = 0.245 + camber
        y = y + half_thickness if upper else y - half_thickness
        return (side * x, y, leading + chord * amount)

    for station_index in range(len(smooth_stations) - 1):
        inner = smooth_stations[station_index]
        outer = smooth_stations[station_index + 1]
        for chord in range(chord_segments):
            t0 = chord_amounts[chord]
            t1 = chord_amounts[chord + 1]

            upper_inner_start = wing_point(inner, t0, True)
            upper_outer_start = wing_point(outer, t0, True)
            upper_outer_end = wing_point(outer, t1, True)
            upper_inner_end = wing_point(inner, t1, True)

            lower_inner_start = wing_point(inner, t0, False)
            lower_outer_start = wing_point(outer, t0, False)
            lower_outer_end = wing_point(outer, t1, False)
            lower_inner_end = wing_point(inner, t1, False)

            if station_index == len(smooth_stations) - 2:
                tip = wing_point(outer, 0.5, True)
                triangle(upper_inner_start, tip, upper_inner_end,
                         material, (0, 1, 0))
                triangle(lower_inner_start, lower_inner_end, tip,
                         lower_material, (0, -1, 0))
            else:
                quad(upper_inner_start, upper_outer_start, upper_outer_end,
                     upper_inner_end, material, (0, 1, 0))
                quad(lower_inner_start, lower_inner_end, lower_outer_end,
                     lower_outer_start, lower_material, (0, -1, 0))

            if station_index == 0:
                quad(upper_inner_start, upper_inner_end, lower_inner_end,
                     lower_inner_start, 1, (-side, 0, 0))


def sample_wing_station(stations, x):
    for index in range(len(stations) - 1):
        if x > stations[index + 1][0]:
            continue

        previous = stations[max(0, index - 1)]
        start = stations[index]
        end = stations[index + 1]
        following = stations[min(len(stations) - 1, index + 2)]
        amount = (x - start[0]) / (end[0] - start[0])
        amount2 = amount * amount
        amount3 = amount2 * amount
        return tuple(
            0.5 * (
                2 * start[component]
                + (-previous[component] + end[component]) * amount
                + (2 * previous[component] - 5 * start[component]
                   + 4 * end[component] - following[component]) * amount2
                + (-previous[component] + 3 * start[component]
                   - 3 * end[component] + following[component]) * amount3
            )
            for component in range(3)
        )

    return stations[-1]


def add_wing_surface_stripe(side, stations, x_start, x_end,
                            chord_start, chord_end, material):
    segments = 36

    def point(x, chord_fraction):
        _, leading, trailing = sample_wing_station(stations, x)
        chord = trailing - leading
        camber, half_thickness = wing_section(chord_fraction, abs(chord))
        y = 0.245 + camber + half_thickness + 0.007
        z = leading + chord * chord_fraction
        return (side * x, y, z)

    for segment in range(segments):
        x0 = x_start + (x_end - x_start) * segment / segments
        x1 = x_start + (x_end - x_start) * (segment + 1) / segments
        quad(point(x0, chord_start), point(x1, chord_start),
             point(x1, chord_end), point(x0, chord_end),
             material, (0, 1, 0))


def wing_surface_height(stations, x, chord_fraction=0.5):
    _, leading, trailing = sample_wing_station(stations, x)
    chord = trailing - leading
    camber, half_thickness = wing_section(chord_fraction, abs(chord))
    return 0.245 + camber + half_thickness


def add_stripe(side, x0, x1, z0, z1, y, width, material, segments=14):
    # Painted band that lies flat on the wing skin. The strip is subdivided along
    # its length and every vertex is re-projected onto the current airfoil, so it
    # follows the curvature instead of sinking into the wing in the middle.
    stations = AIRFRAMES.get(AIRFRAME_VARIANT, {}).get("wings")
    if not stations:
        return

    def surface_point(x, z):
        _, leading, trailing = sample_wing_station(stations, abs(x))
        chord = trailing - leading
        if abs(chord) < 1e-4:
            return None
        fraction = min(0.90, max(0.06, (z - leading) / chord))
        camber, half_thickness = wing_section(fraction, abs(chord))
        height = 0.245 + camber + half_thickness + 0.006
        return (side * x, height, leading + chord * fraction)

    for segment in range(segments):
        t0 = segment / segments
        t1 = (segment + 1) / segments
        ax = x0 + (x1 - x0) * t0
        az = z0 + (z1 - z0) * t0
        bx = x0 + (x1 - x0) * t1
        bz = z0 + (z1 - z0) * t1
        corners = [
            surface_point(ax, az),
            surface_point(bx, bz),
            surface_point(bx + width, bz),
            surface_point(ax + width, az),
        ]
        if any(corner is None for corner in corners):
            continue
        quad(corners[0], corners[1], corners[2], corners[3],
             material, (0, 1, 0))


def add_rounded_pod(x_center, y_center, z_center, sections):
    sides = 32
    exponent = 0.74
    rings = []
    for z_offset, radius_x, radius_y in sections:
        ring = []
        for index in range(sides):
            angle = math.tau * index / sides
            cosine = math.cos(angle)
            sine = math.sin(angle)
            ring.append((
                x_center + math.copysign(abs(cosine) ** exponent, cosine) * radius_x,
                y_center + math.copysign(abs(sine) ** exponent, sine) * radius_y,
                z_center + z_offset,
            ))
        rings.append(ring)

    for section in range(len(rings) - 1):
        material = 0 if section in (1, len(rings) - 3) else 1
        for index in range(sides):
            next_index = (index + 1) % sides
            quad(rings[section][index], rings[section][next_index],
                 rings[section + 1][next_index], rings[section + 1][index],
                 material)

    for index in range(sides):
        next_index = (index + 1) % sides
        triangle((x_center, y_center, z_center + sections[0][0]),
                 rings[0][next_index], rings[0][index], 1, (0, 0, -1))
        triangle((x_center, y_center, z_center + sections[-1][0]),
                 rings[-1][index], rings[-1][next_index], 0, (0, 0, 1))


def add_box(center, half_size, material):
    x, y, z = center
    half_x, half_y, half_z = half_size
    corners = [
        (x - half_x, y - half_y, z - half_z),
        (x + half_x, y - half_y, z - half_z),
        (x + half_x, y + half_y, z - half_z),
        (x - half_x, y + half_y, z - half_z),
        (x - half_x, y - half_y, z + half_z),
        (x + half_x, y - half_y, z + half_z),
        (x + half_x, y + half_y, z + half_z),
        (x - half_x, y + half_y, z + half_z),
    ]
    for face, normal in (
        ((0, 1, 2, 3), (0, 0, -1)),
        ((4, 7, 6, 5), (0, 0, 1)),
        ((0, 4, 5, 1), (0, -1, 0)),
        ((3, 2, 6, 7), (0, 1, 0)),
        ((0, 3, 7, 4), (-1, 0, 0)),
        ((1, 5, 6, 2), (1, 0, 0)),
    ):
        quad(*(corners[index] for index in face), material, normal)


def add_deck_plate(points, bottom_y, top_y, material):
    top = [(x, top_y, z) for x, z in points]
    bottom = [(x, bottom_y, z) for x, z in points]
    for index in range(1, len(points) - 1):
        triangle(top[0], top[index], top[index + 1], material, (0, 1, 0))
        triangle(bottom[0], bottom[index + 1], bottom[index],
                 1, (0, -1, 0))
    for index in range(len(points)):
        next_index = (index + 1) % len(points)
        quad(bottom[index], bottom[next_index], top[next_index], top[index],
             1, (0, 0, 0))


def add_vertical_cylinder(x, z, bottom_y, top_y, radius, material, sides=24):
    bottom = []
    top = []
    for index in range(sides):
        angle = math.tau * index / sides
        x_offset = math.cos(angle) * radius
        z_offset = math.sin(angle) * radius
        bottom.append((x + x_offset, bottom_y, z + z_offset))
        top.append((x + x_offset, top_y, z + z_offset))
    for index in range(sides):
        next_index = (index + 1) % sides
        quad(bottom[index], bottom[next_index], top[next_index], top[index],
             material)
        triangle((x, top_y, z), top[index], top[next_index],
                 material, (0, 1, 0))
        triangle((x, bottom_y, z), bottom[next_index], bottom[index],
                 1, (0, -1, 0))


def add_structural_strut(start, end, radius, material=1, sides=12):
    direction = tuple(end[axis] - start[axis] for axis in range(3))
    length = math.sqrt(sum(component * component for component in direction))
    if length < 1e-6:
        return
    axis = tuple(component / length for component in direction)
    reference = (0.0, 0.0, 1.0) if abs(axis[2]) < 0.9 else (0.0, 1.0, 0.0)
    tangent = (
        axis[1] * reference[2] - axis[2] * reference[1],
        axis[2] * reference[0] - axis[0] * reference[2],
        axis[0] * reference[1] - axis[1] * reference[0],
    )
    tangent_length = math.sqrt(sum(component * component for component in tangent))
    tangent = tuple(component / tangent_length for component in tangent)
    bitangent = (
        axis[1] * tangent[2] - axis[2] * tangent[1],
        axis[2] * tangent[0] - axis[0] * tangent[2],
        axis[0] * tangent[1] - axis[1] * tangent[0],
    )

    profile = ((0.0, 0.32), (0.09, 0.78), (0.22, 1.0),
               (0.78, 1.0), (0.91, 0.78), (1.0, 0.32))
    rings = []
    for along, scale in profile:
        center = tuple(start[i] + direction[i] * along for i in range(3))
        ring = []
        for side in range(sides):
            angle = math.tau * side / sides
            cosine = math.cos(angle) * radius * scale
            sine = math.sin(angle) * radius * scale
            ring.append(tuple(
                center[i] + tangent[i] * cosine + bitangent[i] * sine
                for i in range(3)
            ))
        rings.append(ring)

    for section in range(len(rings) - 1):
        for side in range(sides):
            next_side = (side + 1) % sides
            quad(rings[section][side], rings[section][next_side],
                 rings[section + 1][next_side], rings[section + 1][side],
                 material)
    triangle(start, rings[0][0], rings[0][1], material, tuple(-v for v in axis))
    triangle(end, rings[-1][1], rings[-1][0], material, axis)


def add_launcher_port(x, y, z, radius):
    segments = 24
    outer_radius = radius
    inner_radius = radius * 0.73
    recess_radius = radius * 0.58
    front_z = z + 0.035
    inner_z = z + 0.01
    for segment in range(segments):
        start = math.tau * segment / segments
        end = math.tau * (segment + 1) / segments
        outer_a = (x + math.cos(start) * outer_radius,
                   y + math.sin(start) * outer_radius, front_z)
        outer_b = (x + math.cos(end) * outer_radius,
                   y + math.sin(end) * outer_radius, front_z)
        inner_a = (x + math.cos(start) * inner_radius,
                   y + math.sin(start) * inner_radius, front_z + 0.006)
        inner_b = (x + math.cos(end) * inner_radius,
                   y + math.sin(end) * inner_radius, front_z + 0.006)
        recess_a = (x + math.cos(start) * recess_radius,
                    y + math.sin(start) * recess_radius, inner_z)
        recess_b = (x + math.cos(end) * recess_radius,
                    y + math.sin(end) * recess_radius, inner_z)
        quad(outer_a, outer_b, inner_b, inner_a, 1, (0, 0, 1))
        quad(inner_a, inner_b, recess_b, recess_a, 1, (0, 0, 1))
        triangle((x, y, inner_z), recess_a, recess_b, 1, (0, 0, 1))


def add_heavy_assault_modules():
    # Dorsal armored gunship cupola + twin under-wing heavy rotary cannon pods
    add_rounded_pod(0.0, 0.72, -0.75, [
        (-1.15, 0.28, 0.22), (-0.40, 0.44, 0.32),
        (0.55, 0.40, 0.30), (1.15, 0.18, 0.16),
    ])
    for side in (-1, 1):
        add_rounded_pod(side * 3.45, -0.32, 0.75, [
            (-1.55, 0.22, 0.22), (-0.50, 0.34, 0.32),
            (1.10, 0.30, 0.28), (1.65, 0.18, 0.18),
        ])
        add_structural_strut((side * 3.45, -0.32, 2.05), (side * 3.45, -0.32, 3.55), 0.12, 2, sides=10)
    for side in (-1, 1):
        x = side * 2.55
        # Rounded, tapered launcher pod with four recessed tubes in its nose.
        add_rounded_pod(x, 0.93, 0.95, [
            (-1.35, 0.12, 0.10),
            (-1.22, 0.42, 0.27),
            (-0.96, 0.67, 0.40),
            (0.78, 0.67, 0.40),
            (1.04, 0.60, 0.36),
            (1.16, 0.48, 0.29),
        ])
        for port_x in (x - 0.25, x + 0.25):
            for port_y in (0.80, 1.06):
                add_launcher_port(port_x, port_y, 2.15, 0.10)

        # Two hardpoints carry the launcher load into the wing instead of leaving it suspended.
        for z in (-0.05, 1.45):
            add_structural_strut(
                (side * 1.3, 0.34, z),
                (side * 2.32, 0.62, z),
                0.17, 1)
        for mount_x in (2.12, 2.96):
            for mount_z in (-0.18, 0.92):
                add_structural_strut(
                    (side * mount_x, 0.39, mount_z),
                    (side * mount_x, 0.67, mount_z),
                    0.17, 1)

        # Layered shoulder armor and exposed service rails.
        add_wing_fairing(side, 1.42, 3.42, -1.06, 0.48,
                         0.42, 0.68, 0)
        add_rounded_pod(side * 3.45, 0.04, -1.15, [
            (-1.5, 0.10, 0.13), (-1.30, 0.17, 0.20),
            (1.30, 0.17, 0.20), (1.5, 0.10, 0.13),
        ])
        add_structural_strut(
            (side * 2.75, 0.30, -1.15),
            (side * 3.45, 0.08, -1.15),
            0.16, 1)
        add_rounded_pod(side * 2.52, -0.77, -1.5, [
            (-0.58, 0.08, 0.09), (-0.43, 0.31, 0.29),
            (0.35, 0.31, 0.29), (0.52, 0.13, 0.15),
        ])
        add_structural_strut(
            (side * 0.48, -0.57, -1.48),
            (side * 2.28, -0.61, -1.48),
            0.19, 1)

    # Reinforced dorsal armor over the cockpit and segmented central spine,
    # following the hull so the plates never hover over it.
    for z, width in [(-2.8, 0.42), (-1.9, 0.48), (-0.9, 0.52),
                     (0.0, 0.48), (0.9, 0.40), (1.8, 0.31)]:
        back_y = fuselage_top_y(z - 0.38) + 0.030
        front_y = fuselage_top_y(z + 0.38) + 0.030
        quad((-width, back_y, z - 0.38), (width, back_y, z - 0.38),
             (width * 0.78, front_y, z + 0.38),
             (-width * 0.78, front_y, z + 0.38), 0, (0, 1, 0))

    # Heavy belly armor and landing struts.
    add_rounded_pod(0, -0.61, -0.35, [
        (-1.48, 0.12, 0.12), (-1.24, 0.61, 0.21),
        (0.96, 0.61, 0.21), (1.35, 0.28, 0.16),
    ])
    for side in (-1, 1):
        add_structural_strut(
            (side * 0.48, -0.63, -1.26),
            (side * 1.12, -1.55, -1.82),
            0.18, 1)
        add_rounded_pod(side * 1.12, -1.64, -1.82, [
            (-0.58, 0.08, 0.10), (-0.43, 0.34, 0.22),
            (0.38, 0.34, 0.22), (0.55, 0.13, 0.13),
        ])
        add_structural_strut(
            (side * 0.24, -0.57, -3.15),
            (side * 1.65, 0.34, -3.82),
            0.19, 1)


def add_fighter_identity_details():
    stations = AIRFRAMES[AIRFRAME_VARIANT]["wings"]
    if AIRFRAME_VARIANT == "ARCTIC":
        # Supersonic Needle-Delta Interceptor: long pitot nose-lance, twin dorsal ramjet scoops,
        # forward wing-root railgun barrels, and vertical wingtip razor winglets!
        add_rounded_pod(0.0, -0.08, 5.75, [
            (-0.65, 0.14, 0.13), (0.0, 0.08, 0.08),
            (0.65, 0.035, 0.035), (1.10, 0.012, 0.012),
        ])
        for side in (-1, 1):
            # Twin dorsal supersonic ramjet intakes
            add_rounded_pod(side * 1.15, 0.46, 0.45, [
                (-2.10, 0.16, 0.14), (-1.20, 0.28, 0.24),
                (1.10, 0.26, 0.22), (1.75, 0.12, 0.10),
            ])
            # Forward twin rail-pulse cannon barrels protruding past wing roots
            add_structural_strut(
                (side * 1.75, 0.06, 0.40),
                (side * 1.75, 0.04, 3.85),
                0.095, 1, sides=10)
            add_structural_strut(
                (side * 1.75, 0.04, 2.75),
                (side * 1.75, 0.04, 3.70),
                0.125, 2, sides=10)
            # Razor-sharp outward wingtip winglets
            add_structural_strut(
                (side * 6.02, 0.22, -1.65),
                (side * 6.32, 1.18, -2.55),
                0.085, 2, sides=8)
            add_wing_surface_stripe(side, stations, 1.8, 5.4, 0.18, 0.30, 2)

    elif AIRFRAME_VARIANT == "RAPTOR":
        # Forward-Swept Predator Dogfighter (Su-47 / Falken silhouette):
        # aggressive shark-fin dorsal spine, twin under-wing predator gun-pods, and tip blades!
        # Dorsal spine ridge
        add_structural_strut((0.0, 0.56, -3.10), (0.0, 0.88, -0.35), 0.11, 2, sides=8)
        for side in (-1, 1):
            # Sleek under-wing autocannon pods
            add_rounded_pod(side * 2.45, -0.18, 1.35, [
                (-1.25, 0.13, 0.12), (-0.45, 0.21, 0.19),
                (1.15, 0.18, 0.16), (1.75, 0.07, 0.07),
            ])
            add_structural_strut(
                (side * 2.45, -0.18, 2.55),
                (side * 2.45, -0.18, 3.65),
                0.075, 2, sides=8)
            # Forward-swept wingtip predator blades
            add_structural_strut(
                (side * 6.90, 0.24, 2.65),
                (side * 7.25, 0.85, 3.35),
                0.075, 2, sides=8)
            add_wing_surface_stripe(side, stations, 1.5, 6.2, 0.24, 0.36, 2)

    elif AIRFRAME_VARIANT == "PHANTOM":
        # Wide Stealth Sawtooth Flying-Wing:
        # twin recessed stealth weapon bays, wide dorsal sensor stealth panels, neon accents!
        for side in (-1, 1):
            # Flush stealth dorsal intake fairings
            add_rounded_pod(side * 1.48, 0.42, 0.95, [
                (-2.45, 0.14, 0.10), (-1.10, 0.34, 0.20),
                (1.25, 0.30, 0.18), (2.05, 0.10, 0.08),
            ])
            # Dual under-wing stealth missile bay blisters
            add_rounded_pod(side * 3.15, -0.14, 0.35, [
                (-1.60, 0.18, 0.12), (-0.50, 0.28, 0.18),
                (1.05, 0.24, 0.16), (1.70, 0.10, 0.08),
            ])
            # Signature stealth chevron accent strips across the wide flying wing
            add_wing_surface_stripe(side, stations, 1.6, 7.2, 0.16, 0.24, 2)
            add_wing_surface_stripe(side, stations, 2.2, 6.8, 0.66, 0.76, 1)

    elif AIRFRAME_VARIANT == "STRIKER":
        # Experimental Triple-Engine Split-Wing Arc Striker (Tempest):
        # glowing wingtip arc-coil pods, angled upper/lower X-wing tip blades, dorsal energy conduit!
        # Dorsal energy spine conduit
        add_structural_strut((0.0, 0.62, -3.40), (0.0, 0.66, 0.90), 0.11, 2, sides=10)
        for side in (-1, 1):
            # Forward canard actuator struts & pods
            add_structural_strut(
                (side * 0.68, 0.50, 1.30),
                (side * 1.12, 0.38, 1.75),
                0.085, 1, sides=10)
            # Signature massive glowing wingtip Arc-Coil Plasma Cannons!
            add_rounded_pod(side * 6.75, 0.24, -0.45, [
                (-1.75, 0.16, 0.16), (-0.95, 0.28, 0.28),
                (1.15, 0.26, 0.26), (1.95, 0.14, 0.14),
            ])
            add_structural_strut(
                (side * 6.75, 0.24, 1.10),
                (side * 6.75, 0.24, 2.65),
                0.105, 2, sides=10)
            # Split X-wing upper & lower tip winglets
            add_structural_strut(
                (side * 6.65, 0.32, -0.55),
                (side * 7.55, 1.38, -1.45),
                0.09, 2, sides=8)
            add_structural_strut(
                (side * 6.65, 0.16, -0.55),
                (side * 7.45, -0.78, -1.35),
                0.09, 1, sides=8)
            add_wing_surface_stripe(side, stations, 1.4, 6.4, 0.34, 0.46, 2)


def add_wing_fairing(side, x0, x1, z_center, half_width, base_y, ridge_y, material):
    # Rounded blister: a half-ellipse cross-section swept along the span, so the
    # shoulder shades as a curved fairing instead of a four-sided tent. The base
    # follows the local wing skin so it cannot sink in and read as a flat patch.
    steps = 6
    span_steps = 4
    span_length = max(1e-4, x1 - x0)
    stations = AIRFRAMES.get(AIRFRAME_VARIANT, {}).get("wings")

    def skin_y(x, z):
        if not stations:
            return base_y
        _, leading, trailing = sample_wing_station(stations, abs(x))
        chord = trailing - leading
        if abs(chord) < 1e-4:
            return base_y
        amount = min(0.92, max(0.08, (z - leading) / chord))
        camber, half_thickness = wing_section(amount, abs(chord))
        return 0.245 + camber + half_thickness

    def point(x, fraction):
        angle = math.pi * fraction
        taper = (x - x0) / span_length
        width = half_width * (1.0 - 0.18 * taper)
        height = (ridge_y - base_y) * (1.0 - 0.25 * taper)
        z = z_center + math.cos(angle) * width
        return (side * x,
                skin_y(x, z) + math.sin(angle) * height,
                z)

    for span in range(span_steps):
        xa = x0 + (x1 - x0) * span / span_steps
        xb = x0 + (x1 - x0) * (span + 1) / span_steps
        for step in range(steps):
            f0 = step / steps
            f1 = (step + 1) / steps
            quad(point(xa, f0), point(xb, f0),
                 point(xb, f1), point(xa, f1), material, (0, 1, 0))


def chaikin_outline(points, iterations=2):
    """Rounds a closed polygon so moulded corners replace the sharp corners."""
    for _ in range(iterations):
        rounded = []
        count = len(points)
        for index in range(count):
            current = points[index]
            following = points[(index + 1) % count]
            rounded.append((
                current[0] * 0.75 + following[0] * 0.25,
                current[1] * 0.75 + following[1] * 0.25,
            ))
            rounded.append((
                current[0] * 0.25 + following[0] * 0.75,
                current[1] * 0.25 + following[1] * 0.75,
            ))
        points = rounded
    return points


def add_vertical_fin(x_center, side):
    outlines = {
        "ARCTIC": [
            (0.38, -3.4), (0.55, -1.65), (2.3, -3.35),
            (2.0, -4.78), (1.3, -4.35),
        ],
        "RAPTOR": [
            (0.34, -3.5), (1.85, -2.05), (2.15, -3.5),
            (1.28, -4.72), (0.86, -4.35),
        ],
        "PHANTOM": [
            (0.22, -3.42), (1.65, -1.95), (2.25, -3.28),
            (1.72, -4.82), (0.74, -4.30),
        ],
        "STRIKER": [
            (0.32, -3.55), (1.25, -2.12), (1.85, -3.52),
            (1.52, -4.76), (0.82, -4.36),
        ],
        "BASTION": [
            (0.30, -3.55), (1.72, -2.05), (2.18, -3.42),
            (1.75, -4.95), (0.88, -4.52),
        ],
        "CRUCERO": [
            (0.26, -3.6), (1.45, -2.4), (1.82, -3.6),
            (1.40, -4.8), (0.72, -4.5),
        ],
    }
    outline = chaikin_outline(outlines[AIRFRAME_VARIANT])
    center_y = sum(point[0] for point in outline) / len(outline)
    center_z = sum(point[1] for point in outline) / len(outline)
    count = len(outline)
    # Rim -> shoulder -> dome: the thickness grows smoothly inwards so the side
    # of the fin shades like a curved surface instead of a flat board. The thin
    # outer rim keeps the trailing edge sharp instead of slab-sided.
    layers = [(1.0, 0.012), (0.90, 0.036), (0.72, 0.060), (0.40, 0.074)]
    rings = []
    for scale, half in layers:
        rings.append((half, [
            (center_y + (y - center_y) * scale,
             center_z + (z - center_z) * scale)
            for y, z in outline
        ]))

    root_y = min(point[0] for point in outline)
    # Twin tails cant outboard, but a single centre-line fin must stay vertical.
    cant_map = {"ARCTIC": 0.36, "RAPTOR": 0.22, "PHANTOM": 0.62, "STRIKER": 0.32, "BASTION": 0.24, "CRUCERO": 0.20}
    cant = 0.0 if abs(x_center) < 1e-6 else cant_map.get(AIRFRAME_VARIANT, 0.30) * side

    def place(x, y, z):
        # Sweep the stabilizer outboard as it rises: real twin tails are canted,
        # and the tilt lets the broad faces catch light instead of reading as
        # flat black plates.
        return (x + (y - root_y) * cant, y, z)

    for layer in range(len(rings) - 1):
        half_outer, outer = rings[layer]
        half_inner, inner = rings[layer + 1]
        for index in range(count):
            nxt = (index + 1) % count
            accent = 1 if index == 0 and layer == 0 else 0
            quad(place(x_center - half_outer, outer[index][0], outer[index][1]),
                 place(x_center - half_outer, outer[nxt][0], outer[nxt][1]),
                 place(x_center - half_inner, inner[nxt][0], inner[nxt][1]),
                 place(x_center - half_inner, inner[index][0], inner[index][1]),
                 accent, (-side, 0, 0))
            quad(place(x_center + half_outer, outer[nxt][0], outer[nxt][1]),
                 place(x_center + half_outer, outer[index][0], outer[index][1]),
                 place(x_center + half_inner, inner[index][0], inner[index][1]),
                 place(x_center + half_inner, inner[nxt][0], inner[nxt][1]),
                 accent, (side, 0, 0))

    half_rim, rim = rings[0]
    for index in range(count):
        nxt = (index + 1) % count
        quad(place(x_center - half_rim, rim[index][0], rim[index][1]),
             place(x_center + half_rim, rim[index][0], rim[index][1]),
             place(x_center + half_rim, rim[nxt][0], rim[nxt][1]),
             place(x_center - half_rim, rim[nxt][0], rim[nxt][1]),
             0, (0, 0, 0))

    half_core, core = rings[-1]
    for index in range(count):
        nxt = (index + 1) % count
        triangle(place(x_center - half_core, center_y, center_z),
                 place(x_center - half_core, core[index][0], core[index][1]),
                 place(x_center - half_core, core[nxt][0], core[nxt][1]),
                 0, (-side, 0, 0))
        triangle(place(x_center + half_core, center_y, center_z),
                 place(x_center + half_core, core[nxt][0], core[nxt][1]),
                 place(x_center + half_core, core[index][0], core[index][1]),
                 1, (side, 0, 0))


def add_horizontal_tail(side):
    stations = [
        (0.42, -3.8, -2.35),
        (1.35, -3.65, -2.25),
        (2.55, -3.18, -2.45),
        (3.15, -2.95, -2.83),
    ]
    add_wing(side, stations, 1)


def add_engine(x_center):
    control_sections = [
        (-4.75, 0.31, 0.33),
        (-4.25, 0.47, 0.47),
        (-2.6, 0.51, 0.49),
        (-1.3, 0.43, 0.42),
        (-0.75, 0.40, 0.39),
    ]
    sections = []
    for start, end in zip(control_sections, control_sections[1:]):
        for step in range(3):
            amount = step / 3
            sections.append(tuple(
                start[component] + (end[component] - start[component]) * amount
                for component in range(3)
            ))
    sections.append(control_sections[-1])
    sides = 32
    rings = []
    for z, radius_x, radius_y in sections:
        rings.append([
            (x_center + math.cos(math.tau * i / sides) * radius_x,
             -0.16 + math.sin(math.tau * i / sides) * radius_y, z)
            for i in range(sides)
        ])
    for section in range(len(rings) - 1):
        for index in range(sides):
            nxt = (index + 1) % sides
            material = 1 if index in (0, 1, 10, 11) else 0
            quad(rings[section][index], rings[section][nxt],
                 rings[section + 1][nxt], rings[section + 1][index], material)

    # Rounded nozzle lip: blends the pod into the exhaust instead of a chamfer.
    outer_radius_x, outer_radius_y = sections[0][1], sections[0][2]
    lip_inner = 0.215
    lip_start_z = rings[0][0][2]
    lip_end_z = lip_start_z - 0.085
    lip_steps = 4
    lip_rings = [rings[0]]
    for step in range(1, lip_steps + 1):
        blend = math.sin(math.pi * 0.5 * step / lip_steps)
        radius_x = outer_radius_x + (lip_inner - outer_radius_x) * blend
        radius_y = outer_radius_y + (lip_inner - outer_radius_y) * blend
        z = lip_start_z + (lip_end_z - lip_start_z) * blend
        lip_rings.append([
            (x_center + math.cos(math.tau * index / sides) * radius_x,
             -0.16 + math.sin(math.tau * index / sides) * radius_y, z)
            for index in range(sides)
        ])
    for section in range(len(lip_rings) - 1):
        for index in range(sides):
            nxt = (index + 1) % sides
            quad(lip_rings[section][index], lip_rings[section][nxt],
                 lip_rings[section + 1][nxt], lip_rings[section + 1][index],
                 2 if section == 0 else 1)

    # Recessed exhaust: a short tube and a dark cap, so the nozzle reads deep.
    throat_z = lip_start_z + 0.46
    throat = [
        (x_center + math.cos(math.tau * index / sides) * lip_inner,
         -0.16 + math.sin(math.tau * index / sides) * lip_inner, throat_z)
        for index in range(sides)
    ]
    for index in range(sides):
        nxt = (index + 1) % sides
        quad(lip_rings[-1][index], throat[index], throat[nxt],
             lip_rings[-1][nxt], 1)
        triangle((x_center, -0.16, throat_z), throat[nxt], throat[index],
                 1, (0, 0, -1))

    for index in range(sides):
        nxt = (index + 1) % sides
        triangle((x_center, -0.16, rings[-1][0][2]),
                 rings[-1][index], rings[-1][nxt], 1, (0, 0, 1))


def add_cruiser_engine(x_center=0.0, center_y=-0.12, scale=1.0):
    profiles = [
        (-5.35, 0.78 * scale, 0.72 * scale),
        (-5.12, 1.02 * scale, 0.94 * scale),
        (-4.65, 1.02 * scale, 0.94 * scale),
        (-4.38, 0.72 * scale, 0.68 * scale),
    ]
    sides = 48
    rings = [
        [
            (x_center + math.cos(math.tau * index / sides) * radius_x,
             center_y + math.sin(math.tau * index / sides) * radius_y, z)
            for index in range(sides)
        ]
        for z, radius_x, radius_y in profiles
    ]
    for section in range(len(rings) - 1):
        for index in range(sides):
            nxt = (index + 1) % sides
            quad(rings[section][index], rings[section][nxt],
                 rings[section + 1][nxt], rings[section + 1][index],
                 1 if section == 1 else 0)

    inner_radius = 0.67 * scale
    outlet_z = -5.36
    for index in range(sides):
        nxt = (index + 1) % sides
        angle_a = math.tau * index / sides
        angle_b = math.tau * nxt / sides
        outer_a = rings[0][index]
        outer_b = rings[0][nxt]
        inner_a = (x_center + math.cos(angle_a) * inner_radius,
                   center_y + math.sin(angle_a) * inner_radius, outlet_z)
        inner_b = (x_center + math.cos(angle_b) * inner_radius,
                   center_y + math.sin(angle_b) * inner_radius, outlet_z)
        quad(outer_a, outer_b, inner_b, inner_a, 2, (0, 0, -1))
        triangle((x_center, center_y, -5.30), inner_b, inner_a, 3, (0, 0, -1))


def add_cruiser_modules():
    add_rounded_pod(0, 0.05, -0.36, [
        (-4.65, 0.18, 0.16), (-4.30, 0.78, 0.52),
        (-3.72, 1.28, 0.82), (-2.65, 1.48, 0.91),
        (-0.55, 1.54, 0.94), (1.55, 1.37, 0.82),
        (2.82, 1.04, 0.66), (3.86, 0.67, 0.43),
        (4.48, 0.32, 0.24), (4.72, 0.08, 0.10),
    ])

    for side in (-1, 1):
        footprint = [
            (side * 1.02, -2.35), (side * 3.25, -2.72),
            (side * 5.34, -2.32), (side * 7.22, -1.78),
            (side * 7.90, -1.08), (side * 7.62, 1.24),
            (side * 6.55, 1.88), (side * 4.48, 2.12),
            (side * 2.62, 2.03), (side * 1.05, 1.55),
        ]
        add_deck_plate(footprint, -0.72, 0.36, 0)

        armor_panel = [
            (side * 1.42, -1.82), (side * 3.34, -2.18),
            (side * 5.28, -1.84), (side * 6.94, -1.38),
            (side * 7.30, -0.96), (side * 7.04, 1.14),
            (side * 6.12, 1.58), (side * 4.44, 1.76),
            (side * 2.80, 1.67), (side * 1.42, 1.30),
        ]
        add_deck_plate(armor_panel, 0.36, 0.52, 0)

        add_rounded_pod(side * 2.48, 0.60, -0.25, [
            (-1.82, 0.34, 0.30), (-1.50, 0.57, 0.43),
            (1.32, 0.57, 0.43), (1.72, 0.31, 0.28),
        ])
        for panel_x in (3.85, 5.15, 6.30):
            add_box((side * panel_x, 0.59, -0.10),
                    (0.045, 0.035, 0.66), 1)
        add_box((side * 2.50, 1.08, -0.28), (0.22, 0.055, 1.18), 2)
        for vent in range(4):
            add_box((side * 2.50, 1.14, -0.70 + vent * 0.28),
                    (0.11, 0.025, 0.075), 3 if vent == 0 else 1)

        add_structural_strut(
            (side * 3.02, -0.58, -2.28),
            (side * 4.30, -0.48, -1.18), 0.20, 1, sides=12)
        add_structural_strut(
            (side * 3.10, -0.58, 1.66),
            (side * 4.45, -0.48, 1.20), 0.18, 1, sides=12)

        mount_x = side * 7.20
        add_rounded_pod(mount_x, 0.54, 0.12, [
            (-1.72, 0.15, 0.15), (-1.48, 0.25, 0.23),
            (1.34, 0.25, 0.23), (1.62, 0.16, 0.16),
        ])
        add_launcher_port(mount_x, 0.54, 1.76, 0.12)
        add_box((mount_x, 0.78, 0.12), (0.10, 0.035, 0.72), 2)
        add_box((side * 7.53, 0.54, -0.02), (0.08, 0.08, 0.42), 3)

    add_rounded_pod(0, 0.98, -0.18, [
        (-1.78, 0.94, 0.34), (-1.48, 1.28, 0.50),
        (-0.55, 1.38, 0.57), (0.78, 1.22, 0.50),
        (1.62, 0.86, 0.35),
    ])
    add_box((0, 1.48, -0.05), (0.94, 0.14, 1.04), 1)
    add_box((0, 1.64, 0.03), (0.72, 0.035, 0.72), 3)
    add_box((0, 1.36, 0.94), (0.58, 0.045, 0.14), 2)

    add_vertical_cylinder(0, -1.38, 0.82, 1.78, 0.64, 1, sides=32)
    add_box((0, 1.91, -1.38), (0.82, 0.16, 0.76), 1)
    add_box((0, 2.08, -1.30), (0.64, 0.035, 0.48), 3)
    for side in (-1, 1):
        add_structural_strut((side * 0.60, 1.32, -1.38),
                             (side * 0.92, 1.62, -1.38),
                             0.11, 2, sides=10)

    add_rounded_pod(0, -0.42, -2.78, [
        (-1.20, 0.74, 0.25), (-0.92, 1.04, 0.36),
        (0.70, 1.04, 0.36), (1.02, 0.72, 0.25),
    ])
    add_cruiser_engine(-1.35, -0.20, 0.78)
    add_cruiser_engine(1.35, -0.20, 0.78)
    for side in (-1, 1):
        add_box((side * 1.35, 0.48, -3.92), (0.84, 0.11, 0.20), 2)
        add_box((side * 1.35, 0.64, -3.92), (0.58, 0.035, 0.10), 3)


def add_cockpit():
    sections = [
        (-1.25, 0.30, 0.58, 0.17),
        (-0.55, 0.47, 0.70, 0.24),
        (0.35, 0.52, 0.78, 0.28),
        (1.35, 0.46, 0.82, 0.30),
        (2.25, 0.33, 0.74, 0.27),
        (2.95, 0.18, 0.59, 0.19),
        (3.35, 0.05, 0.45, 0.12),
    ]
    sides = 32
    rings = []
    smooth_sections = []
    for index in range(len(sections) - 1):
        previous = sections[max(0, index - 1)]
        start = sections[index]
        end = sections[index + 1]
        following = sections[min(len(sections) - 1, index + 2)]
        for step in range(4):
            t = step / 4
            t2 = t * t
            t3 = t2 * t
            smooth_sections.append(tuple(
                0.5 * (
                    2 * start[component]
                    + (-previous[component] + end[component]) * t
                    + (2 * previous[component] - 5 * start[component]
                       + 4 * end[component] - following[component]) * t2
                    + (-previous[component] + 3 * start[component]
                       - 3 * end[component] + following[component]) * t3
                )
                for component in range(4)
            ))
    smooth_sections.append(sections[-1])

    for z, width, center_y, height in smooth_sections:
        rings.append([
            (math.cos(math.tau * index / sides) * width,
             center_y + math.copysign(
                 abs(math.sin(math.tau * index / sides)) ** 1.45,
                 math.sin(math.tau * index / sides),
             ) * height,
             z)
            for index in range(sides)
        ])

    for section in range(len(rings) - 1):
        for index in range(sides):
            next_index = (index + 1) % sides
            angle = math.tau * (index + 0.5) / sides
            material = 3 if math.sin(angle) > 0.12 else 1
            if abs(math.sin(angle)) <= 0.12:
                # Canopy sill: dark frame instead of an accent outline, which
                # read as a bright piping line around the glass.
                material = 1
            if section in (0, 1, len(rings) - 2, len(rings) - 1):
                material = 1
            elif section % 12 in (0, 1):
                material = 1 if math.sin(angle) > 0.12 else material
            radial_hint = (math.cos(angle), math.sin(angle), 0)
            quad(rings[section][index], rings[section][next_index],
                 rings[section + 1][next_index], rings[section + 1][index],
                 material, radial_hint)

    for index in range(sides):
        next_index = (index + 1) % sides
        triangle(
            (0, smooth_sections[0][2], smooth_sections[0][0]),
            rings[0][next_index],
            rings[0][index],
            1,
            (0, 0, -1),
        )
        last_section = smooth_sections[-1]
        triangle(
            (0, last_section[2], last_section[0]),
            rings[-1][index],
            rings[-1][next_index],
            1,
            (0, 0, 1),
        )


def add_pylons_and_stores():
    if AIRFRAME_VARIANT in ("BASTION", "CRUCERO"):
        return

    for side in (-1, 1):
        # Wing hardpoints and compact under-wing missiles.
        x = side * 4.15
        stations = AIRFRAMES[AIRFRAME_VARIANT]["wings"]
        _, leading, trailing = sample_wing_station(stations, abs(x))
        _, half_thickness = wing_section(0.45, abs(trailing - leading))
        # Stop the pylon just under the skin so it cannot show through the
        # upper surface as a dark rectangle.
        pylon_top = 0.245 - half_thickness + 0.015
        quad((x - 0.15, 0.04, -0.35), (x + 0.15, 0.04, -0.35),
             (x + 0.15, pylon_top, 0.0), (x - 0.15, pylon_top, 0.0),
             1, (0, 1, 0))
        missile_x = side * 5.2
        ring_specs = [(-0.65, 0.13), (-0.35, 0.18), (1.05, 0.18), (1.42, 0.10)]
        ring_count = 16
        rings = []
        for z, radius in ring_specs:
            rings.append([
                (missile_x + math.cos(math.tau * index / ring_count) * radius,
                 -0.12 + math.sin(math.tau * index / ring_count) * radius, z)
                for index in range(ring_count)
            ])
        for section in range(len(rings) - 1):
            for index in range(ring_count):
                nxt = (index + 1) % ring_count
                quad(rings[section][index], rings[section][nxt],
                     rings[section + 1][nxt], rings[section + 1][index],
                     1 if section == 0 else 0)
        tip = (missile_x, -0.12, 1.62)
        for index in range(ring_count):
            triangle(tip, rings[-1][index], rings[-1][(index + 1) % ring_count],
                     1, (0, 0, 1))


def add_small_details():
    # Panel lines, wing warning bands, antennae and navigation lights.
    for side in (-1, 1):
        add_stripe(side, 1.35, 5.85, 2.45, 0.20, 0.45, 0.34, 2)
        stations = AIRFRAMES[AIRFRAME_VARIANT]["wings"]
        light_x = stations[-1][0] - 0.45
        light_y = wing_surface_height(stations, light_x) + 0.005
        # Flat navigation light inset in the skin, not a vertical spike.
        quad((side * (light_x - 0.12), light_y, -0.02),
             (side * light_x, light_y, -0.13),
             (side * (light_x + 0.12), light_y, -0.02),
             (side * light_x, light_y, 0.09),
             2 if side > 0 else 3, (0, 1, 0))

    if AIRFRAME_VARIANT == "ARCTIC":
        # Reinforced delta-wing roots and a long dorsal sensor spine.
        for side in (-1, 1):
            add_wing_fairing(side, 1.65, 3.55, -1.18, 0.48,
                             0.39, 0.58, 1)
            # Dorsal sensor fairing laid on the hull instead of a thin bright
            # sliver hovering over it.
            quad((side * 0.28, fuselage_top_y(-4.15) + 0.010, -4.15),
                 (side * 0.46, fuselage_top_y(-4.15) + 0.010, -4.15),
                 (side * 0.50, fuselage_top_y(-2.75) + 0.010, -2.75),
                 (side * 0.32, fuselage_top_y(-2.75) + 0.010, -2.75),
                 1, (0, 1, 0))
    elif AIRFRAME_VARIANT == "RAPTOR":
        # A single-engine spine and angular side intakes distinguish the interceptor.
        quad((-0.15, 0.68, -3.2), (0.15, 0.68, -3.2),
             (0.12, 0.92, -1.45), (-0.12, 0.92, -1.45), 1, (0, 1, 0))
        for side in (-1, 1):
            add_wing_fairing(side, 2.05, 3.65, -1.2, 0.42,
                             0.37, 0.55, 1)
            quad((side * 0.43, 0.24, -2.8), (side * 0.60, 0.16, -2.55),
                 (side * 0.60, 0.16, -1.7), (side * 0.43, 0.24, -1.55),
                 2, (side, 0, 0))
    elif AIRFRAME_VARIANT == "PHANTOM":
        # Flush stealth-bay doors and serrated access panels.
        for side in (-1, 1):
            add_wing_fairing(side, 1.75, 3.9, -1.22, 0.46,
                             0.40, 0.57, 1)
            quad((side * 0.34, -0.46, -2.75), (side * 1.05, -0.46, -2.75),
                 (side * 1.38, -0.40, -0.95), (side * 0.42, -0.40, -0.75),
                 1, (0, -1, 0))
            quad((side * 1.15, 0.48, -2.55), (side * 1.34, 0.48, -2.48),
                 (side * 1.48, 0.52, -1.98), (side * 1.25, 0.52, -2.02),
                 3, (0, 1, 0))
    elif AIRFRAME_VARIANT == "STRIKER":
        # Exposed canard actuators and strike-fighter wing hardpoint fairings.
        for side in (-1, 1):
            add_wing_fairing(side, 2.2, 3.8, -1.35, 0.43,
                             0.39, 0.57, 1)
            quad((side * 0.48, 0.42, 1.15), (side * 0.66, 0.36, 1.10),
                 (side * 0.92, 0.78, 1.48), (side * 0.77, 0.84, 1.53),
                 1, (0, 0, 1))
            quad((side * 3.05, 0.42, -1.95), (side * 3.65, 0.36, -1.65),
                 (side * 3.92, 0.34, -1.23), (side * 3.28, 0.43, -1.45),
                 2, (0, 1, 0))
    elif AIRFRAME_VARIANT == "CRUCERO":
        for side in (-1, 1):
            add_wing_fairing(side, 1.3, 3.25, -1.32, 0.54,
                             0.39, 0.67, 1)
            add_wing_surface_stripe(
                side, AIRFRAMES["CRUCERO"]["wings"],
                3.1, 7.75, 0.10, 0.26, 2)
    else:
        # Bastion's silhouette is built from armored launchers and thick wing roots.
        for side in (-1, 1):
            add_wing_fairing(side, 1.5, 3.2, -1.2, 0.58,
                             0.38, 0.62, 1)

    # Twin dorsal stabilizers and a raised spine behind the canopy.
    fin_layouts = {
        "ARCTIC": ((-1.28, -1), (1.28, 1)),
        "RAPTOR": ((0.0, 1),),
        "PHANTOM": ((-1.48, -1), (1.48, 1)),
        "STRIKER": ((0.0, 1),),
        "BASTION": ((-1.65, -1), (1.65, 1)),
        "CRUCERO": ((-1.55, -1), (1.55, 1)),
    }
    for x_center, side in fin_layouts[AIRFRAME_VARIANT]:
        add_vertical_fin(x_center, side)
    for side in (-1, 1):
        add_horizontal_tail(side)

    # Segmented dorsal armour, dark so it reads as structure and not a stripe.
    quad((-0.14, fuselage_top_y(-3.3) + 0.015, -3.3),
         (0.14, fuselage_top_y(-3.3) + 0.015, -3.3),
         (0.11, fuselage_top_y(-1.4) + 0.015, -1.4),
         (-0.11, fuselage_top_y(-1.4) + 0.015, -1.4), 1, (0, 1, 0))
    quad((-0.05, fuselage_top_y(-3.15) + 0.018, -3.15),
         (0.05, fuselage_top_y(-3.15) + 0.018, -3.15),
         (0.035, fuselage_top_y(-2.2) + 0.018, -2.2),
         (-0.035, fuselage_top_y(-2.2) + 0.018, -2.2), 1, (0, 1, 0))


def pack_glb(output_name, aircraft_name):
    positions = [component for vertex in vertices for component in vertex[0]]
    normals = [component for vertex in vertices for component in vertex[1]]
    colors = [component for vertex in vertices for component in vertex[2]]
    uvs = [component for vertex in vertices for component in vertex[3]]

    binary = bytearray()
    buffer_views = []
    accessors = []

    def append_view(data, target):
        while len(binary) % 4:
            binary.append(0)
        offset = len(binary)
        binary.extend(data)
        view = {"buffer": 0, "byteOffset": offset, "byteLength": len(data)}
        if target is not None:
            view["target"] = target
        buffer_views.append(view)
        return len(buffer_views) - 1

    def append_accessor(view_index, component_type, count, kind, minimum=None, maximum=None):
        accessor = {
            "bufferView": view_index,
            "componentType": component_type,
            "count": count,
            "type": kind,
        }
        if minimum is not None:
            accessor["min"] = minimum
            accessor["max"] = maximum
        accessors.append(accessor)
        return len(accessors) - 1

    def floats(values):
        return struct.pack("<" + "f" * len(values), *values)

    position_view = append_view(floats(positions), 34962)
    normal_view = append_view(floats(normals), 34962)
    color_view = append_view(floats(colors), 34962)
    uv_view = append_view(floats(uvs), 34962)
    index_view = append_view(struct.pack("<" + "I" * len(indices), *indices), 34963)

    position_accessor = append_accessor(
        position_view, 5126, len(vertices), "VEC3",
        [min(positions[i::3]) for i in range(3)],
        [max(positions[i::3]) for i in range(3)],
    )
    normal_accessor = append_accessor(normal_view, 5126, len(vertices), "VEC3")
    color_accessor = append_accessor(color_view, 5126, len(vertices), "VEC4")
    uv_accessor = append_accessor(uv_view, 5126, len(vertices), "VEC2")
    index_accessor = append_accessor(
        index_view, 5125, len(indices), "SCALAR", [min(indices)], [max(indices)])

    document = {
        "asset": {"version": "2.0", "generator": "Aero Arena aircraft asset"},
        "scene": 0,
        "scenes": [{"nodes": [0]}],
        "nodes": [{"mesh": 0, "name": aircraft_name}],
        "meshes": [{
            "name": aircraft_name,
            "primitives": [{
                "attributes": {
                    "POSITION": position_accessor,
                    "NORMAL": normal_accessor,
                    "COLOR_0": color_accessor,
                    "TEXCOORD_0": uv_accessor,
                },
                "indices": index_accessor,
                "mode": 4,
            }],
        }],
        "bufferViews": buffer_views,
        "accessors": accessors,
        "buffers": [{"byteLength": len(binary)}],
    }

    json_bytes = json.dumps(document, separators=(",", ":")).encode("utf-8")
    json_bytes += b" " * ((4 - len(json_bytes) % 4) % 4)
    binary.extend(b"\0" * ((4 - len(binary) % 4) % 4))
    total_length = 12 + 8 + len(json_bytes) + 8 + len(binary)
    glb = bytearray(struct.pack("<III", 0x46546C67, 2, total_length))
    glb.extend(struct.pack("<II", len(json_bytes), 0x4E4F534A))
    glb.extend(json_bytes)
    glb.extend(struct.pack("<II", len(binary), 0x004E4942))
    glb.extend(binary)
    (ROOT / output_name).write_bytes(glb)
    print(f"Generated {aircraft_name}: {len(vertices)} vertices, "
          f"{len(indices) // 3} triangles, {len(glb)} bytes")


AIRFRAMES = {
    "ARCTIC": {
        "name": "ArcticInterceptor",
        "file": "ArcticInterceptor.glb",
        # Sleek razor-narrow supersonic dart-delta wings
        "wings": [
            (0.60, 3.65, -3.55),
            (1.65, 2.75, -3.35),
            (3.15, 1.35, -3.05),
            (4.65, -0.15, -2.65),
            (5.75, -1.25, -2.25),
            (6.10, -1.95, -1.95),
        ],
        "engines": (-1.15, 1.15),
    },
    "RAPTOR": {
        "name": "VanguardRaptor",
        "file": "VanguardRaptor.glb",
        # Dramatic Su-47 / Falken FORWARD-SWEPT predator wings!
        "wings": [
            (0.70, 1.95, -3.15),
            (1.85, 2.25, -1.75),
            (3.45, 2.75, -0.15),
            (5.15, 3.20, 1.15),
            (6.45, 3.45, 2.15),
            (7.10, 3.10, 2.75),
        ],
        "canards": [
            (0.35, 3.35, 2.65),
            (0.95, 3.10, 2.45),
            (1.65, 2.65, 2.15),
            (2.05, 2.25, 2.25),
        ],
        "engines": (0.0,),
    },
    "PHANTOM": {
        "name": "SpecterPhantom",
        "file": "SpecterPhantom.glb",
        # Wide B-2 / YF-23 sawtooth stealth flying-wing!
        "wings": [
            (0.55, 4.10, -3.85),
            (2.15, 3.30, -2.15),
            (4.10, 2.20, -2.65),
            (6.15, 0.95, -1.25),
            (7.75, -0.25, -1.65),
            (8.55, -1.15, -1.15),
        ],
        "engines": (-1.45, 1.45),
    },
    "STRIKER": {
        "name": "TempestStriker",
        "file": "TempestStriker.glb",
        # Experimental triple-engine split-tip gull striker with large forward canards!
        "wings": [
            (0.70, 2.65, -3.20),
            (1.90, 2.35, -2.65),
            (3.55, 1.75, -1.85),
            (5.30, 0.95, -1.05),
            (6.45, 0.35, -0.75),
            (6.85, -0.30, -0.30),
        ],
        "engines": (-1.35, 0.0, 1.35),
        "canards": [
            (0.25, 2.65, 1.85),
            (0.95, 2.45, 1.80),
            (1.75, 2.05, 1.50),
            (2.25, 1.52, 1.52),
        ],
    },
    "BASTION": {
        "name": "BastionAssault",
        "file": "BastionAssault.glb",
        "wings": [
            (0.75, 2.7, -3.2),
            (1.75, 2.2, -2.65),
            (3.15, 1.35, -1.7),
            (4.8, 0.62, -0.75),
            (6.35, 0.12, 0.15),
            (7.2, -0.28, 0.35),
        ],
        "engines": (-1.55, 1.55),
    },
    "CRUCERO": {
        "name": "Crucero",
        "file": "Crucero.glb",
        "wings": [
            (0.72, 2.45, -3.55),
            (1.75, 2.35, -3.10),
            (3.25, 2.05, -2.72),
            (5.15, 1.65, -2.30),
            (6.85, 1.12, -1.72),
            (7.85, 0.42, -1.08),
            (8.18, -0.12, -0.70),
        ],
        "engines": (0.0,),
    },
}


def build_aircraft(variant, config):
    global AIRFRAME_VARIANT, vertices, indices
    AIRFRAME_VARIANT = variant
    vertices = []
    indices = []

    if variant == "CRUCERO":
        add_cruiser_modules()
    else:
        add_fuselage()
        lower_wing_material = 0 if variant == "BASTION" else 1
        add_wing(-1, config["wings"], lower_material=lower_wing_material)
        add_wing(1, config["wings"], lower_material=lower_wing_material)
        if "canards" in config:
            add_wing(-1, config["canards"], 2)
            add_wing(1, config["canards"], 2)
        add_cockpit()
        for engine_x in config["engines"]:
            add_engine(engine_x)
        add_pylons_and_stores()
        if variant == "BASTION":
            add_heavy_assault_modules()
        else:
            add_fighter_identity_details()
        add_small_details()
    smooth_vertex_normals()
    pack_glb(config["file"], config["name"])


for airframe_name, airframe_config in AIRFRAMES.items():
    build_aircraft(airframe_name, airframe_config)
