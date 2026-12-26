"""Draws the site's artwork: a land of flat-shaded triangles at dusk, with cottages, two moons, a portal and a lifestone.

The land is made up here, from sums of waves. Nothing comes from the game's files.

    python3 tools/site-artwork.py site/assets/images

It writes four SVG files:
    dereth.svg     the land and the sky, which stand still
    lights.svg     the portal and the lifestone, which move. It has the same size, and lies over the land
    lifestone.svg  the lifestone alone, for the site's title
    icon.svg       the same on a dark square, for the browser's tab
"""
import math
import os
import random
import sys

WIDTH, HEIGHT = 1600, 640
HORIZON = 330                               # where the horizon is on the picture, from its top
FOCUS = 760                                 # the larger, the narrower the view
EYE = 2.7                                   # how high the camera stands
YAW = 0.47                                  # the land's grid lies askew to the camera, so that no line of it runs straight away
COS, SIN = math.cos(YAW), math.sin(YAW)
PORTAL = (-7.5, 8.4)                        # places are x to the right and z away from the camera, in cells of the land
LIFESTONE = (7.2, 7.9)

random.seed(7)


def rgb(code):
    return tuple(int(code[i:i + 2], 16) for i in (1, 3, 5))


def code(color):
    return '#%02x%02x%02x' % tuple(max(0, min(255, round(v))) for v in color)


def mix(a, b, t):
    return tuple(x + (y - x) * t for x, y in zip(a, b))


