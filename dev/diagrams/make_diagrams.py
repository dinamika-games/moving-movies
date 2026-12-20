"""Draw the stick-figure diagrams of the README (docs/*.svg).

Usage: python3 dev/diagrams/make_diagrams.py

Writes docs/how_it_works.svg (the sofa, the camera, the movie screen in slices),
docs/setup_tv.svg (seen from the side: the sofa, a TV set and the laptop in front of it,
looking at the viewers), docs/setup_phone.svg (the same with a phone on a stand in front of
the sofa, paired with the movie computer by a QR code and linked over Wi-Fi) and docs/exercises.svg (every exercise: the resting pose faint, the
active pose dark, the moving parts red). The figures are built from joint angles, so they all share one body.
"""

import math
from pathlib import Path

DOCS = Path(__file__).resolve().parents[2] / "docs"

INK = "#3d4252"
GHOST = "#c3c6cf"
MOVE = "#c8302c"
PAPER = "#f6f3ec"
SOFA = "#d9ccb4"
SOFA_DARK = "#b9a888"
RING_ON = "#6b6f7a"
RING_OFF = "#dcdde2"
FONT = 'font-family="Helvetica, Arial, sans-serif"'


def pt(x: float, y: float) -> str:
    return f"{x:.1f},{y:.1f}"


def line(a, b, color, width=4.0) -> str:
    return (
        f'<line x1="{a[0]:.1f}" y1="{a[1]:.1f}" x2="{b[0]:.1f}" y2="{b[1]:.1f}" '
        f'stroke="{color}" stroke-width="{width}" stroke-linecap="round"/>'
    )


def polyline(points, color, width=4.0) -> str:
    return (
        f'<polyline points="{" ".join(pt(*p) for p in points)}" fill="none" stroke="{color}" '
        f'stroke-width="{width}" stroke-linecap="round" stroke-linejoin="round"/>'
    )


def head(c, r, color, width=4.0, fill=PAPER) -> str:
    return f'<circle cx="{c[0]:.1f}" cy="{c[1]:.1f}" r="{r}" fill="{fill}" stroke="{color}" stroke-width="{width}"/>'


def text(x, y, s, size=15, color=INK, anchor="middle", weight="normal") -> str:
    return (
        f'<text x="{x:.1f}" y="{y:.1f}" font-size="{size}" fill="{color}" text-anchor="{anchor}" '
        f'font-weight="{weight}">{s}</text>'
    )


def polar(origin, length, angle_deg):
    """A point `length` away from `origin`; 0° points down, positive angles to the right."""
    a = math.radians(angle_deg)
    return (origin[0] + length * math.sin(a), origin[1] + length * math.cos(a))


def ring(c, r, fraction, segments=12) -> str:
    """The movement ring of the feedback screen: lit segments clockwise from the top."""
    out = []
    lit = round(fraction * segments)
    step = 360 / segments
    for i in range(segments):
        a0 = math.radians(-90 + i * step + 4)
        a1 = math.radians(-90 + (i + 1) * step - 4)
        ro, ri = r, r * 0.6
        p = [
            (c[0] + ro * math.cos(a0), c[1] + ro * math.sin(a0)),
            (c[0] + ro * math.cos(a1), c[1] + ro * math.sin(a1)),
            (c[0] + ri * math.cos(a1), c[1] + ri * math.sin(a1)),
            (c[0] + ri * math.cos(a0), c[1] + ri * math.sin(a0)),
        ]
        out.append(
            f'<path d="M{pt(*p[0])} A{ro},{ro} 0 0 1 {pt(*p[1])} L{pt(*p[2])} '
            f'A{ri},{ri} 0 0 0 {pt(*p[3])} Z" fill="{RING_ON if i < lit else RING_OFF}"/>'
        )
    return "".join(out)


def arrow(a, b, color=MOVE, bend=0.0) -> str:
    """A (curved) arrow from a to b."""
    mx, my = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2
    dx, dy = b[0] - a[0], b[1] - a[1]
    cx, cy = mx - dy * bend, my + dx * bend
    return (
        f'<path d="M{pt(*a)} Q{pt(cx, cy)} {pt(*b)}" fill="none" stroke="{color}" stroke-width="3" '
        f'marker-end="url(#arrow)"/>'
    )


