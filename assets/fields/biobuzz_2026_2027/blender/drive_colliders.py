"""Bake legacy contacts and height-aware field prisms from the world-space GLB."""
from collections import defaultdict
import hashlib
import json
from pathlib import Path
import struct
import sys

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
# SimulationViewport.Marker boxes in mm, grouped by identical vertical span.
# Each box is (forward, left, length, width) in the chassis frame.
LAYERS = [
    (0, 144, [(x, y, 134, 66) for x in (-120, 120) for y in (-180, 180)]),
    (36, 156, [(0, 0, 370, 310)]),
    (156, 176, [(146, 0, 50, 260), (0, 0, 210, 45)]),
]


def clip(vertices, faces, low, high):
    """All slab vertices, including intersections on edges spanning both planes."""
    z = vertices[:, 2]
    if z.max() < low or z.min() > high:
        return np.empty((0, 2))
    points = [vertices[(low <= z) & (z <= high), :2]]
    a = vertices[faces.ravel()]
    b = vertices[faces[:, [1, 2, 0]].ravel()]
    for plane in (low, high):
        crosses = (a[:, 2] < plane) != (b[:, 2] < plane)
        p = a[crosses]
        delta = b[crosses] - p
        points.append(p[:, :2] + delta[:, :2] * ((plane-p[:, 2])/delta[:, 2])[:, None])
    return np.concatenate(points)


def hull(points):
    """Andrew's monotone chain. Preserve the CAD curves and diagonal edges."""
    def chain(sequence):
        out = []
        for x, y in sequence:
            while len(out) >= 2:
                a, b = out[-2]
                c, d = out[-1]
                if (c-a)*(y-b) > (d-b)*(x-a):
                    break
                out.pop()
            out.append((x, y))
        return out[:-1]
    ordered = sorted(set(map(tuple, np.round(points, 5))))
    poly = np.array(chain(ordered) + chain(reversed(ordered)))
    assert len(poly) >= 3
    # Every clipped triangle must be inside every supporting plane (roundoff only).
    for a, b in zip(poly, np.roll(poly, -1, axis=0)):
        dx, dy = b-a
        assert np.min(dx*(points[:, 1]-a[1])-dy*(points[:, 0]-a[0])) >= -1e-5*np.hypot(dx, dy)
    return poly.ravel().tolist()


def bake(visual='visual'):
    cfg = json.loads((ROOT/'config/field_config.json').read_text('utf8'))
    raw = (ROOT/cfg[visual]).read_bytes()
    end = 20 + struct.unpack_from('<I', raw, 12)[0]
    doc = json.loads(raw[20:end])
    nodes = doc['nodes']

    def read(index, dtype):
        acc = doc['accessors'][index]
        view = doc['bufferViews'][acc['bufferView']]
        assert acc['componentType'] == (5126 if dtype == '<f4' else 5125)
        return np.frombuffer(raw, dtype, view['byteLength']//4, end+8+view['byteOffset']).reshape(-1, 3)

    groups = defaultdict(list)
    solids = []
    for g in cfg['structures']:
        flower = 'Flower Assembly' in g['name']
        if not flower and 'Frame <' not in g['name']:
            continue
        node = nodes[g['node']]
        assert node['name'] == g['name']
        for child in node['children']:
            mesh = doc['meshes'][nodes[child]['mesh']]
            primitive, = mesh['primitives']
            v = read(primitive['attributes']['POSITION'], '<f4')[:, [0, 2, 1]] * [1000, -1000, 1000]
            faces = read(primitive['indices'], '<u4')
            # Keep each registered CAD part separate, including the pipes around a
            # flower. Clip sloping supports in 10 mm bands to retain the passage.
            # The floor is Z=0. Never extrude a below-deck washer above the floor.
            low, high = max(0., v[:, 2].min()), v[:, 2].max()
            if high > low and visual == 'visual':
                inclined = any(k in mesh['name'] for k in ('A-Frame Leg', 'ACM Panel', 'Panel Sticker'))
                cuts = [low]
                if inclined:
                    cuts.extend(range(10*(int(low)//10 + 1), int(np.ceil(high)), 10))
                cuts.append(high)
                for bottom, top in zip(cuts, cuts[1:]):
                    xy = hull(clip(v, faces, bottom, top))
                    solids.append(dict(part=child, low=round(bottom, 5), high=round(top, 5), xy=xy))
            if v[:, 2].min() > 176 or v[:, 2].max() < 0:
                continue
            if flower:
                name = 'flower-' + str(g['node'])
            else:
                name = 'left' if v[:, 0].mean() < 0 else 'right'
                if 'Foot Bar' in mesh['name']:
                    name += '-bar'
                else:
                    name += '-leg' if 'A-Frame Leg' in mesh['name'] else '-foot'
                    name += '+' if v[:, 1].mean() > 0 else '-'
            groups[name].append((v, faces))

    assert len(groups) == 14 and sum('flower' in key for key in groups) == 4
    layers = []
    for low, high, boxes in LAYERS:
        polygons = {}
        for name, parts in sorted(groups.items()):
            points = np.concatenate([clip(v, f, low, high) for v, f in parts])
            if len(points):
                polygons[name] = hull(points)
        layers.append(dict(z=[low, high], boxes=list(map(list, boxes)), polygons=polygons))
    return dict(visualSha256=hashlib.sha256(raw).hexdigest(), deck=cfg['floorBoundsMm'],
                layers=layers, solids=solids)


def write_contacts(check=False):
    path = ROOT/'collision/drive.json'
    result = bake()
    if check:
        assert json.loads(path.read_text()) == result, 'Stale drive.json'
        # Rendering uses the decimated mesh. Check its clipped vertices as well.
        viewport = bake('viewport')
        for full, lod in zip(result['layers'], viewport['layers']):
            assert full['polygons'].keys() == lod['polygons'].keys()
            for name, xy in full['polygons'].items():
                a = np.array(xy).reshape(-1, 2)
                b = np.array(lod['polygons'][name]).reshape(-1, 2)
                edges = np.roll(a, -1, axis=0) - a
                normals = edges[:, [1, 0]] * [1, -1]
                normals /= np.linalg.norm(normals, axis=1)[:, None]
                assert np.max((b @ normals.T).max(0) - (a*normals).sum(1)) < .01, name
    else:
        data = json.dumps(result, separators=(',', ':')).replace('],"', '],\n"')
        path.write_text(data.replace('},{"part":', '},\n{"part":')+'\n', encoding='ascii')
    print(len(result['solids']), 'height-aware field prisms')
    for layer in result['layers']:
        print(layer['z'], {name: len(xy)//2 for name, xy in layer['polygons'].items()})


if __name__ == '__main__':
    write_contacts('--check' in sys.argv)
