"""Blender background build. OCCT returns assembly-space positions in mm, Y up.
Write a restricted glTF profile (one indexed primitive/node, packed accessors,
baked transforms) so Studio can stream the same asset without a second CAD SDK.
"""
import collections
import json
import re
import struct
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np

ROOT = Path(__file__).resolve().parents[1]
prefix, source = map(Path, sys.argv[sys.argv.index('--') + 1:])
meta = json.loads(prefix.with_suffix('.json').read_text('utf8'))
assembly, = meta['root']['children']
parts = meta['meshes']
groups = assembly['children']
errors, fallback = [], []


def audit():
    import hashlib
    data = source.read_bytes()
    assert hashlib.sha256(data).hexdigest() == meta['hash']
    links = collections.defaultdict(list)
    for item in re.findall(rb'=NEXT_ASSEMBLY_USAGE_OCCURRENCE\((.*?)\);', data, re.S):
        parent, child = re.findall(rb'#(\d+)', item)[-2:]
        links[parent].append(child)

    def leaves(node):
        return sum(leaves(child) for child in links[node]) if node in links else 1

    root, = set(links).difference(child for children in links.values() for child in children)
    assert b'SI_UNIT($,.METRE.)' in data
    assert len(groups) == len(links[root]) == 95
    assert sorted(sum((g['meshes'] for g in groups), [])) == list(range(leaves(root)))
    assert len(parts) == leaves(root) == 993
    assert sorted(map(leaves, links[root])) == sorted(len(g['meshes']) for g in groups)
    return dict(source=meta['source'], sha256=meta['hash'], sourceUnit='m',
                tessellation=meta['settings'], assemblyLinks=sum(map(len, links.values())),
                leafInstances=leaves(root), failed=errors, unsimplified=fallback)


def optimize(vertices, faces, index):
    # Weld seams and dissolve nearly coplanar CAD triangles. Reject optimization
    # if it moves an envelope plane by more than float conversion precision.
    if len(faces) < 60:
        return vertices, faces
    mesh = bpy.data.meshes.new("STEP")
    bm = bmesh.new()
    try:
        mesh.from_pydata(vertices.tolist(), [], faces.tolist())
        bm.from_mesh(mesh)
        bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=0.00001)
        bm.normal_update()
        bmesh.ops.dissolve_limit(bm, angle_limit=0.01745, verts=list(bm.verts),
                                 edges=list(bm.edges), use_dissolve_boundaries=False)
        bm.to_mesh(mesh)
        mesh.calc_loop_triangles()
        xyz = np.empty((len(mesh.vertices), 3), dtype='f')
        tri = np.empty((len(mesh.loop_triangles), 3), dtype='I')
        mesh.vertices.foreach_get('co', xyz.ravel())
        mesh.loop_triangles.foreach_get('vertices', tri.ravel())
        used, remap = np.unique(tri, return_inverse=True)
        xyz = xyz[used]
        if len(tri) and np.allclose(bounds(xyz), bounds(vertices), rtol=0, atol=0.001):
            return xyz, remap.reshape(-1, 3).astype('I')
        fallback.append(index)
    finally:
        bm.free()
        bpy.data.meshes.remove(mesh)
    return vertices, faces


def bounds(points):
    return np.stack([points.min(0), points.max(0)])


def world(points):
    return points[:, [0, 2, 1]] * [1, -1, 1]


def extent(ids):
    return bounds(np.concatenate([boxes[i] for i in ids]))


def vector(values):
    return np.round(values.astype(float), 4).tolist()


def viewport_lod(xyz, tri):
    # Cluster to actual CAD vertices, keeping opposite envelope planes separate.
    # Never rescale a part. Keep the full mesh if a bound would change.
    if len(tri) < 120:
        return xyz, tri
    low, high = bounds(xyz)
    span = max(high-low)
    cell = min(5., span*(.145 if span < 60 else .075))
    grid = np.rint((xyz-low)/cell).astype('i')
    grid[xyz==low] = -1
    grid[xyz==high] = 1000000
    # Keep a complete incident triangle for each extremum. Isolated extrema
    # on curved castings can otherwise disappear as their neighbours coalesce.
    extrema = np.concatenate((xyz.argmin(0), xyz.argmax(0)))
    keep = np.unique(tri[[np.argmax(np.any(tri == k, axis=1)) for k in extrema]])
    grid[keep, 0] = -2-np.arange(len(keep))
    _, used, inverse = np.unique(grid, axis=0, return_index=True, return_inverse=True)
    f = inverse.ravel()[tri]
    f = f[(f[:,0]!=f[:,1]) & (f[:,1]!=f[:,2]) & (f[:,0]!=f[:,2])]
    rem, ind = np.unique(f, return_inverse=True)
    v = xyz[used[rem]]
    if len(f) and np.allclose(bounds(v), [low, high], rtol=0, atol=.001):
        return v, ind.reshape(-1,3)
    return xyz, tri