def front(x, y, color, arms=((10, 5), (10, 5)), head_dx=0.0, head_tilt=0.0, moving=(), width=4.0, legs=True):
    """A person seated, seen from the front. `arms` gives (upper, lower) angles per arm, from
    hanging down, outwards positive; `moving` names the parts drawn red."""
    sh_y = y - 62
    left_s, right_s = (x - 19, sh_y), (x + 19, sh_y)
    out = []

    def c(part):
        return MOVE if part in moving and color == INK else color

    if legs:
        for side in (-1, 1):
            hip = (x + side * 11, y)
            knee = (x + side * 17, y + 14)
            foot = (x + side * 19, y + 54)
            out.append(polyline([hip, knee, foot], c("legs"), width))
        out.append(line((x - 11, y), (x + 11, y), color, width))
    out.append(line((x, y), (x, sh_y), color, width))
    out.append(line(left_s, right_s, color, width))
    for side, s, (upper, lower) in ((-1, left_s, arms[0]), (1, right_s, arms[1])):
        elbow = polar(s, 28, side * upper)
        wrist = polar(elbow, 26, side * lower)
        out.append(line(s, elbow, c("upper"), width))
        out.append(line(elbow, wrist, c("lower"), width))
    neck = (x, sh_y - 6)
    out.append(line((x, sh_y), neck, color, width))
    hc = polar(neck, 15, 180 - head_tilt)
    out.append(head((hc[0] + head_dx, hc[1]), 12, c("head"), width))
    return "".join(out)


def side(x, y, color, torso=0.0, thigh=0.0, shin=0.0, arm=(15, 40), moving=(), width=4.0):
    """A person seated, seen from the side, facing right. `torso`: forward lean in degrees;
    `thigh`: lift above horizontal; `shin`: forward swing from hanging; `arm`: (upper, lower)
    forward angles from hanging."""
    out = []

    def c(part):
        return MOVE if part in moving and color == INK else color

    hip = (x, y)
    shoulder = polar(hip, 62, 180 - torso)
    knee = (x + 44 * math.cos(math.radians(thigh)), y - 44 * math.sin(math.radians(thigh)))
    foot = polar(knee, 44, shin)
    out.append(line(hip, knee, c("thigh"), width))
    out.append(line(knee, foot, c("shin"), width))
    out.append(line(hip, shoulder, c("torso"), width))
    elbow = polar(shoulder, 28, arm[0] + torso * 0.3)
    wrist = polar(elbow, 26, arm[1] + torso * 0.3)
    out.append(line(shoulder, elbow, c("upper"), width))
    out.append(line(elbow, wrist, c("lower"), width))
    neck = polar(hip, 68, 180 - torso)
    out.append(line(shoulder, neck, c("torso"), width))
    out.append(head(polar(hip, 83, 180 - torso * 1.15), 12, c("head"), width))
    return "".join(out)


def sofa_side(x, y) -> str:
    return (
        f'<rect x="{x - 34}" y="{y + 3}" width="70" height="16" rx="6" fill="{SOFA}"/>'
        f'<rect x="{x - 44}" y="{y - 58}" width="14" height="77" rx="6" fill="{SOFA_DARK}"/>'
    )


def svg(width, height, title, body) -> str:
    return (
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" '
        f'viewBox="0 0 {width} {height}" {FONT}>\n'
        f"  <title>{title}</title>\n"
        '  <defs><marker id="arrow" viewBox="0 0 10 10" refX="8" refY="5" markerWidth="6" markerHeight="6" '
        f'orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="{MOVE}"/></marker></defs>\n'
        f'  <rect width="{width}" height="{height}" fill="{PAPER}"/>\n  '
        + "\n  ".join(body)
        + "\n</svg>\n"
    )