def smooth(a, b, x):
    t = max(0, min(1, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


GRASS = [rgb('#2f4a35'), rgb('#3d5a3a'), rgb('#4a6440'), rgb('#54663f')]
ROCK, SNOW = rgb('#5b5470'), rgb('#b9b3cf')
HAZE, SHADE = rgb('#6a4a78'), rgb('#1a2230')
PORTAL_LIGHT, LIFESTONE_LIGHT = rgb('#a46bff'), rgb('#5cc3ff')


# ---------------------------------------------------------------- the land

def seen_from_camera(x, z):
    return x * COS - z * SIN, x * SIN + z * COS


bumps = {}


def height(ix, iz):
    """The height of a corner of the grid."""
    x, z = seen_from_camera(ix + 0.4, iz + 0.3)
    h = 0.55 * (math.sin(x * .31 + 1.3) * math.cos(z * .27 + .4) + .55 * math.sin(x * .71 + z * .43 + 2.1)
                + .35 * math.cos(x * 1.37 - z * .91) + .22 * math.sin(x * 2.3 + z * 1.9))
    far = smooth(15, 30, z)
    h += far * (2.2 + 3.6 * abs(math.sin(x * .21 + .9)) ** 1.5 + 2.4 * abs(math.sin(x * .53 + z * .2)) ** 2 + 1.2 * abs(math.sin(x * 1.3 + z)))
    h -= (1 - smooth(3, 9, z)) * .5
    if (ix, iz) not in bumps:
        bumps[ix, iz] = random.uniform(-.22, .22) * (1 + far * 2.2)
    h += bumps[ix, iz]
    # A level place each for the portal and the lifestone.
    h *= 1 - .85 * math.exp(-((x - PORTAL[0]) ** 2 / 16 + (z - PORTAL[1]) ** 2 / 9))
    h *= 1 - .85 * math.exp(-((x - LIFESTONE[0]) ** 2 / 12 + (z - LIFESTONE[1]) ** 2 / 8))
    return h


def on_picture(x, y, z):
    depth = z + 2.6
    return WIDTH / 2 + FOCUS * x / depth, HORIZON + FOCUS * (EYE - y) / depth * .62


def on_ground(x, z):
    """The point of the picture where something stands on the land."""
    gx, gz = x * COS + z * SIN - .4, -x * SIN + z * COS - .3
    i, j = math.floor(gx), math.floor(gz)
    u, v = gx - i, gz - j
    y = (height(i, j) * (1 - u) + height(i + 1, j) * u) * (1 - v) + (height(i, j + 1) * (1 - u) + height(i + 1, j + 1) * u) * v
    return on_picture(x, y, z)


def shade(a, b, c, grass):
    """The color of a triangle: grass, rock or snow, by the light on it, with haze far off."""
    u, v = [b[i] - a[i] for i in range(3)], [c[i] - a[i] for i in range(3)]
    n = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
    length = math.sqrt(sum(k * k for k in n)) or 1
    n = tuple(k / length * (1 if n[1] >= 0 else -1) for k in n)
    light = max(0, n[0] * -.5485 + n[1] * .6183 + n[2] * -.5585)
    x, y, z = ((a[i] + b[i] + c[i]) / 3 for i in range(3))
    color = mix(grass, ROCK, min(1, max(smooth(.86, .62, n[1]) if n[1] < .86 else 0, smooth(1.8, 3.6, y) * .9)))
    color = mix(color, SNOW, smooth(4.6, 6.4, y) * .8)
    color = tuple(k * (.34 + .86 * light) for k in color)
    color = mix(color, SHADE, .3 * (1 - smooth(2, 9, z)))
    color = mix(color, HAZE, .8 * smooth(5, 34, z))
    color = mix(color, PORTAL_LIGHT, .5 * math.exp(-((x - PORTAL[0]) ** 2 + (z - PORTAL[1]) ** 2) / 5.5))
    return code(mix(color, LIFESTONE_LIGHT, .46 * math.exp(-((x - LIFESTONE[0]) ** 2 + (z - LIFESTONE[1]) ** 2) / 4.2)))


def draw_land():
    cells = []
    for iz in range(-40, 60):
        for ix in range(-60, 60):
            x, z = seen_from_camera(ix + .9, iz + .8)
            if -.6 < z < 32 and abs(x) < (z + 2.6) * WIDTH / 2 / FOCUS + 2.5:
                cells.append((z, ix, iz))

    paths, last = [], None
    for _, ix, iz in sorted(cells, reverse=True):       # the farthest first, so that what is near covers it
        corners = []
        for x, z in ((ix, iz), (ix + 1, iz), (ix, iz + 1), (ix + 1, iz + 1)):
            sx, sz = seen_from_camera(x + .4, z + .3)
            corners.append((sx, height(x, z), sz))
        if min(c[2] for c in corners) < -1.6:
            continue
        # A cell is cut in two along one diagonal or the other, as the game cuts its land.
        for t in ((0, 1, 2), (1, 3, 2)) if (ix * 7 + iz * 13) % 3 else ((0, 1, 3), (0, 3, 2)):
            triangle = [corners[i] for i in t]
            points = [on_picture(*c) for c in triangle]
            if max(p[0] for p in points) < 0 or min(p[0] for p in points) > WIDTH or min(p[1] for p in points) > HEIGHT:
                continue
            color = shade(*triangle, GRASS[(ix * 5 + iz * 3 + t[2]) % 4])
            line = 'M%s L%s L%sZ' % tuple('%.0f %.0f' % p for p in points)
            if color == last:
                paths[-1] = paths[-1].replace('"/>', line + '"/>')
            else:
                paths.append(f'<path fill="{color}" stroke="{color}" d="{line}"/>')
            last = color
    return '\n'.join(paths)


# ---------------------------------------------------------------- what stands on it

def shape(points, color, edge=''):
    return '<path fill="%s"%s d="M%sZ"/>' % (color, edge, ' L'.join('%g %g' % p for p in points))


def draw_cottage(place, scale, side=1):
    x, y = on_ground(*place)
    parts = [
        ([(-30, 0), (-30, -24), (0, -24), (0, 0)], '#4a3f4d'),
        ([(0, 0), (0, -24), (14, -50), (28, -24), (28, 0)], '#37303f'),
        ([(-36, -22), (-20, -54), (14, -56), (-1, -22)], '#5d4a45'),
        ([(14, -57), (-2, -21), (2, -21), (14, -49), (27, -21), (31, -21)], '#2b2530'),
        ([(-22, -16), (-22, -8), (-14, -8), (-14, -16)], '#ffcf73'),
        ([(10, 0), (10, -15), (18, -15), (18, 0)], '#ffb851')]
    return f'<g transform="translate({x:.0f} {y + 4:.0f}) scale({scale * side} {scale})">' + ''.join(shape(p, c) for p, c in parts) + '</g>'


def draw_arm(start):
    """One arm of the portal's spiral, from its middle to its edge."""
    inner, outer, steps = [], [], 34
    for i in range(steps + 1):
        t = i / steps
        r, angle = 6 + 92 * t, start + .85 * 2 * math.pi * t
        width = .2 * math.sin(math.pi * min(1, t * 1.02)) ** .8 * (.3 + .7 * t) if 0 < t < .98 else 0
        inner.append((math.cos(angle - width) * r, math.sin(angle - width) * r))
        outer.append((math.cos(angle + width) * r, math.sin(angle + width) * r))
    return 'M' + ' L'.join('%.1f %.1f' % p for p in inner + outer[::-1]) + 'Z'


def draw_portal():
    x, y = on_picture(PORTAL[0], .05, PORTAL[1])
    looks = [('#c79bff', .75), ('#8a4dff', .85), ('#efdcff', .55), ('#7a3df0', .8), ('#b57bff', .7), ('#9a5cff', .6)]
    arms = ''.join(f'<path d="{draw_arm(k * math.pi / 3)}" fill="{color}" opacity="{opacity}"/>' for k, (color, opacity) in enumerate(looks))
    return f'''<g transform="translate({x:.0f} {y - 88:.0f}) scale(.92)"><ellipse rx="120" ry="160" fill="url(#glow)"/>
<g transform="scale(.66 1)"><circle r="100" fill="url(#depth)"/><g class="turn">{arms}</g><circle r="100" fill="url(#light)"/>
<circle r="99" fill="none" stroke="#e7d3ff" stroke-opacity=".55" stroke-width="2.5"/></g></g>'''


def draw_crystal():
    """The lifestone: a long crystal, of which three sides are seen, standing on its point."""
    top, bottom = (0, -120), (0, 62)
    upper = [(-30, -34), (-13, -22), (12, -22), (30, -34)]
    lower = [(-24, 6), (-10, 16), (10, 16), (24, 6)]
    colors = [('#5fb6ee', '#3a86cc', '#2f74bb'), ('#bfe9ff', '#8fd4fb', '#66bdf2'), ('#3f8fd6', '#2a66ad', '#1f4f92')]
    parts = []
    for i, (high, middle, low) in enumerate(colors):
        parts += [([top, upper[i], upper[i + 1]], high), ([upper[i], upper[i + 1], lower[i + 1], lower[i]], middle), ([lower[i], lower[i + 1], bottom], low)]
    return ''.join(shape(p, c, f' stroke="{c}" stroke-width=".6"') for p, c in parts)


def draw_lifestone():
    x, y = on_picture(LIFESTONE[0], .05, LIFESTONE[1])
    return f'''<g transform="translate({x:.0f} {y - 62:.0f}) scale(.86)"><ellipse cy="-28" rx="120" ry="150" fill="url(#halo)"/>
<g class="float">{draw_crystal()}</g></g>'''


# ---------------------------------------------------------------- the files

NOTE = '<!-- Made by tools/site-artwork.py. Nothing in it comes from the game\'s files. -->'


def gradient(name, *stops, kind='radialGradient', more=''):
    return f'<{kind} id="{name}"{more}>' + ''.join(f'<stop offset="{o}" stop-color="{c}" stop-opacity="{a}"/>' for o, c, a in stops) + f'</{kind}>'


def scene(*parts):
    return '\n'.join([f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {WIDTH} {HEIGHT}">', NOTE, *parts, '</svg>', ''])


def draw_sky():
    stars = ''.join('<circle cx="%d" cy="%d" r="%.1f" opacity="%.2f"/>' % (
        random.randint(0, WIDTH), int(random.random() ** 1.6 * 215), random.choice([.7, .8, 1, 1.4]), random.uniform(.35, .95)) for _ in range(150))
    side = ' cx=".36" cy=".4" r=".75"'
    return '<defs>' + gradient(
        'sky', (0, '#0c0f1e', 1), (.16, '#1b1a3b', 1), (.29, '#46305f', 1), (.39, '#9a5877', 1), (.46, '#e29a78', 1),
        kind='linearGradient', more=' x1="0" y1="0" x2="0" y2="1"') + gradient(
        'pale', (0, '#f4eedd', 1), (.6, '#cfc4b8', 1), (1, '#6d6384', 1), more=side) + gradient(
        'red', (0, '#e9b59a', 1), (.65, '#b56f68', 1), (1, '#5a3a5e', 1), more=side) + f'''</defs>
<rect width="{WIDTH}" height="{HEIGHT}" fill="url(#sky)"/><g fill="#fff">{stars}</g>
<circle cx="1130" cy="92" r="46" fill="url(#pale)"/>
<g fill="#a99fae" opacity=".35"><circle cx="1118" cy="82" r="9"/><circle cx="1142" cy="104" r="6"/><circle cx="1128" cy="112" r="4"/></g>
<circle cx="1262" cy="168" r="19" fill="url(#red)"/>'''


def main(folder):
    def write(name, text):
        with open(os.path.join(folder, name), 'w', encoding='utf-8', newline='\n') as file:
            file.write(text)

    land = '<g stroke-width=".7" stroke-linejoin="round">\n' + draw_land() + '\n</g>'
    cottages = draw_cottage((-.6, 14.6), .62) + draw_cottage((1.5, 12.6), .8) + draw_cottage((3.4, 13.6), .7, -1)
    write('dereth.svg', scene(draw_sky(), land, cottages))
    write('lights.svg', scene('<defs>' + gradient(
        'glow', (0, '#a66bff', .75), (.55, '#8a4dff', .28), (1, '#8a4dff', 0)) + gradient(
        'depth', (0, '#f6ecff', 1), (.25, '#b98aff', 1), (.7, '#5a24c4', 1), (1, '#34108a', 1)) + gradient(
        'light', (0, '#ffffff', .95), (.22, '#e9d6ff', .35), (.6, '#8a4dff', 0), (1, '#2a0c78', .45)) + gradient(
        'halo', (0, '#7fd0ff', .62), (.5, '#4aa8f0', .2), (1, '#4aa8f0', 0)) + '''</defs>
<style>
.turn { animation: turn 14s linear infinite }
.float { animation: float 6s ease-in-out infinite }
@keyframes turn { to { transform: rotate(-360deg) } }
@keyframes float { 50% { transform: translateY(-6px) } }
@media (prefers-reduced-motion: reduce) { .turn, .float { animation: none } }
</style>''', draw_portal(), draw_lifestone()))
    write('lifestone.svg', f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-46 -122 92 186">{NOTE}{draw_crystal()}</svg>\n')
    write('icon.svg', f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-100 -129 200 200">{NOTE}'
                      f'<rect x="-100" y="-129" width="200" height="200" rx="34" fill="#191b24"/>{draw_crystal()}</svg>\n')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