class Glb:
    def __init__(self, name):
        self.data = bytearray()
        self.doc = dict(asset=dict(version='2.0', generator='Studio / Open CASCADE + Blender'),
                        scene=0, scenes=[dict(nodes=[0])], nodes=[dict(name=name, children=[])],
                        meshes=[], accessors=[], bufferViews=[], materials=[])
        self.palette = {}

    def accessor(self, values, positions):
        array = values.astype('<f4' if positions else '<u4')
        views, accessors = self.doc['bufferViews'], self.doc['accessors']
        views.append(dict(buffer=0, byteOffset=len(self.data), byteLength=array.nbytes,
                          target=34962 if positions else 34963))
        self.data.extend(array.tobytes())
        acc = dict(bufferView=len(views)-1, componentType=5126 if positions else 5125,
                   count=len(array) if positions else array.size, type='VEC3' if positions else 'SCALAR')
        if positions:
            acc.update(min=array.min(0).tolist(), max=array.max(0).tolist())
        accessors.append(acc)
        return len(accessors)-1

    def node(self, parent, name, **kw):
        nodes = self.doc['nodes']
        nodes[parent]['children'].append(len(nodes))
        nodes.append(dict(name=name, **kw))
        return len(nodes)-1

    def add(self, parent, name, xyz, tri, rgba):
        key = tuple(rgba)
        if key not in self.palette:
            self.palette[key] = len(self.palette)
            self.doc['materials'].append(dict(name=name, alphaMode='BLEND' if rgba[3]<1 else 'OPAQUE',
                pbrMetallicRoughness=dict(baseColorFactor=rgba, metallicFactor=0.05, roughnessFactor=0.75)))
        primitive = dict(attributes=dict(POSITION=self.accessor(xyz / 1000., True)),
                         indices=self.accessor(tri, False), material=self.palette[key])
        self.node(parent, name, mesh=len(self.doc['meshes']))
        self.doc['meshes'].append(dict(name=name, primitives=[primitive]))

    def save(self, path):
        self.doc['buffers'] = [dict(byteLength=len(self.data))]
        header = json.dumps(self.doc, separators=(',', ':')).encode()
        header += b' ' * (-len(header) % 4)
        path.parent.mkdir(exist_ok=True)
        with path.open('wb') as out:
            out.write(struct.pack('<4sIII4s', b'glTF', 2, 28+len(header)+len(self.data), len(header), b'JSON'))
            out.write(header)
            out.write(struct.pack('<I4s', len(self.data), b'BIN\0'))
            out.write(self.data)


def collider(label, bb):
    a, b = bb
    assert np.all(b > a)
    volume = dict(name=label, centerMm=vector((a+b)/2), sizeMm=vector(b-a))
    colliders.append(volume)
    points = np.array([[x,y,z] for z in (a[2],b[2]) for x,y in
                       [(a[0],a[1]), (b[0],a[1]), (b[0],b[1]), (a[0],b[1])]])
    faces = np.array([[0,2,1],[0,3,2],[4,5,6],[4,6,7],[0,1,5],[0,5,4],
                      [1,2,6],[1,6,5],[2,3,7],[2,7,6],[3,0,4],[3,4,7]])
    collision.add(0, label, points[:, [0,2,1]] * [1,1,-1], faces, [.1,.8,.5,.4])