def how_it_works() -> str:
    body = []
    # The movie screen: a simple landscape, in three slices; the third person sits still.
    sx, sy, sw, sh = 150, 50, 600, 210
    body.append(text(sx + sw / 2, 34, "The movie screen: one slice per person, in seat order", 17, weight="bold"))
    body.append(f'<rect x="{sx}" y="{sy}" width="{sw}" height="{sh}" fill="#8fc3e8"/>')
    body.append(f'<circle cx="{sx + 470}" cy="{sy + 55}" r="28" fill="#f7d65a"/>')
    body.append(
        f'<path d="M{sx},{sy + 150} Q{sx + 120},{sy + 95} {sx + 260},{sy + 145} T{sx + sw},{sy + 135} '
        f'L{sx + sw},{sy + sh} L{sx},{sy + sh} Z" fill="#7cbf6b"/>'
    )
    body.append(
        f'<path d="M{sx},{sy + 185} Q{sx + 200},{sy + 150} {sx + 380},{sy + 182} T{sx + sw},{sy + 175} '
        f'L{sx + sw},{sy + sh} L{sx},{sy + sh} Z" fill="#5da04f"/>'
    )
    body.append(f'<rect x="{sx + 400}" y="{sy}" width="200" height="{sh}" fill="#000" fill-opacity="0.82"/>')
    for i in (1, 2):
        body.append(line((sx + 200 * i, sy), (sx + 200 * i, sy + sh), "#ffffff", 2))
    body.append(f'<rect x="{sx}" y="{sy}" width="{sw}" height="{sh}" fill="none" stroke="{INK}" stroke-width="5"/>')
    for i, label in enumerate(("bright", "bright", "dimmed")):
        body.append(text(sx + 100 + 200 * i, sy + 32, str(i + 1), 26, "#ffffff", weight="bold"))
        body.append(text(sx + 100 + 200 * i, sy + 56, label, 15, "#ffffff"))

    # What the camera of the laptop sees: the whole sofa.
    cam = (850, 367)
    body.append(
        f'<polygon points="{pt(*cam)} {pt(sx - 20, 330)} {pt(sx - 20, 560)}" fill="#5fd3e6" '
        'fill-opacity="0.13" stroke="#2a8fa3" stroke-opacity="0.5" stroke-dasharray="7 5"/>'
    )

    # The sofa with three people, each with their movement ring.
    body.append(f'<rect x="{sx - 10}" y="458" width="{sw + 20}" height="30" rx="10" fill="{SOFA}"/>')
    body.append(f'<rect x="{sx - 10}" y="350" width="{sw + 20}" height="40" rx="10" fill="{SOFA_DARK}" opacity="0.5"/>')
    people = [
        (sx + 100, ((90, 92), (90, 92)), ("upper", "lower"), 1.0, "flaps the wings"),
        (sx + 300, ((10, 5), (10, 5)), ("legs",), 0.6, "lifts the knees"),
        (sx + 500, ((10, 5), (10, 5)), (), 0.0, "sits still for 20 s"),
    ]
    for x, arms, moving, fill, caption in people:
        y = 462
        if "legs" in moving:
            # A knee raised: drawn as the left leg pulled up.
            body.append(front(x, y, INK, arms, legs=False))
            body.append(polyline([(x + 11, y), (x + 17, y + 14), (x + 19, y + 54)], INK, 4))
            body.append(polyline([(x - 11, y), (x - 16, y - 24), (x - 19, y + 16)], MOVE, 4))
            body.append(line((x - 11, y), (x + 11, y), INK, 4))
            body.append(arrow((x - 40, y + 18), (x - 40, y - 26), bend=0.0))
        else:
            body.append(front(x, y, INK, arms, moving=moving))
        if "upper" in moving:
            body.append(front(x, y, GHOST, ((10, 5), (10, 5)), legs=False, width=3))
            body.append(front(x, y, INK, arms, moving=moving))
            body.append(arrow((x - 64, y - 20), (x - 62, y - 62), bend=-0.3))
            body.append(arrow((x + 64, y - 20), (x + 62, y - 62), bend=0.3))
        body.append(ring((x, y - 40), 13, fill))
        body.append(text(x, 545, caption, 15))
        # Who gets which slice.
        body.append(
            f'<line x1="{x:.1f}" y1="{sy + sh + 8}" x2="{x:.1f}" y2="366" stroke="{INK}" '
            'stroke-width="1.5" stroke-dasharray="5 5"/>'
        )

    # The laptop with the camera and the dark feedback.
    lx, ly = 790, 360
    body.append(f'<rect x="{lx}" y="{ly}" width="120" height="78" rx="6" fill="#20232b" stroke="{INK}" stroke-width="3"/>')
    body.append(f'<polygon points="{lx - 10},{ly + 78} {lx + 130},{ly + 78} {lx + 140},{ly + 90} {lx - 20},{ly + 90}" fill="{INK}"/>')
    body.append(f'<circle cx="{lx + 60}" cy="{ly + 7}" r="3" fill="#5fd3e6"/>')
    for i, f in enumerate((1.0, 0.6, 0.0)):
        body.append(ring((lx + 25 + 35 * i, ly + 42), 11, f))
    body.append(text(lx + 60, ly + 112, "laptop: camera and", 14))
    body.append(text(lx + 60, ly + 130, "a dark feedback screen", 14))
    body.append(text(lx + 60, ly - 30, "the camera", 14, "#2a8fa3"))
    body.append(text(lx + 60, ly - 13, "sees everyone", 14, "#2a8fa3"))

    body.append(
        text(
            450,
            585,
            "Each move fills the person's ring; without moving it empties in 15 s, then their slice fades to dark.",
            15,
        )
    )
    return svg(
        960,
        605,
        "How Moving Movies works: three people on a sofa in front of a laptop camera; "
        "the movie screen is split into one slice per person, and the slice of the person "
        "who sits still is dimmed",
        body,
    )


