"""Builds CrawlerTrailers.mesh: the Crater Crawler's body with its nose reshaped into a drawbar and pin.
Usage: python make_mesh.py <folder holding the UnityPy package>"""
import os, sys, struct, collections, math
sys.path.insert(0, sys.argv[1])
import UnityPy

GAME = r'D:\SteamLibrary\steamapps\common\Moon Sweepers\MoonSweepers_Data'
HEAD_Z, HEAD_Y = -0.546, 0.84          # middle of the round nose as modelled
PIN_Z = 0.10                           # the trailer turns here; Plugin.cs has the same value
HOOK_Y = 0.804                         # height of the U hook on the back
FRAME_BACK = -1.83
DRAWBAR_BACK = -1.5

def body_mesh():
    env = UnityPy.load(os.path.join(GAME, 'resources.assets'))
    def find(tr):
        go = tr.m_GameObject.read()
        if go.m_Name == 'Body_LOD0':
            for c in go.m_Component:
                if c.component.type.name == 'MeshFilter':
                    return c.component.read().m_Mesh.read()
        for child in tr.m_Children:
            found = find(child.read())
            if found:
                return found
    for o in env.objects:
        if o.type.name == 'GameObject' and o.peek_name() == 'CraterCrawler':
            return find(o.read().m_Transform.read())

V, T, N, subs = [], [], [], []
for line in body_mesh().export().split('\n'):
    p = line.split()
    if not p:
        continue
    if p[0] == 'v':
        V.append([-float(p[1]), float(p[2]), float(p[3])])
    elif p[0] == 'vt':
        T.append((float(p[1]), float(p[2])))
    elif p[0] == 'vn':
        N.append((-float(p[1]), float(p[2]), float(p[3])))
    elif p[0] == 'g' and p[1].rsplit('_', 1)[-1].isdigit():
        subs.append([])
    elif p[0] == 'f':
        subs[-1].append([int(t.split('/')[0]) - 1 for t in p[1:4]][::-1])

# Split the body into its separate pieces so each can be treated on its own.
keys = {}
ids = [keys.setdefault(tuple(round(c, 3) for c in v), len(keys)) for v in V]
parent = list(range(len(keys)))
def root(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]
        x = parent[x]
    return x
for faces in subs:
    for f in faces:
        for a in f[1:]:
            parent[root(ids[a])] = root(ids[f[0]])
pieces = collections.defaultdict(set)
for i in range(len(V)):
    pieces[root(ids[i])].add(i)

drop = set()
for piece, verts in pieces.items():
    lo = [min(V[i][k] for i in verts) for k in range(3)]
    hi = [max(V[i][k] for i in verts) for k in range(3)]
    one_side = lo[0] > 0.7 or hi[0] < -0.7
    if one_side and lo[2] > -1.5 and hi[2] < -1.0:       # rod mounts on the front corners
        drop.add(piece)
    elif lo[0] > -0.4 and hi[0] < 0.4 and lo[2] > -0.95:  # round nose
        drop.add(piece)
    elif abs(lo[2] - FRAME_BACK) < 0.05 and abs(hi[2] - HEAD_Z) < 0.05:  # solid wedge, replaced below
        drop.add(piece)
        frame_uv = T[next(iter(verts))]
subs = [[f for f in faces if root(ids[f[0]]) not in drop] for faces in subs]

def triangle(a, b, c):
    u = [b[i] - a[i] for i in range(3)]
    w = [c[i] - a[i] for i in range(3)]
    n = (u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0])
    length = sum(x * x for x in n) ** 0.5 or 1.0
    subs[0].append([len(V), len(V) + 1, len(V) + 2])
    for point in (a, b, c):
        V.append(list(point))
        N.append(tuple(x / length for x in n))
        T.append(frame_uv)

def prism(low, high, outline):
    """Extrudes an outline of (x, z) points from height low to high."""
    pairs = zip(outline, outline[1:] + outline[:1])
    if sum(a[0] * b[1] - b[0] * a[1] for a, b in pairs) > 0:
        outline = outline[::-1]
    at = lambda i, y: (outline[i][0], y, outline[i][1])
    for i in range(len(outline)):
        j = (i + 1) % len(outline)
        triangle(at(i, high), at(i, low), at(j, low))
        triangle(at(i, high), at(j, low), at(j, high))
    for i in range(1, len(outline) - 1):
        triangle(at(0, high), at(i, high), at(i + 1, high))
        triangle(at(0, low), at(i + 1, low), at(i, low))

def beam(start, end, width, low, high):
    dx, dz = end[0] - start[0], end[1] - start[1]
    length = (dx * dx + dz * dz) ** 0.5
    ox, oz = -dz / length * width / 2, dx / length * width / 2
    prism(low, high,
          [(start[0] - ox, start[1] - oz), (start[0] + ox, start[1] + oz),
           (end[0] + ox, end[1] + oz), (end[0] - ox, end[1] - oz)])

def ring(radius):
    return [(radius * math.sin(i * math.pi / 8), PIN_Z + radius * math.cos(i * math.pi / 8)) for i in range(16)]

for side in (-1, 1):                                             # the two arms of the drawbar
    beam((side * 0.55, DRAWBAR_BACK), (side * 0.025, PIN_Z - 0.3), 0.09, 0.815, 0.885)
beam((-0.34, -0.82), (0.34, -0.82), 0.07, 0.82, 0.875)           # cross brace
beam((0.0, PIN_Z - 0.33), (0.0, PIN_Z - 0.035), 0.036, 0.836, 0.856)  # thin neck to the eye
# The eye over the hook: rounded behind, flat in front so it stays clear of the back plate.
eye = [(0.05 * math.sin(i * math.pi / 8), PIN_Z + 0.05 * math.cos(i * math.pi / 8)) for i in range(4, 13)]
prism(0.836, 0.856, eye + [(-0.05, PIN_Z + 0.009), (0.05, PIN_Z + 0.009)])
prism(0.766, 0.866, ring(0.012))                                 # pin dropped through the eye and the U
prism(0.866, 0.878, ring(0.019))                                 # pin head
prism(0.757, 0.766, ring(0.018))                                 # keeper under the hook

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'CrawlerTrailers.mesh')
with open(out, 'wb') as h:
    h.write(struct.pack('<i', len(V)))
    for v, n, t in zip(V, N, T):
        h.write(struct.pack('<8f', *v, *n, *t))
    h.write(struct.pack('<i', len(subs)))
    for faces in subs:
        h.write(struct.pack('<i', len(faces) * 3))
        for f in faces:
            h.write(struct.pack('<3i', *f))
print('vertices', len(V), 'normals', len(N), 'uvs', len(T), 'submeshes', [len(f) for f in subs], 'pieces removed', len(drop))