def proxies(i, name, vertices, faces):
    if any(w in name for w in ('Side Glass', 'Rail with', 'Corner Hinge', 'Flower', 'Frame Foot',
            'Top Corner', 'Top Bar', 'Foot Bar', 'ACM Panel', 'Goal Rib', 'Hive Goal',
            'Basket Base', 'Pivot Bracket', 'Artifact Tray', 'Churro Lite')):
        collider(f'{i} {name}', boxes[i])
    elif 'A-Frame Leg' in name:
        # Bound each height slice by the original edge intersections, leaving
        # the opening under the frame clear.
        xyz = world(vertices)
        edges = xyz[faces[:, [0,1,1,2,2,0]].reshape(-1,2)]
        a,b = edges[:,0], edges[:,1]
        planes = np.linspace(*boxes[i][:,2], 13)
        prev = []
        for k,z in enumerate(planes):
            crosses = ((a[:,2] < z) != (b[:,2] < z))
            p = a[crosses]
            delta = b[crosses]-p
            cut = p + delta*((z-p[:,2])/delta[:,2])[:,None]
            if k:
                inside = xyz[(xyz[:,2]>=planes[k-1]) & (xyz[:,2]<=z)]
                collider(f'{i}.{k} {name}', bounds(np.concatenate([prev, inside, cut])))
            prev = cut


report = audit()
visual, collision = Glb(assembly['name']), Glb('Static boxes')
lod = Glb(assembly['name'])
lod_count = 0
boxes, colliders, structures = {}, [], []
parents = {}
for group in groups:
    node = visual.node(0, group['name'], children=[])
    assert lod.node(0, group['name'], children=[]) == node
    for index in group['meshes']:
        parents[index] = node
triangles = 0
(ROOT/'config').mkdir(exist_ok=True)
with prefix.with_suffix('.bin').open('rb') as stream:
    for i, part in enumerate(parts):
        name = part['name']
        try:
            v = np.fromfile(stream, '<f4', part['n']*3).reshape(-1,3)
            f = np.fromfile(stream, '<u4', part['t']*3).reshape(-1,3)
            assert len(f) and f.max()<len(v) and np.isfinite(v).all()
            boxes[i] = bounds(world(v))
            proxies(i, name, v, f)
            xyz, tri = optimize(v, f, i)
            color = part.get('color') or [.5,.5,.5]
            visual.add(parents[i], name, xyz, tri, color + [.23 if 'Side Glass' in name else 1])
            triangles += len(tri)
            simple, faces = viewport_lod(xyz, tri)
            lod.add(parents[i], name, simple, faces, color + [.23 if 'Side Glass' in name else 1])
            lod_count += len(faces)
        except Exception as exc:
            errors.append(dict(index=i, name=name, error=repr(exc)))
    assert not stream.read(1)
report.update(rawTriangles=sum(p['t'] for p in parts), visualTriangles=triangles, viewportTriangles=lod_count)
(ROOT/'config/import_report.json').write_text(json.dumps(report, indent=2))
assert not errors, errors[:5]
for node, g in enumerate(groups, 1):
    bb = extent(g['meshes'])
    structures.append(dict(node=node, name=g['name'], centerMm=vector(bb.mean(0)),
                           sizeMm=vector(bb[1]-bb[0]), parts=len(g['meshes'])))
    if 'Soft Tiles' in g['name']:
        floor = bb
        collider('Tile deck', floor)
rail = extent([i for i,p in enumerate(parts) if 'Rail with' in p['name']])
glass = extent([i for i,p in enumerate(parts) if 'Side Glass' in p['name']])
assert np.allclose(floor[1,2], 0) and np.allclose(floor[0,:2],-floor[1,:2])
cfg = dict(season='BIOBUZZ 2026–2027', assembly=assembly['name'], units='mm',
           origin='Tile surface center', axes=['+X CAD X, robot forward at yaw 0', '+Y CAD -Z, robot left', '+Z CAD Y, up'],
           gltf='meters, Y up. Studio (x,y,z) = 1000 * (X,-Z,Y)', floorBoundsMm=vector(floor),
           fieldSizeMm=vector(floor[1,:2]-floor[0,:2]), railBoundsMm=vector(rail),
           glassBoundsMm=vector(glass), assemblyBoundsMm=vector(extent(boxes)),
           visual='visual/field.glb', viewport='visual/viewport.glb', collision='collision/field.glb', staticBoxes='collision/boxes.json',
           structures=structures)
visual.save(ROOT/cfg['visual'])
lod.save(ROOT/cfg['viewport'])
collision.save(ROOT/cfg['collision'])
(ROOT/cfg['staticBoxes']).write_text(json.dumps(colliders, indent=2))
(ROOT/'config/field_config.json').write_text(json.dumps(cfg, indent=2))
sys.path.insert(0, str(ROOT/'blender'))
from pack_field import pack
from drive_colliders import write_contacts
write_contacts()
pack(ROOT)
print(report, len(colliders), 'static boxes')