def exercises() -> str:
    body = [text(480, 34, "The exercises (resting pose grey, the move dark, the moving parts red)", 17, weight="bold")]
    rest_front = ((10, 5), (10, 5))
    panels = []

    def panel(col, row, title, detail, draw):
        x0, y0 = 20 + col * 235, 55 + row * 265
        panels.append(f'<rect x="{x0}" y="{y0}" width="220" height="250" rx="12" fill="#ffffff" stroke="#e2ddd2"/>')
        panels.append(draw(x0 + 110, y0 + 150))
        panels.append(text(x0 + 110, y0 + 222, title, 16, weight="bold"))
        panels.append(text(x0 + 110, y0 + 241, detail, 12, "#6b6f7a"))

    panel(
        0, 0, "Arm lift / pull-up", "elbows lift, then down",
        lambda x, y: front(x, y, GHOST, rest_front, width=3)
        + front(x, y, INK, ((150, 175), (150, 175)), moving=("upper", "lower"))
        + arrow((x - 58, y - 25), (x - 50, y - 105), bend=-0.2),
    )
    panel(
        1, 0, "Wing flap", "elbows up to the side",
        lambda x, y: front(x, y, GHOST, rest_front, width=3)
        + front(x, y, INK, ((90, 95), (90, 95)), moving=("upper", "lower"))
        + arrow((x - 40, y - 5), (x - 72, y - 52), bend=-0.3)
        + arrow((x + 40, y - 5), (x + 72, y - 52), bend=0.3),
    )
    panel(
        2, 0, "Arm stretch", "hands in, then wide out",
        lambda x, y: front(x, y, GHOST, ((20, 120), (20, 120)), width=3)
        + front(x, y, INK, ((80, 85), (80, 85)), moving=("upper", "lower"))
        + arrow((x - 20, y - 70), (x - 78, y - 70))
        + arrow((x + 20, y - 70), (x + 78, y - 70)),
    )
    panel(
        3, 0, "Head left and right", "turn, shift or tilt",
        lambda x, y: front(x, y, GHOST, rest_front, width=3)
        + front(x, y, INK, rest_front, head_dx=-9, head_tilt=-22, moving=("head",))
        + arrow((x - 32, y - 102), (x + 32, y - 102), bend=-0.35),
    )
    panel(
        0, 1, "Knee lift", "a knee up, then down",
        lambda x, y: sofa_side(x - 15, y)
        + side(x - 15, y, GHOST, width=3)
        + side(x - 15, y, INK, thigh=35, shin=-5, moving=("thigh", "shin"))
        + arrow((x + 50, y + 25), (x + 45, y - 25), bend=0.2),
    )
    panel(
        1, 1, "Leg stretch", "lower legs forward (theraband)",
        lambda x, y: sofa_side(x - 25, y)
        + side(x - 25, y, GHOST, width=3)
        + side(x - 25, y, INK, shin=70, moving=("shin",))
        + arrow((x + 25, y + 55), (x + 75, y + 25), bend=0.3),
    )
    panel(
        2, 1, "Crunch / sit-up", "curl forward, then back up",
        lambda x, y: sofa_side(x - 25, y)
        + side(x - 25, y, GHOST, width=3)
        + side(x - 25, y, INK, torso=42, arm=(60, 80), moving=("torso", "head"))
        + arrow((x - 20, y - 95), (x + 30, y - 70), bend=0.3),
    )
    body.extend(panels)
    body.append(text(822, 140 + 265, "Any of them counts,", 15, anchor="middle"))
    body.append(text(822, 160 + 265, "mixed as you like.", 15, anchor="middle"))
    body.append(text(822, 190 + 265, "Hidden arms or legs", 15, anchor="middle"))
    body.append(text(822, 210 + 265, "are fine: each move", 15, anchor="middle"))
    body.append(text(822, 230 + 265, "needs only its own joints.", 15, anchor="middle"))
    return svg(960, 590, "The exercises of Moving Movies as stick figures", body)


def side_left(x, y, color, **kwargs) -> str:
    """A seated person seen from the side, facing left (mirrored around x)."""
    return f'<g transform="translate({2 * x},0) scale(-1,1)">{side(x, y, color, **kwargs)}</g>'


def sofa_with_viewers(sx, floor) -> list[str]:
    """The sofa seen from the side, with two people facing right; one flaps the wings, the other lifts a knee."""
    body = [
        f'<rect x="{sx - 110}" y="{floor - 120}" width="250" height="50" rx="12" fill="{SOFA}"/>',
        f'<rect x="{sx - 125}" y="{floor - 250}" width="40" height="180" rx="14" fill="{SOFA_DARK}"/>',
        f'<rect x="{sx - 100}" y="{floor - 70}" width="14" height="70" fill="{SOFA_DARK}"/>',
        f'<rect x="{sx + 115}" y="{floor - 70}" width="14" height="70" fill="{SOFA_DARK}"/>',
    ]
    hip_y = floor - 125
    body.append(side(sx - 40, hip_y, GHOST, width=3))
    body.append(side(sx - 40, hip_y, INK, arm=(110, 120), moving=("upper", "lower")))
    body.append(arrow((sx - 20, hip_y - 20), (sx + 5, hip_y - 75), bend=-0.3))
    body.append(side(sx + 40, hip_y, INK, thigh=30, shin=-5, moving=("thigh", "shin")))
    body.append(text(sx + 5, floor + 35, "the viewers on the sofa", 15))
    return body


def tv_set(tx, floor) -> list[str]:
    """The TV set on its stand, seen from the side, its picture facing left."""
    return [
        f'<rect x="{tx - 50}" y="{floor - 90}" width="140" height="90" rx="4" fill="{SOFA_DARK}"/>',
        f'<rect x="{tx + 5}" y="{floor - 290}" width="22" height="200" rx="4" fill="#20232b"/>',
        f'<rect x="{tx - 2}" y="{floor - 102}" width="36" height="12" fill="{INK}"/>',
        text(tx + 20, floor + 35, "TV (movie screen)", 15),
    ]


def setup_tv() -> str:
    body = [text(480, 34, "With a TV set: the laptop stands in front of it and looks at the viewers", 17, weight="bold")]
    floor = 470
    body.append(f'<rect x="0" y="{floor}" width="960" height="70" fill="#e9e3d6"/>')
    body.append(line((20, floor), (940, floor), INK, 3))

    sx = 150
    body += sofa_with_viewers(sx, floor)
    tx = 800
    body += tv_set(tx, floor)

    # The laptop on a stool in front of the TV, its screen and camera towards the sofa.
    lx = 600
    body.append(f'<rect x="{lx - 40}" y="{floor - 110}" width="80" height="12" rx="3" fill="{SOFA_DARK}"/>')
    body.append(line((lx - 30, floor - 98), (lx - 38, floor), SOFA_DARK, 8))
    body.append(line((lx + 30, floor - 98), (lx + 38, floor), SOFA_DARK, 8))
    body.append(f'<rect x="{lx - 30}" y="{floor - 118}" width="62" height="8" rx="2" fill="{INK}"/>')
    # The hinge at the back (towards the TV); the screen leans back and faces the sofa.
    lid_top = (lx + 46, floor - 172)
    body.append(line((lx + 30, floor - 116), lid_top, INK, 7))
    cam = (lid_top[0] - 5, lid_top[1] + 6)
    body.append(f'<circle cx="{cam[0]:.1f}" cy="{cam[1]:.1f}" r="4" fill="#5fd3e6"/>')
    # Its field of view towards the viewers.
    body.append(
        f'<polygon points="{pt(*cam)} {pt(sx - 60, floor - 290)} {pt(sx - 60, floor - 40)}" fill="#5fd3e6" '
        'fill-opacity="0.13" stroke="#2a8fa3" stroke-opacity="0.5" stroke-dasharray="7 5"/>'
    )
    body.append(text(lx - 10, floor + 35, "laptop: camera + dark feedback", 15))
    body.append(text(lx - 150, floor - 215, "the camera looks at the viewers", 14, "#2a8fa3"))
    # The HDMI cable to the TV.
    body.append(
        f'<path d="M{lx + 34},{floor - 114} C{lx + 90},{floor - 114} {tx - 40},{floor - 40} {tx - 50},{floor - 40}" '
        f'fill="none" stroke="{INK}" stroke-width="2.5" stroke-dasharray="2 4"/>'
    )
    body.append(text(lx + 110, floor - 70, "HDMI", 13, "#6b6f7a"))
    body.append(
        text(
            480,
            575,
            "Keep the laptop below the TV picture, about 2–3 m from the sofa, so that everyone is in view.",
            15,
        )
    )
    return svg(
        960,
        595,
        "Seen from the side: viewers on a sofa, a TV set on the right, and the laptop on a stool "
        "in front of the TV, its camera looking at the viewers and an HDMI cable to the TV",
        body,
    )


def qr_glyph(x, y, size) -> list[str]:
    """A QR code look-alike: the three finder squares and a fixed scatter of modules."""
    n = 21
    m = size / n
    out = [f'<rect x="{x - m:.1f}" y="{y - m:.1f}" width="{size + 2 * m:.1f}" height="{size + 2 * m:.1f}" fill="white"/>']
    for fx, fy in ((0, 0), (n - 7, 0), (0, n - 7)):
        out.append(f'<rect x="{x + fx * m:.1f}" y="{y + fy * m:.1f}" width="{7 * m:.1f}" height="{7 * m:.1f}" fill="{INK}"/>')
        out.append(f'<rect x="{x + (fx + 1) * m:.1f}" y="{y + (fy + 1) * m:.1f}" width="{5 * m:.1f}" height="{5 * m:.1f}" fill="white"/>')
        out.append(f'<rect x="{x + (fx + 2) * m:.1f}" y="{y + (fy + 2) * m:.1f}" width="{3 * m:.1f}" height="{3 * m:.1f}" fill="{INK}"/>')
    seed = 12345
    for j in range(n):
        for i in range(n):
            if (i < 8 and j < 8) or (i >= n - 8 and j < 8) or (i < 8 and j >= n - 8):
                continue
            seed = (seed * 1103515245 + 12345) % 2**31
            if seed % 5 < 2:
                out.append(f'<rect x="{x + i * m:.1f}" y="{y + j * m:.1f}" width="{m:.1f}" height="{m:.1f}" fill="{INK}"/>')
    return out


def wifi(c, color="#2a8fa3") -> str:
    """The Wi-Fi sign: a dot and three arcs above it."""
    out = [f'<circle cx="{c[0]:.1f}" cy="{c[1]:.1f}" r="3.5" fill="{color}"/>']
    for r in (9, 17, 25):
        a = math.radians(45)
        p0 = (c[0] - r * math.sin(a), c[1] - r * math.cos(a))
        p1 = (c[0] + r * math.sin(a), c[1] - r * math.cos(a))
        out.append(
            f'<path d="M{pt(*p0)} A{r},{r} 0 0 1 {pt(*p1)}" fill="none" stroke="{color}" stroke-width="3.5" stroke-linecap="round"/>'
        )
    return "".join(out)


def setup_phone() -> str:
    body = [text(480, 34, "With a phone: it stands in front of the sofa, the computer dims the movie", 17, weight="bold")]
    floor = 470
    body.append(f'<rect x="0" y="{floor}" width="960" height="70" fill="#e9e3d6"/>')
    body.append(line((20, floor), (940, floor), INK, 3))

    sx = 150
    body += sofa_with_viewers(sx, floor)
    tx = 840
    body += tv_set(tx, floor)

    # The phone upright on a small tripod, its screen and front camera towards the sofa.
    px = 410
    top = floor - 230
    body.append(line((px, floor - 140), (px - 26, floor), INK, 3))
    body.append(line((px, floor - 140), (px + 26, floor), INK, 3))
    body.append(line((px, floor - 140), (px, floor), INK, 3))
    body.append(f'<rect x="{px - 6}" y="{top}" width="12" height="92" rx="4" fill="#20232b"/>')
    body.append(f'<rect x="{px - 6}" y="{top + 4}" width="4" height="84" fill="#5d6a86"/>')
    cam = (px - 7, top + 10)
    body.append(f'<circle cx="{cam[0]:.1f}" cy="{cam[1]:.1f}" r="4" fill="#5fd3e6"/>')
    body.append(
        f'<polygon points="{pt(*cam)} {pt(sx - 60, floor - 290)} {pt(sx - 60, floor - 40)}" fill="#5fd3e6" '
        'fill-opacity="0.13" stroke="#2a8fa3" stroke-opacity="0.5" stroke-dasharray="7 5"/>'
    )
    body.append(text(px, floor + 35, "phone: camera + feedback", 15))
    body.append(text(px - 135, floor - 262, "it finds the poses in its browser", 14, "#2a8fa3"))

    # The movie computer on a low table next to the TV, connected to it by HDMI.
    lx = 640
    body.append(f'<rect x="{lx - 45}" y="{floor - 80}" width="90" height="12" rx="3" fill="{SOFA_DARK}"/>')
    body.append(line((lx - 35, floor - 68), (lx - 42, floor), SOFA_DARK, 8))
    body.append(line((lx + 35, floor - 68), (lx + 42, floor), SOFA_DARK, 8))
    body.append(f'<rect x="{lx - 30}" y="{floor - 88}" width="62" height="8" rx="2" fill="{INK}"/>')
    lid_top = (lx - 40, floor - 144)
    body.append(line((lx - 28, floor - 86), lid_top, INK, 7))
    body.append(text(lx, floor + 35, "computer: dims the movie", 15))
    body.append(
        f'<path d="M{lx + 34},{floor - 84} C{lx + 90},{floor - 84} {tx - 40},{floor - 40} {tx - 50},{floor - 40}" '
        f'fill="none" stroke="{INK}" stroke-width="2.5" stroke-dasharray="2 4"/>'
    )
    body.append(text(lx + 118, floor - 100, "HDMI", 13, "#6b6f7a"))

    # Pairing: the computer shows a QR code, the phone scans it once.
    qx, qy, qs = lx - 40, floor - 300, 84
    body.append(
        f'<rect x="{qx - 14}" y="{qy - 30}" width="{qs + 28}" height="{qs + 44}" rx="8" fill="white" '
        f'stroke="{INK}" stroke-width="2"/>'
    )
    body.append(text(qx + qs / 2, qy - 12, "pairing", 13))
    body += qr_glyph(qx, qy, qs)
    body.append(line((qx + qs / 2, qy + qs + 14), (lid_top[0] + 2, lid_top[1] - 4), "#9aa0ad", 2))
    body.append(arrow((qx - 18, qy + qs / 2), (px + 14, top - 6), bend=0.25))
    body.append(text(qx - 26, qy - 6, "1. scan the code once", 14, MOVE, anchor="end"))

    # The Wi-Fi link: poses from the phone, energy back for the rings.
    a, b = (px + 12, top + 50), (lx - 46, floor - 120)
    body.append(
        f'<path d="M{pt(*a)} Q{pt((a[0] + b[0]) / 2, a[1] + 10)} {pt(*b)}" fill="none" stroke="#2a8fa3" '
        'stroke-width="3" stroke-dasharray="9 6"/>'
    )
    mid = ((a[0] + b[0]) / 2, (a[1] + b[1]) / 2 - 4)
    body.append(wifi((mid[0], mid[1] - 14)))
    body.append(text(mid[0], mid[1] + 26, "2. Wi-Fi: poses →", 14, "#2a8fa3"))
    body.append(text(mid[0], mid[1] + 44, "← energy for the rings", 14, "#2a8fa3"))
    body.append(
        text(
            480,
            575,
            "Both on the same Wi-Fi. The phone stands about 2–3 m from the sofa, so that everyone is in view.",
            15,
        )
    )
    return svg(
        960,
        595,
        "Seen from the side: viewers on a sofa, a phone on a small tripod in front of them looking at "
        "them, a computer that shows a QR code to pair the phone and dims the movie on the TV over "
        "HDMI, and the Wi-Fi link between the phone and the computer",
        body,
    )


def main() -> None:
    DOCS.mkdir(exist_ok=True)
    (DOCS / "how_it_works.svg").write_text(how_it_works(), encoding="utf-8")
    (DOCS / "setup_tv.svg").write_text(setup_tv(), encoding="utf-8")
    (DOCS / "setup_phone.svg").write_text(setup_phone(), encoding="utf-8")
    (DOCS / "exercises.svg").write_text(exercises(), encoding="utf-8")
    print(f"Wrote the diagrams to {DOCS}")


if __name__ == "__main__":
    main()
